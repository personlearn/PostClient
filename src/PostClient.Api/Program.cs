using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using PostClient.Api;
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
builder.Services.AddSingleton<ProjectRepository>();
builder.Services.AddSingleton<EndpointRepository>();

builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<PostClientTools>();

builder.Services.AddHttpClient("proxy")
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

// 可选 API Key 鉴权：配置了 Auth:ApiKey（或环境变量 POSTCLIENT_APIKEY）后，/api 与 /mcp 需要携带 X-Api-Key 或 Authorization: Bearer
var apiKey = builder.Configuration["Auth:ApiKey"];
if (string.IsNullOrWhiteSpace(apiKey)) apiKey = Environment.GetEnvironmentVariable("POSTCLIENT_APIKEY");
if (!string.IsNullOrWhiteSpace(apiKey))
{
    app.Use(async (ctx, next) =>
    {
        var path = ctx.Request.Path;
        if (path.StartsWithSegments("/api") || path.StartsWithSegments("/mcp"))
        {
            var provided = ctx.Request.Headers["X-Api-Key"].FirstOrDefault();
            if (string.IsNullOrEmpty(provided))
            {
                var auth = ctx.Request.Headers.Authorization.FirstOrDefault();
                if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    provided = auth["Bearer ".Length..].Trim();
            }
            if (!string.Equals(provided, apiKey, StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                await ctx.Response.WriteAsync("{\"error\":\"未授权：请提供有效的 API Key（X-Api-Key 或 Authorization: Bearer）\"}");
                return;
            }
        }
        await next();
    });
}

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapProjectsApi();
app.MapEndpointsApi();
app.MapCurlApi();
app.MapExportApi();
app.MapHttpApi();
app.MapMcp("/mcp");

var indexFile = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(baseDir, "wwwroot"), "index.html");
app.MapFallback(async ctx =>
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
    await ctx.Response.SendFileAsync(indexFile);
});

app.Run();
return 0;