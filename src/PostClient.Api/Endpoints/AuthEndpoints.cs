using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Endpoints;

public sealed record LoginInput(string Username, string Password);
public sealed record ChangePasswordInput(string CurrentPassword, string NewPassword);
public sealed record SaveUserInput(string Username, string? Password, string Role, bool Enabled, List<string>? ProjectIds, List<string>? EditableProjectIds = null, List<string>? DocumentProjectIds = null, List<string>? EditableDocumentProjectIds = null);

public static class AuthEndpoints
{
    public static void MapAuthApi(this WebApplication app)
    {
        app.MapGet("/api/auth/setup", (InitialSetup setup) => Results.Ok(new InitialSetupResponse(setup.GetWelcome())))
            .AllowAnonymous().RequireRateLimiting("login");

        app.MapPost("/api/auth/login", (LoginInput input, UserRepository users, IPasswordHasher<UserAccount> hasher, JwtTokens tokens) =>
        {
            if (string.IsNullOrWhiteSpace(input.Username) || input.Username.Length > 64 || string.IsNullOrEmpty(input.Password) || input.Password.Length > 256)
                return ApiResults.Error("用户名或密码错误", 401);
            var user = users.GetByUsername(input.Username.Trim());
            if (user is not { Enabled: true } || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password) == PasswordVerificationResult.Failed)
                return ApiResults.Error("用户名或密码错误", 401);
            users.CompleteWelcome(user.Id);
            return Results.Ok(tokens.Issue(user));
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapGet("/api/auth/me", (AccessControl access) => Results.Ok(access.Current));
        app.MapPost("/api/auth/logout", (AccessControl access, UserRepository users) =>
        {
            var user = access.Current!;
            users.UpdateCredentials(user.Id, user.TokenVersion, Guid.NewGuid().ToString("N"));
            return Results.NoContent();
        });
        app.MapPost("/api/auth/password", (ChangePasswordInput input, AccessControl access, UserRepository users, IPasswordHasher<UserAccount> hasher) =>
        {
            var user = access.Current!;
            if (string.IsNullOrEmpty(input.CurrentPassword) || input.CurrentPassword.Length > 256 || hasher.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
                return ApiResults.Error("当前密码错误", 400);
            if (PasswordError(input.NewPassword) is { } error) return ApiResults.Error(error, 400);
            if (!users.UpdateCredentials(user.Id, user.TokenVersion, Guid.NewGuid().ToString("N"), hasher.HashPassword(user, input.NewPassword)))
                return ApiResults.Error("账户已被修改，请重新登录", 401);
            return Results.NoContent();
        });

        app.MapGet("/api/users", (UserRepository users) => Results.Ok(users.List()));
        app.MapPost("/api/users", (SaveUserInput input, UserRepository users, ProjectRepository projects, IPasswordHasher<UserAccount> hasher, HttpRequest request) =>
        {
            if (Validate(input, projects, creating: true) is { } error) return ApiResults.Error(error, 400);
            var user = new UserAccount
            {
                Id = IdGen.NewId(), Username = input.Username.Trim(), Role = input.Role, Enabled = input.Enabled,
                ProjectIds = input.Role == "admin" ? [] : input.ProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [],
                EditableProjectIds = input.Role == "admin" ? [] : input.EditableProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [],
                DocumentProjectIds = input.Role == "admin" ? [] : input.DocumentProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [],
                EditableDocumentProjectIds = input.Role == "admin" ? [] : input.EditableDocumentProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [],
                CreatedAt = Clock.NowIso(), TokenVersion = Guid.NewGuid().ToString("N"),
            };
            user.PasswordHash = hasher.HashPassword(user, input.Password!);
            try { users.Create(user); }
            catch (Exception ex) when (PersistenceErrors.IsConstraintViolation(ex)) { return ApiResults.Error("用户名已存在或项目已被删除，请刷新重试", 409); }
            return Results.Created($"{request.PathBase}/api/users/{user.Id}", user);
        });
        app.MapPut("/api/users/{id}", (string id, SaveUserInput input, AccessControl access, UserRepository users, ProjectRepository projects, IPasswordHasher<UserAccount> hasher) =>
        {
            var user = users.Get(id);
            if (user is null) return ApiResults.Error("账户不存在", 404);
            if (Validate(input, projects, creating: false) is { } error) return ApiResults.Error(error, 400);
            if (user.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase) &&
                (input.Username.Trim() != "superadmin" || input.Role != "admin" || !input.Enabled))
                return ApiResults.Error("内置管理员不能改名、降级或停用", 400);
            if (id == access.Current!.Id && (input.Role != "admin" || !input.Enabled))
                return ApiResults.Error("不能降级或停用当前登录账户", 400);
            user.Username = input.Username.Trim(); user.Role = input.Role; user.Enabled = input.Enabled;
            user.ProjectIds = input.Role == "admin" ? [] : input.ProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [];
            user.EditableProjectIds = input.Role == "admin" ? [] : input.EditableProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [];
            user.DocumentProjectIds = input.Role == "admin" ? [] : input.DocumentProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [];
            user.EditableDocumentProjectIds = input.Role == "admin" ? [] : input.EditableDocumentProjectIds?.Distinct(StringComparer.Ordinal).ToList() ?? [];
            if (!string.IsNullOrEmpty(input.Password)) user.PasswordHash = hasher.HashPassword(user, input.Password);
            user.TokenVersion = Guid.NewGuid().ToString("N");
            try { users.Update(user); }
            catch (Exception ex) when (PersistenceErrors.IsConstraintViolation(ex)) { return ApiResults.Error("用户名已存在或项目已被删除，请刷新重试", 409); }
            return Results.Ok(user);
        });
        app.MapDelete("/api/users/{id}", (string id, AccessControl access, UserRepository users) =>
        {
            var user = users.Get(id);
            if (user is null) return ApiResults.Error("账户不存在", 404);
            if (user.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase) || id == access.Current!.Id)
                return ApiResults.Error("不能删除内置管理员或当前登录账户", 400);
            users.Delete(id);
            return Results.NoContent();
        });
    }

    private static string? PasswordError(string? password) => string.IsNullOrWhiteSpace(password) || password.Length < 6 || password.Length > 128 ? "密码长度需为 6–128 个字符，且不能全为空白" : null;
    private static string? Validate(SaveUserInput input, ProjectRepository projects, bool creating)
    {
        if (string.IsNullOrWhiteSpace(input.Username) || !Regex.IsMatch(input.Username.Trim(), "^[a-zA-Z0-9_.@-]{1,64}$")) return "用户名需为 1–64 位字母、数字或 _ . @ -";
        if (input.Role is not ("admin" or "user")) return "无效的账户角色";
        if ((creating || !string.IsNullOrEmpty(input.Password)) && PasswordError(input.Password) is { } error) return error;
        if (input.Role == "user" && (input.ProjectIds ?? []).Any(id => string.IsNullOrWhiteSpace(id) || projects.Get(id) is null)) return "勾选的项目不存在";
        if (input.Role == "user" && (input.EditableProjectIds ?? []).Except(input.ProjectIds ?? [], StringComparer.Ordinal).Any())
            return "可编辑的项目必须同时勾选查看权限";
        return null;
    }
}
