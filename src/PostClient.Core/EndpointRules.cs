using System.Text.RegularExpressions;
using PostClient.Core.Schema;

namespace PostClient.Core;

/// <summary>接口定义的规范化与校验规则。</summary>
public static class EndpointRules
{
    public static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];
    public static readonly string[] Statuses = ["active", "deprecated", "draft"];
    public static readonly string[] BodyTypes = ["none", "json", "urlencoded", "multipart", "raw"];
    public static readonly string[] AuthTypes = ["none", "bearer", "basic"];

    private static readonly Regex PathParamRx = new(@"\{([^{}/]+)\}", RegexOptions.Compiled);

    private static readonly Regex ScriptVariableRx = new(@"\A[A-Za-z_][A-Za-z0-9_.-]{0,63}\z", RegexOptions.Compiled);
    private static readonly Regex HeaderNameRx = new(@"\A[!#$%&'*+.^_`|~0-9A-Za-z-]{1,128}\z", RegexOptions.Compiled);

    public const int MaxTags = 20;

    public static List<string> NormalizeTags(IEnumerable<string>? tags) => tags?
        .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim())
        .Distinct(StringComparer.Ordinal).ToList() ?? [];

    public static bool IsValidMethod(string? method) =>
        !string.IsNullOrWhiteSpace(method) && Methods.Contains(method.Trim().ToUpperInvariant());

    public static string NormalizePath(string? path)
    {
        var p = (path ?? "").Trim();
        if (p.Length == 0) return "/";
        if (!p.StartsWith('/')) p = "/" + p;
        return p;
    }

    /// <summary>从路径模板中提取 {param} 名称（去重，保持出现顺序）。</summary>
    public static List<string> ExtractPathParamNames(string? path)
    {
        var names = new List<string>();
        foreach (Match m in PathParamRx.Matches(path ?? ""))
        {
            var n = m.Groups[1].Value.Trim();
            if (n.Length > 0 && !names.Contains(n)) names.Add(n);
        }
        return names;
    }

    /// <summary>
    /// 原地规范化并校验接口定义。返回 null 表示通过，否则返回错误信息。
    /// </summary>
    public static string? NormalizeAndValidate(EndpointDetail ep)
    {
        ep.Name = (ep.Name ?? "").Trim();
        if (ep.Name.Length == 0) return "接口名称不能为空";
        if (ep.Name.Length > 200) return "接口名称不能超过 200 个字符";

        ep.Method = (ep.Method ?? "").Trim().ToUpperInvariant();
        if (!IsValidMethod(ep.Method)) return $"不支持的请求方法：{ep.Method}（可选 {string.Join(" / ", Methods)}）";

        ep.Path = NormalizePath(ep.Path);
        if (ep.Path.Any(char.IsWhiteSpace)) return "接口路径不能包含空白字符";
        if (ep.Path.Length > 1000) return "接口路径过长（最多 1000 个字符）";

        ep.Tag = TrimOrNull(ep.Tag);
        if (ep.Tag is { Length: > 100 }) return "分组名称不能超过 100 个字符";
        if (ep.Tags is not null)
        {
            ep.Tags = NormalizeTags(ep.Tags);
            if (ep.Tags.Count > MaxTags) return "每个接口最多可添加 20 个标签";
            if (ep.Tags.Any(tag => tag.Length > 50 || tag.Any(char.IsControl)))
                return "标签不能超过 50 个字符或包含控制字符";
        }
        ep.Summary = TrimOrNull(ep.Summary);
        ep.Description = TrimOrNull(ep.Description);
        ep.Status = string.IsNullOrWhiteSpace(ep.Status) ? "active" : ep.Status.Trim().ToLowerInvariant();
        if (!Statuses.Contains(ep.Status)) return $"不支持的状态：{ep.Status}（可选 {string.Join(" / ", Statuses)}）";

        ep.Request ??= new RequestDef();
        var req = ep.Request;
        if (req.PreRequest is { } script)
        {
            if (NormalizePreRequest(script) is { } scriptError) return scriptError;
            if (!script.Enabled && script.Source.Length == 0) req.PreRequest = null;
        }
        req.Headers = CleanParams(req.Headers, keepEmptyName: false);
        req.PathParams = CleanParams(req.PathParams, keepEmptyName: false);
        req.QueryParams = CleanParams(req.QueryParams, keepEmptyName: false);
        // 路径参数：保证路径模板里的 {x} 都有对应定义，去掉模板里已不存在的项
        var names = ExtractPathParamNames(ep.Path);
        var byName = req.PathParams.Where(p => p.Name.Length > 0).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First());
        var newPathParams = new List<ParamDef>();
        foreach (var n in names)
        {
            if (byName.TryGetValue(n, out var existing))
            {
                existing.Required = true;
                newPathParams.Add(existing);
            }
            else newPathParams.Add(new ParamDef { Name = n, Required = true, Example = "" });
        }
        req.PathParams = newPathParams;

        req.Body ??= new RequestBodyDef();
        var body = req.Body;
        body.Type = string.IsNullOrWhiteSpace(body.Type) ? "none" : body.Type.Trim().ToLowerInvariant();
        if (!BodyTypes.Contains(body.Type)) return $"不支持的请求体类型：{body.Type}（可选 {string.Join(" / ", BodyTypes)}）";
        switch (body.Type)
        {
            case "none":
                body.ContentType = null;
                body.Fields = null;
                body.Schema = null;
                body.Example = null;
                body.RawText = null;
                break;
            case "json":
                body.ContentType = string.IsNullOrWhiteSpace(body.ContentType) ? "application/json" : body.ContentType!.Trim();
                body.Fields = null;
                body.RawText = null;
                if (!SchemaJson.TryNormalizeSchema(body.Schema, out var requestSchema, out var requestSchemaError)) return $"请求体 Schema 校验失败：{requestSchemaError}";
                body.Schema = requestSchema;
                body.Example = SchemaJson.NormalizeExample(body.Example);
                break;
            case "urlencoded":
                body.ContentType = string.IsNullOrWhiteSpace(body.ContentType) ? "application/x-www-form-urlencoded" : body.ContentType!.Trim();
                body.Fields = CleanParams(body.Fields, keepEmptyName: false);
                body.Schema = null;
                body.Example = null;
                body.RawText = null;
                break;
            case "multipart":
                body.ContentType = string.IsNullOrWhiteSpace(body.ContentType) ? "multipart/form-data" : body.ContentType!.Trim();
                body.Fields = CleanParams(body.Fields, keepEmptyName: false);
                body.Schema = null;
                body.Example = null;
                body.RawText = null;
                break;
            case "raw":
                body.ContentType = string.IsNullOrWhiteSpace(body.ContentType) ? "text/plain" : body.ContentType!.Trim();
                body.Fields = null;
                body.Schema = null;
                body.Example = null;
                body.RawText ??= "";
                break;
        }

        req.Auth ??= new AuthDef();
        req.Auth.Type = string.IsNullOrWhiteSpace(req.Auth.Type) ? "none" : req.Auth.Type.Trim().ToLowerInvariant();
        if (!AuthTypes.Contains(req.Auth.Type)) return $"不支持的认证类型：{req.Auth.Type}（可选 {string.Join(" / ", AuthTypes)}）";

        ep.Responses ??= new List<ResponseDef>();
        var responses = new List<ResponseDef>();
        foreach (var r in ep.Responses)
        {
            if (r is null) continue;
            if (r.Status is < 100 or > 599) return $"响应状态码无效：{r.Status}（应为 100-599）";
            r.Description = (r.Description ?? "").Trim();
            r.Headers = CleanParams(r.Headers, keepEmptyName: false);
            r.RawText = string.IsNullOrWhiteSpace(r.RawText) ? null : r.RawText;
            if (!SchemaJson.TryNormalizeSchema(r.Schema, out var responseSchema, out var responseSchemaError)) return $"响应 {r.Status} Schema 校验失败：{responseSchemaError}";
            r.Schema = responseSchema;
            r.Example = SchemaJson.NormalizeExample(r.Example);
            responses.Add(r);
        }
        ep.Responses = responses;
        return null;
    }

    private static string? NormalizePreRequest(PreRequestDef script)
    {
        script.Source ??= "";
        if (script.Source.Length > 32000) return "Pre-request 脚本最多 32000 个字符";
        if (script.Enabled && string.IsNullOrWhiteSpace(script.Source)) return "启用 Pre-request 时请填写脚本";
        script.Variables ??= [];
        script.OutputHeaders ??= [];
        if (script.Variables.Count > 100 || script.Variables.Any(name => name is null || !ScriptVariableRx.IsMatch(name)))
            return "Pre-request 脚本最多可选 100 个有效变量名";
        if (script.OutputHeaders.Count > 100 || script.OutputHeaders.Any(name => name is null || !HeaderNameRx.IsMatch(name)))
            return "Pre-request 脚本最多可声明 100 个有效的输出请求头";
        script.Variables = script.Variables.Distinct(StringComparer.Ordinal).ToList();
        script.OutputHeaders = script.OutputHeaders.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return null;
    }

    private static List<ParamDef> CleanParams(List<ParamDef>? list, bool keepEmptyName)
    {
        var result = new List<ParamDef>();
        if (list is null) return result;
        foreach (var p in list)
        {
            if (p is null) continue;
            p.Name = (p.Name ?? "").Trim();
            if (p.Name.Length == 0 && !keepEmptyName) continue;
            p.Type = string.IsNullOrWhiteSpace(p.Type) ? "string" : p.Type.Trim();
            p.Description = TrimOrNull(p.Description);
            p.Example ??= "";
            result.Add(p);
        }
        return result;
    }

    private static string? TrimOrNull(string? s)
    {
        var t = s?.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }
}