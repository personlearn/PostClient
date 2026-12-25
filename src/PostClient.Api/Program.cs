using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using PostClient.Api;
using PostClient.Api.Auth;
using PostClient.Api.Endpoints;
using PostClient.Api.Mcp;
using PostClient.Core;
using PostClient.Data;

if (args.Contains("--mcp-stdio"))
{
    return await McpStdioHost.RunAsync(args);
}

// 以程序所在目录为内容根：无论从哪个工作目录启动，都能找到 wwwroot 与 appsettings.json
var baseDir = AppContext.BaseDirectory;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = baseDir,
    WebRootPath = Path.Combine(baseDir, "wwwroot"),
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    o.SerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
    o.SerializerOptions.AllowTrailingCommas = true;
    o.SerializerOptions.ReadCommentHandling = JsonCommentHandling.Skip;
});

var dbPath = DbPathResolver.Resolve(builder.Configuration);
var db = new Database(dbPath);
db.Initialize();
builder.Services.AddSingleton(db);
builder.Services.AddSingleton<IDbContextFactory<PostClientDbContext>>(db);
builder.Services.AddSingleton<ProjectRepository>();
builder.Services.AddSingleton<EndpointRepository>();
        builder.Services.AddSingleton<ProjectDocumentRepository>();
builder.Services.AddSingleton<ProjectLocalFileRepository>();
builder.Services.AddPostClientAuth(builder.Configuration, db);
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.StatusCode = 429;
        await ctx.HttpContext.Response.WriteAsJsonAsync(new { error = "登录尝试过于频繁，请稍后重试" }, ct);
    };
});

builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<PostClientTools>();

builder.Services.AddHttpClient("proxy")
    .RemoveAllLoggers() // Debug URLs may contain interpolated project variable values.
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AutomaticDecompression = DecompressionMethods.All,
    });

var app = builder.Build();
app.Logger.LogInformation("PostClient 数据库：{DbPath}", db.DbPath);

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<AccessMiddleware>();
app.UseRateLimiter();

app.UseStaticFiles();

app.MapAuthApi();
app.MapProjectsApi();
app.MapProjectVariablesApi();
app.MapProjectDocumentsApi();
app.MapEndpointsApi();
app.MapCurlApi();
app.MapExportApi();
app.MapHttpApi();
app.MapMcp("/mcp");

var indexFile = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(baseDir, "wwwroot"), "index.html");
// Both the explicit index URL and SPA routes need the IIS application's path base.
app.MapMethods("/index.html", [HttpMethods.Get, HttpMethods.Head], WriteSpaIndex);
app.MapFallback(WriteSpaIndex);

app.Run();
return 0;

async Task WriteSpaIndex(HttpContext ctx)
{
    if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp"))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        await ctx.Response.WriteAsJsonAsync(new { error = "Not Found" });
        return;
    }
    if (!File.Exists(indexFile))
    {
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.WriteAsync("前端尚未构建：请在 web 目录执行 npm install && npm run build（开发模式可执行 npm run dev 后访问 http://localhost:5173）。");
        return;
    }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    ctx.Response.Headers.CacheControl = "no-cache";
    var appBase = ctx.Request.PathBase.ToUriComponent().TrimEnd('/') + "/";
    var html = await File.ReadAllTextAsync(indexFile, ctx.RequestAborted);
    html = html.Replace("<base href=\"/\" />", $"<base href=\"{HtmlEncoder.Default.Encode(appBase)}\" />", StringComparison.Ordinal);
    await ctx.Response.WriteAsync(html, ctx.RequestAborted);
}

public partial class Program { }
