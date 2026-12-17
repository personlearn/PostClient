using Microsoft.EntityFrameworkCore.Design;

namespace PostClient.Data;

/// <summary>EF CLI 使用独立的设计时上下文，不启动 Web/MCP，也不会初始化管理员。</summary>
public sealed class PostClientDbContextFactory : IDesignTimeDbContextFactory<PostClientDbContext>
{
    public PostClientDbContext CreateDbContext(string[] args)
    {
        var dbPath = Environment.GetEnvironmentVariable("POSTCLIENT_DB");
        var index = Array.IndexOf(args, "--db-path");
        if (index >= 0 && index + 1 < args.Length) dbPath = args[index + 1];
        if (string.IsNullOrWhiteSpace(dbPath)) dbPath = Path.Combine(AppContext.BaseDirectory, "data", "postclient.db");
        return new Database(dbPath).CreateDbContext();
    }
}
