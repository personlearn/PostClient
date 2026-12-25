using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Auth;

public sealed record StdioToken(string? Value);

public sealed class AccessControl(IHttpContextAccessor context, UserRepository users, JwtTokens tokens, StdioToken stdio)
{
    public UserAccount? Current
    {
        get
        {
            var principal = context.HttpContext?.User ?? tokens.Validate(stdio.Value);
            return Resolve(principal, users);
        }
    }

    public static UserAccount? Resolve(ClaimsPrincipal? principal, UserRepository users)
    {
        if (principal?.Identity?.IsAuthenticated != true) return null;
        var id = principal.FindFirstValue("sub");
        var user = id is null ? null : users.Get(id);
        return user is { Enabled: true } && user.TokenVersion == principal.FindFirstValue("token_version") ? user : null;
    }

    public bool CanAccess(string projectId) => CanAccess(Current, projectId);
    public bool CanAccessDocuments(string projectId) => CanAccessDocuments(Current, projectId);
    public string? GetEndpointEditDenial(string projectId) => GetProjectDenial(Current, projectId, mutation: true);
    public string? GetDocumentDenial(string projectId, bool mutation) => GetDocumentDenial(Current, projectId, mutation);

    internal static bool CanAccess(UserAccount? user, string projectId) =>
        user is not null && (user.Role == "admin" || user.ProjectIds.Contains(projectId, StringComparer.Ordinal));

    internal static string? GetProjectDenial(UserAccount? user, string projectId, bool mutation)
    {
        if (!CanAccess(user, projectId)) return "无权访问此项目";
        if (mutation && user!.Role != "admin" && !user.EditableProjectIds.Contains(projectId, StringComparer.Ordinal))
            return "没有此项目的接口编辑权限";
        return null;
    }

    internal static bool CanAccessDocuments(UserAccount? user, string projectId) =>
        user is not null && (user.Role == "admin" || user.DocumentProjectIds.Contains(projectId, StringComparer.Ordinal));

    internal static string? GetDocumentDenial(UserAccount? user, string projectId, bool mutation)
    {
        if (!CanAccessDocuments(user, projectId)) return "没有此项目的文档查看权限";
        if (mutation && user!.Role != "admin" && !user.EditableDocumentProjectIds.Contains(projectId, StringComparer.Ordinal))
            return "没有此项目的文档编辑权限";
        return null;
    }
}

public static class AuthRegistration
{
    public static void AddPostClientAuth(this IServiceCollection services, IConfiguration config, Database db, bool stdio = false)
    {
        var users = new UserRepository(db);
        var hasher = new PasswordHasher<UserAccount>();
        var protection = DataProtectionProvider.Create(
            new DirectoryInfo(Path.Combine(Path.GetDirectoryName(db.DbPath)!, "postclient-keyring")),
            options =>
            {
                options.SetApplicationName("PostClient.InitialSetup");
                if (OperatingSystem.IsWindows()) options.ProtectKeysWithDpapi(protectToLocalMachine: true);
            });
        var setup = new InitialSetup(users, hasher, config, protection);
        setup.Initialize();
        var tokens = new JwtTokens(config, users);
        services.AddSingleton(users);
        services.AddSingleton<IPasswordHasher<UserAccount>>(hasher);
        services.AddSingleton<IDataProtectionProvider>(protection);
        services.AddSingleton(setup);
        services.AddSingleton(tokens);
        services.AddSingleton(new StdioToken(stdio ? Environment.GetEnvironmentVariable("POSTCLIENT_MCP_TOKEN") : null));
        services.AddHttpContextAccessor();
        services.AddSingleton<AccessControl>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = tokens.Validation;
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = ctx =>
                {
                    if (AccessControl.Resolve(ctx.Principal, users) is null) ctx.Fail("账户或登录凭证已失效");
                    return Task.CompletedTask;
                },
            };
        });
        services.AddAuthorization();
    }
}

public sealed class AccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, AccessControl access, EndpointRepository endpoints, ProjectDocumentRepository documents, ProjectLocalFileRepository localFiles)
    {
        var path = ctx.Request.Path;
        if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/mcp"))
        {
            await next(ctx);
            return;
        }
        ctx.Response.Headers.CacheControl = "no-store";
        if (ctx.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            await next(ctx);
            return;
        }
        var user = access.Current;
        if (user is null)
        {
            ctx.Response.Headers.WWWAuthenticate = "Bearer";
            await Reject(ctx, 401, "登录已失效，请重新登录");
            return;
        }
        if (path.StartsWithSegments("/api/users") && user.Role != "admin")
        {
            await Reject(ctx, 403, "只有管理员可以管理账户");
            return;
        }
        var mutation = ctx.Request.Method is not ("GET" or "HEAD" or "OPTIONS");
        if (path.StartsWithSegments("/api/projects"))
        {
            // Route values cover project detail, endpoint listing, export and import.
            var id = ctx.Request.RouteValues["projectId"]?.ToString() ?? ctx.Request.RouteValues["id"]?.ToString();
            var route = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText?.TrimEnd('/');
            var variablesRoute = route is "/api/projects/{projectId}/variables/{name}";
            var resolvingVariables = ctx.Request.Method == "POST" && route == "/api/projects/{projectId}/variables/resolve";
            var documentsRoute = route?.Contains("/documents", StringComparison.Ordinal) == true
                || route?.Contains("/local-files", StringComparison.Ordinal) == true;
            var projectMutation = mutation && (route is "/api/projects" or "/api/projects/{id}" || variablesRoute);
            if (documentsRoute)
            {
                if (id is not null && !await AuthorizeDocuments(ctx, user, id, mutation)) return;
                await next(ctx);
                return;
            }
            if (projectMutation && user.Role != "admin")
            {
                await Reject(ctx, 403, "只有管理员可以管理项目");
                return;
            }
            if (id is not null && !await AuthorizeProject(ctx, user, id, mutation && !resolvingVariables)) return;
        }
        if (path.StartsWithSegments("/api/documents"))
        {
            var id = ctx.Request.RouteValues["id"]?.ToString();
            if (id is not null && documents.Get(id) is { } document &&
                !await AuthorizeDocuments(ctx, user, document.ProjectId, mutation)) return;
        }
        if (path.StartsWithSegments("/api/local-files"))
        {
            var id = ctx.Request.RouteValues["id"]?.ToString();
            if (id is not null && localFiles.Get(id) is { } file &&
                !await AuthorizeDocuments(ctx, user, file.ProjectId, mutation)) return;
        }
        if (path.StartsWithSegments("/api/endpoints"))
        {
            var id = ctx.Request.RouteValues["id"]?.ToString();
            if (id is not null && endpoints.Get(id) is { } endpoint &&
                !await AuthorizeProject(ctx, user, endpoint.ProjectId, mutation)) return;
        }
        await next(ctx);
    }

    private static async Task<bool> AuthorizeDocuments(HttpContext ctx, UserAccount user, string projectId, bool mutation)
    {
        if (AccessControl.GetDocumentDenial(user, projectId, mutation) is not { } error) return true;
        await Reject(ctx, 403, error);
        return false;
    }

    private static async Task<bool> AuthorizeProject(HttpContext ctx, UserAccount user, string projectId, bool mutation)
    {
        if (AccessControl.GetProjectDenial(user, projectId, mutation) is not { } error) return true;
        await Reject(ctx, 403, error);
        return false;
    }

    private static async Task Reject(HttpContext ctx, int status, string error)
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { error });
    }
}
