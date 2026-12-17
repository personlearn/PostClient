using Microsoft.Extensions.Logging.Console;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using PostClient.Core;
using PostClient.Data;
using PostClient.Api.Auth;

namespace PostClient.Api.Mcp;

/// <summary>
/// stdio 模式的 MCP 宿主：`PostClient.Api --mcp-stdio` 启动，供本地 MCP 客户端通过标准输入输出直接调用。
/// 与 Web 进程直连同一个 SQLite 文件（WAL + busy_timeout 支持多进程）。
/// </summary>
public static class McpStdioHost
{
    public static async Task<int> RunAsync(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args.Where(arg => arg != "--mcp-stdio").ToArray(),
            ContentRootPath = AppContext.BaseDirectory,
        });

        // 重要：stdio 模式下 stdout 只能输出 MCP 协议消息，日志必须走 stderr
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        var dbPath = DbPathResolver.Resolve(builder.Configuration);
        var db = new Database(dbPath);
        db.Initialize();

        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<IDbContextFactory<PostClientDbContext>>(db);
        builder.Services.AddSingleton<ProjectRepository>();
        builder.Services.AddSingleton<EndpointRepository>();
        builder.Services.AddPostClientAuth(builder.Configuration, db, stdio: true);
        var stdioToken = Environment.GetEnvironmentVariable("POSTCLIENT_MCP_TOKEN");
        var users = new UserRepository(db);
        var tokens = new JwtTokens(builder.Configuration, users);
        if (AccessControl.Resolve(tokens.Validate(stdioToken), users) is null)
        {
            Console.Error.WriteLine("MCP stdio 需要有效的 POSTCLIENT_MCP_TOKEN：请先通过 /api/auth/login 获取 JWT。");
            return 1;
        }
        builder.Services.AddMcpServer()
            .WithStdioServerTransport()
            .WithTools<PostClientTools>();

        using var host = builder.Build();
        await host.RunAsync();
        return 0;
    }
}
