using System.Text;
using System.Text.Json.Nodes;

namespace PostClient.Core.Markdown;

/// <summary>根据接口定义生成可直接执行的 cURL 示例命令。</summary>
public static class CurlGenerator
{
    private static readonly HashSet<string> SecretHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Cookie", "Set-Cookie", "X-Api-Key", "Api-Key", "X-Signature",
    };

    public static bool IsSecretHeader(string name) => SecretHeaders.Contains(name.Trim());

    public static string Generate(EndpointDetail ep, string? baseUrl, bool maskSecrets = false)
    {
        var req = ep.Request ?? new RequestDef();
        var body = req.Body ?? new RequestBodyDef();
        var url = BuildUrl(ep, baseUrl);

        var lines = new List<string> { $"curl -X {ep.Method.ToUpperInvariant()} {Quote(url)}" };

        var headers = new List<(string name, string value)>();
        bool hasAuthHeader = false, hasContentType = false;
        foreach (var h in req.Headers ?? new List<ParamDef>())
        {
            if (string.IsNullOrWhiteSpace(h.Name)) continue;
            var name = h.Name.Trim();
            if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase)) hasAuthHeader = true;
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                if (body.Type != "none") continue; // 由 body 统一输出，避免重复
                hasContentType = true;
            }
            var v = h.Example ?? "";
            if (maskSecrets && IsSecretHeader(name)) v = VariableReference.MaskHeader(v);
            headers.Add((name, v));
        }

        if (body.Type != "none" && !string.IsNullOrWhiteSpace(body.ContentType) && !hasContentType)
            headers.Add(("Content-Type", body.ContentType!));

        if (req.Auth?.Type == "bearer" && !hasAuthHeader)
        {
            var token = string.IsNullOrEmpty(req.Auth.Token) ? "<token>" : req.Auth.Token!;
            headers.Add(("Authorization", "Bearer " + (maskSecrets ? VariableReference.MaskValue(token) : token)));
        }

        foreach (var (name, value) in headers)
            lines.Add($"-H {Quote($"{name}: {value}")}");

        if (req.Auth?.Type == "basic" && !hasAuthHeader)
        {
            var user = req.Auth.Username ?? "";
            var pass = req.Auth.Password ?? "";
            lines.Add($"-u {Quote(user + ":" + (maskSecrets ? VariableReference.MaskValue(pass) : pass))}");
        }

        switch (body.Type)
        {
            case "json":
                if (body.Example is not null)
                    lines.Add($"-d {Quote(CompactJson(body.Example))}");
                break;
            case "urlencoded":
            {
                var pairs = (body.Fields ?? new List<ParamDef>())
                    .Where(f => !string.IsNullOrWhiteSpace(f.Name))
                    .Select(f => $"{EncodeComponent(f.Name)}={EncodeComponent(f.Example ?? "")}");
                var joined = string.Join("&", pairs);
                if (joined.Length > 0) lines.Add($"-d {Quote(joined)}");
                break;
            }
            case "raw":
                if (!string.IsNullOrEmpty(body.RawText))
                    lines.Add($"-d {Quote(body.RawText!)}");
                break;
            case "multipart":
                foreach (var f in body.Fields ?? new List<ParamDef>())
                {
                    if (string.IsNullOrWhiteSpace(f.Name)) continue;
                    if (string.Equals(f.Type, "file", StringComparison.OrdinalIgnoreCase))
                        lines.Add($"-F {Quote($"{f.Name}=@{(string.IsNullOrEmpty(f.Example) ? "file" : f.Example)}")}");
                    else
                        lines.Add($"-F {Quote($"{f.Name}={f.Example ?? ""}")}");
                }
                break;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            sb.Append(lines[i]);
            if (i < lines.Count - 1) sb.Append(" \\\n  ");
        }
        return sb.ToString();
    }

    public static string BuildUrl(EndpointDetail ep, string? baseUrl)
    {
        var origin = (baseUrl ?? "").Trim().TrimEnd('/');
        var path = string.IsNullOrEmpty(ep.Path) ? "/" : ep.Path;
        if (!path.StartsWith('/')) path = "/" + path;

        foreach (var p in ep.Request?.PathParams ?? new List<ParamDef>())
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            var val = string.IsNullOrEmpty(p.Example) ? "{" + p.Name + "}" : p.Example!;
            path = path.Replace("{" + p.Name + "}", val);
        }

        var qs = new List<string>();
        foreach (var q in ep.Request?.QueryParams ?? new List<ParamDef>())
        {
            if (string.IsNullOrWhiteSpace(q.Name)) continue;
            qs.Add($"{EncodeComponent(q.Name)}={EncodeComponent(q.Example ?? "")}");
        }
        var query = qs.Count > 0 ? "?" + string.Join("&", qs) : "";
        return origin + path + query;
    }

    /// <summary>单个参数值编码；包含 {xxx} 模板占位符时保持原样。</summary>
    private static string EncodeComponent(string value)
    {
        if (value.Contains('{') && value.Contains('}')) return value;
        return Uri.EscapeDataString(value);
    }

    public static string CompactJson(JsonNode node) => node.ToJsonString(JsonDefaults.Options);

    /// <summary>POSIX shell 单引号转义。</summary>
    public static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";
}