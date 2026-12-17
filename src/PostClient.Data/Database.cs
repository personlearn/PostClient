using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PostClient.Data;

/// <summary>独立 EF Core 上下文的工厂，负责 SQLite 连接配置及启动迁移。</summary>
public sealed class Database : IDbContextFactory<PostClientDbContext>
{
    private readonly DbContextOptions<PostClientDbContext> _options;
    public string DbPath { get; }

    public Database(string dbPath)
    {
        DbPath = Path.GetFullPath(dbPath);
        var dir = Path.GetDirectoryName(DbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString();
        _options = new DbContextOptionsBuilder<PostClientDbContext>().UseSqlite(connectionString)
            .AddInterceptors(new SqliteConnectionSettings()).Options;
    }

    public PostClientDbContext CreateDbContext() => new(_options);

    public void Initialize()
    {
        using var context = CreateDbContext();
        context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        context.Database.Migrate();
    }
}

internal sealed class SqliteConnectionSettings : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Configure(connection);

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA synchronous=NORMAL;";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void Configure(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout=5000; PRAGMA synchronous=NORMAL;";
        command.ExecuteNonQuery();
    }
}
