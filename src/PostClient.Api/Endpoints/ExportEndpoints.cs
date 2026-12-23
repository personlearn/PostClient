using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Core.Markdown;
using PostClient.Data;

namespace PostClient.Api.Endpoints;

public static class ExportEndpoints
{
    public static void MapExportApi(this WebApplication app)
    {
        // 整项目 Markdown（用于前端预览）
        app.MapGet("/api/projects/{id}/doc", (string id, bool? mask, string? environment, string[]? tags, ProjectRepository projects, EndpointRepository repo) =>
        {
            var p = projects.Get(id);
            if (p is null) return ApiResults.Error("项目不存在", 404);
            if (!p.TryResolveBaseUrl(environment, out var baseUrl)) return ApiResults.Error("项目环境不存在", 400);
            var md = MarkdownExporter.Project(p, repo.ListDetails(id, tags: tags), new MarkdownOptions { MaskSecrets = mask == true, BaseUrl = baseUrl });
            return Results.Text(md, "text/markdown; charset=utf-8");
        });

        // 文件下载：md / zip / jsonl
        app.MapGet("/api/projects/{id}/export", (string id, string? format, bool? mask, string? environment, string[]? tags, ProjectRepository projects, EndpointRepository repo) =>
        {
            var p = projects.Get(id);
            if (p is null) return ApiResults.Error("项目不存在", 404);
            var eps = repo.ListDetails(id, tags: tags);
            if (!p.TryResolveBaseUrl(environment, out var baseUrl)) return ApiResults.Error("项目环境不存在", 400);
            var opts = new MarkdownOptions { MaskSecrets = mask == true, BaseUrl = baseUrl };

            switch ((format ?? "md").Trim().ToLowerInvariant())
            {
                case "md":
                {
                    var bytes = Encoding.UTF8.GetBytes(MarkdownExporter.Project(p, eps, opts));
                    return Results.File(bytes, "text/markdown; charset=utf-8", $"{p.Key}-api.md");
                }
                case "jsonl":
                {
                    var sb = new StringBuilder();
                    foreach (var e in eps)
                        sb.Append(JsonDefaults.Serialize(new JsonlRecord { ProjectKey = p.Key, Endpoint = e })).Append('\n');
                    return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "application/x-ndjson; charset=utf-8", $"{p.Key}-endpoints.jsonl");
                }
                case "zip":
                    return Results.File(BuildZip(p, eps, opts), "application/zip", $"{p.Key}-docs.zip");
                default:
                    return ApiResults.Error("不支持的导出格式，可选 md / zip / jsonl", 400);
            }
        });

        // JSONL 导入：mode=merge（按 method+path 合并）或 mode=replace（清空项目下接口后导入）
        app.MapPost("/api/projects/{id}/import", async (string id, string? mode, HttpRequest req, ProjectRepository projects, EndpointRepository repo, AccessControl access) =>
        {
            if (projects.Get(id) is null) return ApiResults.Error("项目不存在", 404);

            using var reader = new StreamReader(req.Body, Encoding.UTF8);
            var text = await reader.ReadToEndAsync();
            if (text.Length > 10 * 1024 * 1024) return ApiResults.Error("导入内容过大（上限 10MB）", 413);

            var items = new List<EndpointDetail>();
            int lineNo = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                lineNo++;
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                try
                {
                    EndpointDetail? ep;
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object) return ApiResults.Error($"第 {lineNo} 行不是 JSON 对象", 400);
                    if (root.TryGetProperty("endpoint", out var epEl))
                        ep = epEl.Deserialize<EndpointDetail>(JsonDefaults.Options);
                    else
                        ep = JsonSerializer.Deserialize<EndpointDetail>(line, JsonDefaults.Options);
                    if (ep is null) return ApiResults.Error($"第 {lineNo} 行缺少接口内容", 400);
                    ep.Id = "";
                    ep.ProjectId = id;
                    ep.Version = 0;
                    if (EndpointRules.NormalizeAndValidate(ep) is { } err) return ApiResults.Error($"第 {lineNo} 行校验失败：{err}", 400);
                    items.Add(ep);
                }
                catch (JsonException ex)
                {
                    return ApiResults.Error($"第 {lineNo} 行 JSON 解析失败：{ex.Message}", 400);
                }
            }

            var replace = string.Equals(mode, "replace", StringComparison.OrdinalIgnoreCase);
            try { return Results.Ok(repo.Import(id, items, replace, access.Current?.Username)); }
            catch (AmbiguousEndpointException ex) { return ApiResults.Error(ex.Message, 409); }
        });
    }

    private static byte[] BuildZip(Project project, List<EndpointDetail> endpoints, MarkdownOptions opts)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var index = new StringBuilder();
            index.AppendLine($"# {project.Name} 接口文档");
            index.AppendLine();
            if (!string.IsNullOrWhiteSpace(project.Description)) { index.AppendLine(project.Description!.Trim()); index.AppendLine(); }
            index.AppendLine($"- 项目标识：`{project.Key}`");
            var baseUrl = opts.BaseUrl ?? project.BaseUrl;
            if (!string.IsNullOrWhiteSpace(baseUrl)) index.AppendLine($"- Base URL：`{baseUrl}`");
            index.AppendLine($"- 接口数量：{endpoints.Count}");
            index.AppendLine($"- 文档生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
            index.AppendLine();
            index.AppendLine("## 目录");
            index.AppendLine();

            var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ep in endpoints)
            {
                var tagDir = SanitizeFileName(string.IsNullOrWhiteSpace(ep.Tag) ? "默认分组" : ep.Tag!);
                var baseName = SanitizeFileName($"{ep.Method}-{ep.Name}");
                var filePath = $"{tagDir}/{baseName}.md";
                int n = 2;
                while (!usedPaths.Add(filePath)) filePath = $"{tagDir}/{baseName}-{n++}.md";

                var content = MarkdownExporter.Endpoint(project, ep, 1, opts);
                var entry = zip.CreateEntry(filePath, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false))) writer.Write(content);

                index.AppendLine($"- [{ep.Method} {ep.Name}]({EscapeLinkPath(filePath)}) — `{ep.Path}`");
            }
            index.AppendLine();
            index.AppendLine("---");
            index.AppendLine();
            index.AppendLine("每个接口一份独立的 Markdown 文件，按分组目录存放；完整汇总版可下载 `.md` 导出。");

            var readme = zip.CreateEntry("index.md", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(readme.Open(), new UTF8Encoding(false))) writer.Write(index.ToString());
        }
        return ms.ToArray();
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var sb = new StringBuilder();
        foreach (var ch in name.Trim())
            sb.Append(invalid.Contains(ch) || char.IsControl(ch) ? '_' : (char.IsWhiteSpace(ch) ? '-' : ch));
        var s = sb.ToString().Trim('.', ' ');
        if (s.Length == 0) s = "未命名";
        return s.Length > 80 ? s[..80] : s;
    }

    private static string EscapeLinkPath(string path) =>
        string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
}