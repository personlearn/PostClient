using System.Text;
using System.Text.Json.Nodes;
using PostClient.Core.Schema;

namespace PostClient.Core.Markdown;

public sealed class MarkdownOptions
{
    /// <summary>导出时对 Authorization / Cookie 等敏感请求头脱敏。</summary>
    public bool MaskSecrets { get; set; }
    public string? BaseUrl { get; init; }
}

/// <summary>把接口定义渲染为 Markdown 风格的接口文档。</summary>
public static class MarkdownExporter
{
    private static string EscapeLabel(string label) => string.Concat(label.Select(c =>
        c <= 127 && (char.IsPunctuation(c) || char.IsSymbol(c)) ? "\\" + c : c.ToString()));

    public static string Endpoint(Project? project, EndpointDetail ep, int headingLevel = 2, MarkdownOptions? options = null)
    {
        options ??= new MarkdownOptions();
        int h = Math.Clamp(headingLevel, 1, 4);
        var h1 = new string('#', h);
        var h2 = new string('#', Math.Min(6, h + 1));
        var h3 = new string('#', Math.Min(6, h + 2));

        var sb = new StringBuilder();
        sb.AppendLine($"{h1} {ep.Name}");
        sb.AppendLine();
        sb.AppendLine($"`{ep.Method.ToUpperInvariant()}` `{ep.Path}`");
        sb.AppendLine();

        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(ep.Tag)) meta.Add($"分组：{ep.Tag}");
        if (ep.Tags is { Count: > 0 }) meta.Add($"标签：{string.Join("、", ep.Tags.Select(EscapeLabel))}");
        if (ep.Status == "deprecated") meta.Add("状态：已废弃");
        else if (ep.Status == "draft") meta.Add("状态：草稿");
        if (meta.Count > 0)
        {
            sb.AppendLine($"> {string.Join(" ｜ ", meta)}");
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(ep.Summary))
        {
            sb.AppendLine(ep.Summary!.Trim());
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(ep.Description))
        {
            sb.AppendLine(ep.Description!.Trim());
            sb.AppendLine();
        }

        var req = ep.Request ?? new RequestDef();

        // ---- 请求头 ----
        var headers = (req.Headers ?? new List<ParamDef>()).Where(x => !string.IsNullOrWhiteSpace(x.Name)).ToList();
        if (headers.Count > 0)
        {
            sb.AppendLine($"{h2} 请求头");
            sb.AppendLine();
            AppendParamTable(sb, headers, options, includeType: false);
            sb.AppendLine();
        }

        // ---- 认证 ----
        if (req.Auth is { Type: "bearer" or "basic" })
        {
            sb.AppendLine($"{h2} 认证");
            sb.AppendLine();
            if (req.Auth.Type == "bearer")
            {
                var token = string.IsNullOrEmpty(req.Auth.Token) ? "<token>" : req.Auth.Token!;
                sb.AppendLine(options.MaskSecrets && !VariableReference.IsReference(token) ? "- 类型：Bearer Token" : $"- 类型：Bearer Token（示例：`Bearer {token}`）");
            }
            else
            {
                sb.AppendLine(options.MaskSecrets && !VariableReference.IsReference(req.Auth.Password)
                    ? $"- 类型：HTTP Basic（用户名：`{req.Auth.Username}`）"
                    : $"- 类型：HTTP Basic（用户名：`{req.Auth.Username}`，密码：`{req.Auth.Password}`）");
            }
            sb.AppendLine();
        }

        // ---- Path / Query 参数 ----
        AppendParamSection(sb, h2, "Path 参数", req.PathParams, options);
        AppendParamSection(sb, h2, "Query 参数", req.QueryParams, options);

        // ---- 请求体 ----
        sb.AppendLine($"{h2} 请求体");
        sb.AppendLine();
        AppendBody(sb, req.Body ?? new RequestBodyDef(), options);

        if (req.PreRequest is { Enabled: true, Source.Length: > 0 } script)
        {
            sb.AppendLine($"{h2} Pre-request 脚本");
            sb.AppendLine();
            sb.AppendLine("在线调试会在发送前运行此脚本。使用下方 cURL 示例时，先按脚本计算所需的请求头。");
            if (script.Variables.Count > 0) sb.AppendLine($"- 项目变量：{string.Join("、", script.Variables.Select(name => $"`{name}`"))}");
            if (script.OutputHeaders.Count > 0) sb.AppendLine($"- 输出请求头：{string.Join("、", script.OutputHeaders.Select(name => $"`{EscapeLabel(name)}`"))}");
            sb.AppendLine();
            sb.AppendLine(FencedCode("javascript", script.Source));
            sb.AppendLine();
        }

        // ---- 响应 ----
        sb.AppendLine($"{h2} 响应");
        sb.AppendLine();
        var responses = ep.Responses ?? new List<ResponseDef>();
        if (responses.Count == 0)
        {
            sb.AppendLine("暂无响应定义");
            sb.AppendLine();
        }
        foreach (var r in responses.OrderBy(r => r.Status))
        {
            var title = $"{h3} {r.Status} {r.Description}".TrimEnd();
            sb.AppendLine(title);
            sb.AppendLine();
            var rh = (r.Headers ?? new List<ParamDef>()).Where(x => !string.IsNullOrWhiteSpace(x.Name)).ToList();
            if (rh.Count > 0)
            {
                sb.AppendLine("**响应头**");
                sb.AppendLine();
                AppendParamTable(sb, rh, options, includeType: false);
                sb.AppendLine();
            }
            AppendJsonPart(sb, r.Schema, r.Example, r.RawText);
            sb.AppendLine();
        }

        // ---- cURL 示例 ----
        sb.AppendLine($"{h2} cURL 示例");
        sb.AppendLine();
        sb.AppendLine("```bash");
        sb.AppendLine(CurlGenerator.Generate(ep, options.BaseUrl ?? project?.BaseUrl, options.MaskSecrets));
        sb.AppendLine("```");
        sb.AppendLine();
        return Normalize(sb);
    }

    public static string Project(Project project, IReadOnlyList<EndpointDetail> endpoints, MarkdownOptions? options = null)
    {
        options ??= new MarkdownOptions();
        var sb = new StringBuilder();
        sb.AppendLine($"# {project.Name} 接口文档");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(project.Description))
        {
            sb.AppendLine(project.Description!.Trim());
            sb.AppendLine();
        }
        sb.AppendLine($"- 项目标识：`{project.Key}`");
        var baseUrl = options.BaseUrl ?? project.BaseUrl;
        if (!string.IsNullOrWhiteSpace(baseUrl)) sb.AppendLine($"- Base URL：`{baseUrl}`");
        sb.AppendLine($"- 接口数量：{endpoints.Count}");
        sb.AppendLine($"- 文档生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();

        const string defaultGroup = "默认分组";
        var groups = endpoints
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Tag) ? defaultGroup : e.Tag!.Trim())
            .Select(g => new
            {
                Tag = g.Key,
                Items = g.OrderBy(x => x.SortOrder)
                    .ThenBy(x => x.Path, StringComparer.Ordinal)
                    .ThenBy(x => x.Method, StringComparer.Ordinal)
                    .ToList(),
            })
            .OrderBy(g => g.Tag == defaultGroup ? 1 : 0)
            .ThenBy(g => g.Tag, StringComparer.Ordinal)
            .ToList();

        sb.AppendLine("## 目录");
        sb.AppendLine();
        foreach (var g in groups)
        {
            sb.AppendLine($"- **{g.Tag}**");
            foreach (var e in g.Items)
                sb.AppendLine($"  - [{e.Name}](#{Anchor(e.Name)})");
        }
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        foreach (var g in groups)
        {
            sb.AppendLine($"## {g.Tag}");
            sb.AppendLine();
            foreach (var e in g.Items)
            {
                sb.AppendLine(Endpoint(project, e, 3, options));
                sb.AppendLine("---");
                sb.AppendLine();
            }
        }

        sb.AppendLine("*本文档由 PostClient 自动生成*");
        return Normalize(sb);
    }

    /// <summary>统一使用 LF 换行，保证导出文档在 Git 中的 diff 稳定。</summary>
    private static string Normalize(StringBuilder sb) => sb.ToString().Replace("\r\n", "\n");

    private static void AppendParamSection(StringBuilder sb, string h2, string title, List<ParamDef>? list, MarkdownOptions options)
    {
        sb.AppendLine($"{h2} {title}");
        sb.AppendLine();
        var items = (list ?? new List<ParamDef>()).Where(x => !string.IsNullOrWhiteSpace(x.Name)).ToList();
        if (items.Count == 0)
        {
            sb.AppendLine("无");
            sb.AppendLine();
            return;
        }
        AppendParamTable(sb, items, options, includeType: true);
        sb.AppendLine();
    }

    private static void AppendParamTable(StringBuilder sb, List<ParamDef> items, MarkdownOptions options, bool includeType)
    {
        if (includeType)
        {
            sb.AppendLine("| 名称 | 类型 | 必填 | 示例值 | 说明 |");
            sb.AppendLine("| --- | --- | :---: | --- | --- |");
            foreach (var p in items)
            {
                string example = p.Example ?? "";
                if (options.MaskSecrets && CurlGenerator.IsSecretHeader(p.Name)) example = VariableReference.MaskHeader(example);
                sb.AppendLine($"| {Cell(p.Name)} | {Cell(p.Type)} | {(p.Required ? "是" : "否")} | {Cell(example)} | {Cell(p.Description)} |");
            }
        }
        else
        {
            sb.AppendLine("| 名称 | 必填 | 示例值 | 说明 |");
            sb.AppendLine("| --- | :---: | --- | --- |");
            foreach (var p in items)
            {
                string example = p.Example ?? "";
                if (options.MaskSecrets && CurlGenerator.IsSecretHeader(p.Name)) example = VariableReference.MaskHeader(example);
                sb.AppendLine($"| {Cell(p.Name)} | {(p.Required ? "是" : "否")} | {Cell(example)} | {Cell(p.Description)} |");
            }
        }
    }

    private static void AppendBody(StringBuilder sb, RequestBodyDef body, MarkdownOptions options)
    {
        switch (body.Type)
        {
            case "json":
                if (body.Schema is null && body.Example is null)
                {
                    sb.AppendLine("无");
                    sb.AppendLine();
                    return;
                }
                if (!string.IsNullOrWhiteSpace(body.ContentType)) sb.AppendLine($"Content-Type：`{body.ContentType}`");
                sb.AppendLine();
                AppendJsonPart(sb, body.Schema, body.Example, null);
                sb.AppendLine();
                break;
            case "urlencoded":
            case "multipart":
            {
                if (!string.IsNullOrWhiteSpace(body.ContentType)) sb.AppendLine($"Content-Type：`{body.ContentType}`");
                sb.AppendLine();
                var fields = (body.Fields ?? new List<ParamDef>()).Where(f => !string.IsNullOrWhiteSpace(f.Name)).ToList();
                if (fields.Count == 0)
                {
                    sb.AppendLine("无");
                    sb.AppendLine();
                    return;
                }
                sb.AppendLine("| 名称 | 类型 | 必填 | 示例值 | 说明 |");
                sb.AppendLine("| --- | --- | :---: | --- | --- |");
                foreach (var f in fields)
                    sb.AppendLine($"| {Cell(f.Name)} | {Cell(f.Type)} | {(f.Required ? "是" : "否")} | {Cell(f.Example)} | {Cell(f.Description)} |");
                sb.AppendLine();
                break;
            }
            case "raw":
                sb.AppendLine($"Content-Type：`{body.ContentType ?? "text/plain"}`");
                sb.AppendLine();
                if (!string.IsNullOrEmpty(body.RawText))
                {
                    sb.AppendLine(FencedCode(LangFromContentType(body.ContentType), body.RawText!));
                    sb.AppendLine();
                }
                else sb.AppendLine("无");
                break;
            default:
                sb.AppendLine("无");
                sb.AppendLine();
                break;
        }
    }

    private static void AppendJsonPart(StringBuilder sb, JsonNode? schema, JsonNode? example, string? rawText)
    {
        schema = SchemaJson.NormalizeForRead(schema);
        example = SchemaJson.NormalizeExample(example);
        var fields = SchemaFlattener.Flatten(schema);
        if (fields.Count > 0)
        {
            sb.AppendLine("| 字段 | 类型 | 必填 | 说明 |");
            sb.AppendLine("| --- | --- | :---: | --- |");
            foreach (var f in fields)
                sb.AppendLine($"| {Cell(f.Name)} | {Cell(f.Type)} | {(f.Required ? "是" : "否")} | {Cell(FieldNote(f))} |");
            sb.AppendLine();
        }
        if (example is not null)
        {
            sb.AppendLine(FencedCode("json", JsonDefaults.SerializeIndented(example)));
            sb.AppendLine();
        }
        else if (!string.IsNullOrEmpty(rawText))
        {
            sb.AppendLine(FencedCode("text", rawText!));
            sb.AppendLine();
        }
    }

    private static string? FieldNote(SchemaField f)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(f.Description)) parts.Add(f.Description!.Trim());
        if (!string.IsNullOrWhiteSpace(f.Enum)) parts.Add($"枚举：{f.Enum}");
        if (!string.IsNullOrWhiteSpace(f.Format)) parts.Add($"格式：{f.Format}");
        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private static string FencedCode(string lang, string content)
    {
        var fenceLength = 3;
        var backticks = 0;
        foreach (var c in content)
        {
            backticks = c == '`' ? backticks + 1 : 0;
            fenceLength = Math.Max(fenceLength, backticks + 1);
        }
        var fence = new string('`', fenceLength);
        var trimmed = content.TrimEnd('\n', '\r');
        return $"{fence}{lang}\n{trimmed}\n{fence}";
    }

    private static string LangFromContentType(string? contentType)
    {
        var ct = (contentType ?? "").ToLowerInvariant();
        if (ct.Contains("json")) return "json";
        if (ct.Contains("xml")) return "xml";
        if (ct.Contains("html")) return "html";
        return "text";
    }

    /// <summary>Markdown 表格单元格转义。</summary>
    private static string Cell(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "—";
        var t = s.Trim().Replace("|", "\\|").Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
        return t.Length == 0 ? "—" : t;
    }

    /// <summary>GitHub 风格标题锚点（保留中英文与数字，空格转 -）。</summary>
    public static string Anchor(string text)
    {
        var sb = new StringBuilder();
        foreach (var ch in text.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_') sb.Append(ch);
            else if (char.IsWhiteSpace(ch)) sb.Append('-');
        }
        return sb.ToString();
    }
}