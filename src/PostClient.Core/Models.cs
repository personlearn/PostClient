using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

namespace PostClient.Core;

/// <summary>全局统一的 JSON 序列化配置（API、落库、导出共用）。</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static readonly JsonSerializerOptions Indented = new(Options) { WriteIndented = true };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static string SerializeIndented<T>(T value) => JsonSerializer.Serialize(value, Indented);
    public static T? Deserialize<T>(string? json) => string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, Options);
}

public static class Clock
{
    public static string NowIso() => DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
}

public sealed record ProjectEnvironment(string Name, string BaseUrl)
{
    // Older rows did not store an ID. Keep their derived ID when the environment is edited.
    public string Id { get; init; } = Name?.ToUpperInvariant() ?? "";
}

public sealed class Project
{
    public string Id { get; set; } = "";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? BaseUrl { get; set; }
    public List<ProjectEnvironment>? Environments { get; set; }
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    /// <summary>仅列表查询时填充，不落库。</summary>
    public int EndpointCount { get; set; }

    public bool TryResolveBaseUrl(string? environment, out string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(environment))
        {
            baseUrl = BaseUrl;
            return true;
        }
        var match = FindEnvironment(environment);
        baseUrl = match?.BaseUrl;
        return match is not null;
    }

    public ProjectEnvironment? FindEnvironment(string name) =>
        Environments?.Find(item => item.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
}

public sealed class ProjectDocument
{
    public string Id { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Title { get; set; } = "";
    public string DocumentType { get; set; } = "other";
    public string Content { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public bool IsPinned { get; set; }
    public int Version { get; set; } = 1;
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }
    public string? ChangeNote { get; set; }
}

public class ProjectLocalFile
{
    public string Id { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string? MimeType { get; set; }
    public string? Extension { get; set; }
    public long Size { get; set; }
    public string? ModifiedAt { get; set; }
    public List<string> Tags { get; set; } = [];
    public bool IsPinned { get; set; }
    public int Version { get; set; } = 1;
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }
}

public class ProjectLocalFileSummary : ProjectLocalFile
{
}

public sealed class ProjectDocumentSummary
{
    public string Id { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Title { get; set; } = "";
    public string DocumentType { get; set; } = "other";
    public List<string> Tags { get; set; } = [];
    public bool IsPinned { get; set; }
    public int Version { get; set; } = 1;
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string? CreatedBy { get; set; }
    public string? UpdatedBy { get; set; }
}
public sealed class ProjectDocumentRevision
{
    public long Id { get; set; }
    public string DocumentId { get; set; } = "";
    public int Version { get; set; }
    public string Title { get; set; } = "";
    public string DocumentType { get; set; } = "other";
    public string Content { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public bool IsPinned { get; set; }
    public string? ChangeNote { get; set; }
    public string? ChangedBy { get; set; }
    public string CreatedAt { get; set; } = "";
}
public class EndpointSummary
{
    public string Id { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Method { get; set; } = "GET";
    public string Path { get; set; } = "/";
    // The singular tag is the existing group field in the API.
    public string? Tag { get; set; }
    public List<string>? Tags { get; set; }
    public string? Summary { get; set; }
    public string Status { get; set; } = "active";
    public int SortOrder { get; set; }
    public int Version { get; set; } = 1;
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    /// <summary>跨项目搜索时填充。</summary>
    public string? ProjectKey { get; set; }
    public string? ProjectName { get; set; }
}

public class EndpointDetail : EndpointSummary
{
    public string? Description { get; set; }
    public RequestDef Request { get; set; } = new();
    public List<ResponseDef> Responses { get; set; } = new();
}

/// <summary>请求头 / 路径参数 / 查询参数 / 表单字段 的统一描述。</summary>
public sealed class ParamDef
{
    public string Name { get; set; } = "";
    /// <summary>string / integer / number / boolean / array / object / file 等。</summary>
    public string Type { get; set; } = "string";
    public bool Required { get; set; }
    public string? Description { get; set; }
    /// <summary>示例值；发送调试请求时作为默认值。</summary>
    public string? Example { get; set; }
}

public sealed class RequestBodyDef
{
    /// <summary>none / json / urlencoded / multipart / raw</summary>
    public string Type { get; set; } = "none";
    public string? ContentType { get; set; }
    /// <summary>urlencoded / multipart 的字段列表。</summary>
    public List<ParamDef>? Fields { get; set; }
    /// <summary>json 请求体的 JSON Schema。</summary>
    public JsonNode? Schema { get; set; }
    /// <summary>json 请求体示例。</summary>
    public JsonNode? Example { get; set; }
    /// <summary>raw 请求体文本。</summary>
    public string? RawText { get; set; }
}

public sealed class AuthDef
{
    /// <summary>none / bearer / basic</summary>
    public string Type { get; set; } = "none";
    public string? Token { get; set; }
    public string? Username { get; set; }
    public string? Password { get; set; }
}

public sealed class PreRequestDef
{
    public bool Enabled { get; set; }
    public string Source { get; set; } = "";
    public List<string> Variables { get; set; } = [];
    public List<string> OutputHeaders { get; set; } = [];
}

public sealed class RequestDef
{
    public List<ParamDef> Headers { get; set; } = new();
    public List<ParamDef> PathParams { get; set; } = new();
    public List<ParamDef> QueryParams { get; set; } = new();
    public RequestBodyDef Body { get; set; } = new();
    public AuthDef Auth { get; set; } = new();
    public PreRequestDef? PreRequest { get; set; }
}

public sealed class ResponseDef
{
    public int Status { get; set; } = 200;
    public string Description { get; set; } = "";
    public List<ParamDef> Headers { get; set; } = new();
    public JsonNode? Schema { get; set; }
    public JsonNode? Example { get; set; }
    public string? RawText { get; set; }
}

/// <summary>JSONL 导出的一条记录：一行一个接口。</summary>
public sealed class JsonlRecord
{
    public string ProjectKey { get; set; } = "";
    public EndpointDetail? Endpoint { get; set; }
}

public sealed class RevisionInfo
{
    public long Id { get; set; }
    public int Version { get; set; }
    public string CreatedAt { get; set; } = "";
    public string? Name { get; set; }
    public string? Method { get; set; }
    public string? Path { get; set; }
    public string? ChangeNote { get; set; }
    public string? ChangedBy { get; set; }
}
