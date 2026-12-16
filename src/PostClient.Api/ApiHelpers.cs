namespace PostClient.Api;

public static class ApiResults
{
    public static IResult Error(string message, int statusCode) => Results.Json(new { error = message }, statusCode: statusCode);
}

public static class DbPathResolver
{
    /// <summary>数据库路径解析顺序：配置 Data:DbPath → 环境变量 POSTCLIENT_DB → 环境变量 POSTCLIENT_DATA_DIR/postclient.db → 程序目录/data/postclient.db。</summary>
    public static string Resolve(IConfiguration config)
    {
        var configured = config["Data:DbPath"];
        if (!string.IsNullOrWhiteSpace(configured)) return configured;
        var envDb = Environment.GetEnvironmentVariable("POSTCLIENT_DB");
        if (!string.IsNullOrWhiteSpace(envDb)) return envDb;
        var dataDir = Environment.GetEnvironmentVariable("POSTCLIENT_DATA_DIR");
        if (string.IsNullOrWhiteSpace(dataDir)) dataDir = Path.Combine(AppContext.BaseDirectory, "data");
        return Path.Combine(dataDir, "postclient.db");
    }
}