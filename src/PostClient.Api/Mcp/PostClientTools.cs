using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using PostClient.Core;
using PostClient.Core.Curl;
using PostClient.Core.Markdown;
using PostClient.Core.Schema;
using PostClient.Data;
using PostClient.Api.Auth;

namespace PostClient.Api.Mcp;

public sealed class EndpointCreateInput : EndpointWriteInput
{
    // Omitted fields must not overwrite the defaults provided by a parsed cURL command.
    public EndpointCreateInput()
    {
        Method = null!;
        Path = null!;
        Status = null!;
        Request = null!;
    }
}

/// <summary>通过 MCP 暴露给外部 AI 客户端的接口管理工具，底层复用同一套仓储与文档生成逻辑。</summary>
[McpServerToolType]
public sealed partial class PostClientTools
{
    private readonly ProjectRepository _projects;
    private readonly EndpointRepository _endpoints;
    private readonly AccessControl _access;
    private readonly ProjectDocumentRepository _documents;

    public PostClientTools(ProjectRepository projects, EndpointRepository endpoints, ProjectDocumentRepository documents, AccessControl access)
    {
        _projects = projects;
        _endpoints = endpoints;
        _documents = documents;
        _access = access;
    }

    [McpServerTool(Name = "list_projects"), Description("列出 PostClient 中的所有项目（id、key 项目标识、名称、描述、默认 Base URL、可选环境、接口数量）。其他工具需要 projectKey 时先调用本工具。")]
    public string ListProjects()
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var list = _projects.List().Where(p => _access.CanAccess(p.Id)).Select(p => new
        {
            id = p.Id,
            key = p.Key,
            name = p.Name,
            description = p.Description,
            baseUrl = p.BaseUrl,
            environments = p.Environments,
            endpointCount = p.EndpointCount,
            updatedAt = p.UpdatedAt,
        });
        return JsonDefaults.Serialize(list);
    }

    [McpServerTool(Name = "list_endpoints"), Description("按项目列出接口摘要（id、请求方法、路径、名称、分组、标签、摘要、状态、version 版本号）。支持关键字、group 分组（旧 tag 为别名）、tags 标签、请求方法筛选和分页。修改接口前先调用本工具或 get_endpoint 拿到最新 version。")]
    public string ListEndpoints(
        [Description("项目标识（项目 key，可通过 list_projects 获取）")] string projectKey,
        [Description("可选：关键字，匹配名称/路径/摘要/描述/分组")] string? keyword = null,
        [Description("可选：分组名旧别名，有 group 时以 group 为准")] string? tag = null,
        [Description("可选：请求方法，如 GET、POST")] string? method = null,
        [Description("页码，从 1 开始")] int page = 1,
        [Description("每页条数，1-200")] int pageSize = 50,
        [Description("可选：标签数组，接口须包含全部指定标签")] string[]? tags = null,
        [Description("可选：按分组名筛选，空字符串表示未分组")] string? group = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var p = _projects.GetByKey(projectKey);
        if (p is null) return Error($"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目");
        if (!_access.CanAccess(p.Id)) return Error("无权访问此项目");

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var (items, total) = _endpoints.List(p.Id, keyword, group ?? tag, method?.ToUpperInvariant(), page, pageSize, tags);
        return JsonDefaults.Serialize(new
        {
            projectKey = p.Key,
            total,
            page,
            pageSize,
            items = items.Select(SummaryProjection),
        });
    }

    [McpServerTool(Name = "search_endpoints"), Description("按关键字、group 分组或 tags 标签跨项目搜索接口（关键字匹配名称、路径、摘要、描述、分组、标签），返回匹配接口摘要、所属项目标识及 version。")]
    public string SearchEndpoints(
        [Description("可选：搜索关键字；按分组或标签搜索时可省略")] string? keyword = null,
        [Description("可选：限定某个项目标识")] string? projectKey = null,
        [Description("最多返回条数，1-100")] int limit = 30,
        [Description("可选：标签数组，接口须包含全部指定标签")] string[]? tags = null,
        [Description("可选：按分组名筛选，空字符串表示未分组")] string? group = null,
        [Description("可选：分组名旧别名，有 group 时以 group 为准")] string? tag = null)
    {
        var user = _access.Current;
        if (user is null) return Error("登录已失效，请重新登录");
        var selectedGroup = group ?? tag;
        if (string.IsNullOrWhiteSpace(keyword) && selectedGroup is null && EndpointRules.NormalizeTags(tags).Count == 0)
            return Error("请提供关键字、分组或标签");
        string? projectId = null;
        if (!string.IsNullOrWhiteSpace(projectKey))
        {
            var p = _projects.GetByKey(projectKey);
            if (p is null) return Error($"项目不存在：{projectKey}");
            if (!_access.CanAccess(p.Id)) return Error("无权访问此项目");
            projectId = p.Id;
        }
        var hits = _endpoints.Search(keyword?.Trim() ?? "", projectId, Math.Clamp(limit, 1, 100), user.Role == "admin" ? null : user.Id, tags, selectedGroup);
        return JsonDefaults.Serialize(new
        {
            total = hits.Count,
            items = hits.Select(h => new
            {
                id = h.Id,
                projectKey = h.ProjectKey,
                projectName = h.ProjectName,
                method = h.Method,
                path = h.Path,
                name = h.Name,
                group = h.Tag,
                tag = h.Tag,
                tags = h.Tags,
                summary = h.Summary,
                version = h.Version,
            }),
        });
    }

    [McpServerTool(Name = "get_endpoint"), Description("获取单个接口的完整定义（请求头、Path/Query 参数、请求体 Schema 与示例、响应定义、version）。通过 id 定位，或通过 projectKey + method + path 定位。路径匹配多条时返回候选接口，请改用 id。成功返回 { endpoint: 完整定义, projectKey, projectName, baseUrl }，可用 maskSecrets 脱敏。")]
    public string GetEndpoint(
        [Description("接口 id（与 projectKey+method+path 二选一）")] string? id = null,
        [Description("项目标识（按路径定位时必填）")] string? projectKey = null,
        [Description("请求方法（按路径定位时必填），如 POST")] string? method = null,
        [Description("接口路径（按路径定位时必填），如 /api/v1/users/{id}")] string? path = null,
        [Description("对鉴权令牌、密码及敏感请求和响应头示例脱敏，默认 false")] bool maskSecrets = false)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        EndpointDetail? ep = null;
        if (!string.IsNullOrWhiteSpace(id))
        {
            ep = _endpoints.Get(id);
        }
        else if (!string.IsNullOrWhiteSpace(projectKey) && !string.IsNullOrWhiteSpace(method) && !string.IsNullOrWhiteSpace(path))
        {
            var p = _projects.GetByKey(projectKey);
            if (p is null) return Error($"项目不存在：{projectKey}");
            if (!_access.CanAccess(p.Id)) return Error("无权访问此接口所属项目");
            var normalizedMethod = method.Trim().ToUpperInvariant();
            var normalizedPath = EndpointRules.NormalizePath(path);
            try { ep = _endpoints.GetByPath(p.Id, normalizedMethod, normalizedPath); }
            catch (AmbiguousEndpointException ex)
            {
                return JsonDefaults.Serialize(new { error = ex.Message, matches = _endpoints.ListMatches(p.Id, normalizedMethod, normalizedPath) });
            }
        }
        if (ep is null) return Error("接口不存在：请检查 id 或 projectKey + method + path");
        if (!_access.CanAccess(ep.ProjectId)) return Error("无权访问此接口所属项目");

        return EndpointResult(ep, _projects.Get(ep.ProjectId), maskSecrets);
    }

    [McpServerTool(Name = "get_project_doc"), Description("获取 Markdown 风格的接口文档。传 projectKey 返回整项目文档（含目录）；传 endpointId 返回单个接口文档；项目文档可按 group（分组，旧 tag 为别名）与 tags（标签）筛选；environment 选择 Base URL；可传 maskSecrets=true 对 Authorization/Cookie 等敏感请求头脱敏。")]
    public string GetProjectDoc(
        [Description("项目标识（传 endpointId 时可省略）")] string? projectKey = null,
        [Description("可选：只导出指定接口 id")] string? endpointId = null,
        [Description("可选：分组名旧别名，有 group 时以 group 为准")] string? tag = null,
        [Description("是否对敏感请求头脱敏，默认 false")] bool maskSecrets = false,
        [Description("可选：项目文档的标签数组，接口须包含全部指定标签")] string[]? tags = null,
        [Description("可选：只导出指定分组，空字符串表示未分组")] string? group = null,
        [Description("可选：环境名称，由 list_projects 返回；省略时使用默认 Base URL")] string? environment = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        if (!string.IsNullOrWhiteSpace(endpointId))
        {
            var ep = _endpoints.Get(endpointId);
            if (ep is null) return $"接口不存在：{endpointId}";
            if (!_access.CanAccess(ep.ProjectId)) return Error("无权访问此接口所属项目");
            var parent = _projects.Get(ep.ProjectId);
            if (parent is null) return Error("项目不存在");
            if (!parent.TryResolveBaseUrl(environment, out var endpointBaseUrl)) return Error("项目环境不存在");
            return MarkdownExporter.Endpoint(parent, ep, 1, new MarkdownOptions { MaskSecrets = maskSecrets, BaseUrl = endpointBaseUrl });
        }
        if (string.IsNullOrWhiteSpace(projectKey)) return "请提供 projectKey 或 endpointId";
        var project = _projects.GetByKey(projectKey);
        if (project is null) return $"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目";
        if (!_access.CanAccess(project.Id)) return Error("无权访问此项目");

        var eps = _endpoints.ListDetails(project.Id, group ?? tag, tags);
        if (!project.TryResolveBaseUrl(environment, out var baseUrl)) return Error("项目环境不存在");
        return MarkdownExporter.Project(project, eps, new MarkdownOptions { MaskSecrets = maskSecrets, BaseUrl = baseUrl });
    }

    [McpServerTool(Name = "parse_curl"), Description("把 cURL 命令解析为接口草稿（请求方法、路径、请求头、参数、请求体 Schema 与示例），只解析不保存。可再用 create_endpoint 保存。")]
    public string ParseCurl([Description("完整的 curl 命令文本，如 curl -X POST 'https://example.com/api' -H 'Content-Type: application/json' -d '{\"a\":1}'")] string curl)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        return JsonDefaults.Serialize(CurlParser.Parse(curl));
    }

    [McpServerTool(Name = "create_endpoint"), Description("在指定项目下新建接口。可以直接传 curl（自动解析），也可以传结构化 endpoint（与 get_endpoint 返回的 endpoint 同结构）；两者同时传入时，endpoint 中的非空字段覆盖 curl 解析结果。name、group（旧 tag 为别名）、tags 可覆盖名称、分组、标签。changeNote 随版本保存。成功返回 { endpoint: 完整定义（含 id、version=1）, projectKey, projectName, baseUrl }。")]
    public string CreateEndpoint(
        [Description("项目标识（项目 key，可通过 list_projects 获取）")] string projectKey,
        [Description("可选：curl 命令，传入后自动解析为接口定义")] string? curl = null,
        [Description("可选：结构化接口定义 JSON（name、method、path、group、tags、summary、description、request、responses 等字段）")] EndpointCreateInput? endpoint = null,
        [Description("可选：接口名称，覆盖解析结果")] string? name = null,
        [Description("可选：分组名旧别名，有 group 时以 group 为准")] string? tag = null,
        [Description("可选：接口标签数组，空数组清除标签")] string[]? tags = null,
        [Description("可选：分组名，优先于旧 tag，空字符串清除分组")] string? group = null,
        [Description("可选：随版本保存的变更备注，最多 1000 字符")] string? changeNote = null,
        [Description("对返回定义的令牌、密码和敏感头示例脱敏，默认 false")] bool maskSecrets = false)
    {
        var user = _access.Current;
        if (user is null) return Error("登录已失效，请重新登录");
        var p = _projects.GetByKey(projectKey);
        if (p is null) return Error($"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目");
        if (_access.GetEndpointEditDenial(p.Id) is { } denial) return Error(denial);

        EndpointDetail target;
        if (!string.IsNullOrWhiteSpace(curl))
        {
            var parsed = CurlParser.Parse(curl);
            if (!parsed.Ok) return Error(parsed.Error ?? "cURL 解析失败");
            target = new EndpointDetail
            {
                Method = parsed.Method,
                Path = parsed.Path,
                Request = parsed.Request,
                Responses = parsed.Responses,
            };
            if (endpoint is not null) Overlay(target, endpoint);
        }
        else if (endpoint is not null)
        {
            target = endpoint;
            target.Method ??= "GET";
            target.Path ??= "/";
        }
        else return Error("请提供 curl 或 endpoint 其中之一");

        if (!string.IsNullOrWhiteSpace(name)) target.Name = name;
        ApplyClassification(target, endpoint?.Group, group, string.IsNullOrWhiteSpace(tag) ? null : tag, tags);
        changeNote ??= endpoint?.ChangeNote;
        if (EndpointWriteInput.ValidateNote(changeNote) is { } noteError) return Error(noteError);
        if (string.IsNullOrWhiteSpace(target.Name)) target.Name = $"{target.Method} {target.Path}".Trim();

        if (EndpointRules.NormalizeAndValidate(target) is { } err) return Error(err);

        try
        {
            var created = _endpoints.Create(p.Id, target, changeNote, user.Username);
            return EndpointResult(created, p, maskSecrets);
        }
        catch (DuplicateEndpointException ex)
        {
            return Error($"接口已存在：{ex.Method} {ex.Path}。如需修改请先 get_endpoint 获取定义，再使用 update_endpoint");
        }
    }

    [McpServerTool(Name = "update_endpoint"), Description("更新接口。必须提供接口 id 和当前 version（乐观锁）。默认提交完整 endpoint；也可在 endpoint.patch 中只提交需要修改的字段，未出现的字段保持原值，responses 按 status 合并；仅修改名称、分组、标签、状态或排序等元数据时保留当前版本，不新增历史快照。version 过期时返回结构化冲突信息和 currentEndpoint。group 表示分组（旧 tag 为别名），tags 表示标签数组。changeNote 随版本保存。成功返回 { endpoint: 完整定义, projectKey, projectName, baseUrl }。")]
    public string UpdateEndpoint(
        [Description("完整接口定义，必须包含 id 和 version；可选 patch 进行局部更新。tags 省略时保留，空数组清除标签")]
        EndpointWriteInput endpoint,
        [Description("可选：分组名，优先于旧 tag，空字符串清除分组")] string? group = null,
        [Description("可选：分组名旧别名，有 group 时以 group 为准")] string? tag = null,
        [Description("可选：接口标签数组，空数组清除标签")] string[]? tags = null,
        [Description("可选：随版本保存的变更备注，最多 1000 字符")] string? changeNote = null,
        [Description("对返回定义的令牌、密码和敏感头示例脱敏，默认 false")] bool maskSecrets = false)
    {
        var user = _access.Current;
        if (user is null) return Error("登录已失效，请重新登录");
        if (string.IsNullOrWhiteSpace(endpoint.Id)) return Error("缺少 id");
        var existing = _endpoints.Get(endpoint.Id);
        if (existing is null) return Error("接口不存在");
        if (_access.GetEndpointEditDenial(existing.ProjectId) is { } denial) return Error(denial);
        if (endpoint.Version <= 0) return Error("缺少 version：请先调用 get_endpoint 获取最新版本号");

        if (endpoint.Patch is not null)
        {
            if (!TryApplyPatch(existing, endpoint, out var patched, out var patchError)) return Error(patchError!);
            endpoint = patched!;
        }

        ApplyClassification(endpoint, endpoint.Group, group, tag, tags);
        changeNote ??= endpoint.ChangeNote;
        if (EndpointWriteInput.ValidateNote(changeNote) is { } noteError) return Error(noteError);
        if (EndpointRules.NormalizeAndValidate(endpoint) is { } err) return Error(err);

        var r = _endpoints.Update(endpoint.Id, endpoint, changeNote, user.Username);
        return r.Status switch
        {
            UpdateStatus.NotFound => Error($"接口不存在：{endpoint.Id}"),
            UpdateStatus.Conflict => JsonDefaults.Serialize(new
            {
                code = "VERSION_CONFLICT",
                message = "接口版本已变化，请重新读取后更新",
                error = $"版本冲突：提交的 version={endpoint.Version} 已过期，当前最新 version={r.Current?.Version}。请基于 currentEndpoint 合并修改后重试",
                currentVersion = r.Current?.Version,
                submittedVersion = endpoint.Version,
                currentEndpoint = r.Current is { } currentEndpoint ? EndpointProjection(currentEndpoint, maskSecrets) : null,
                current = r.Current is { } current ? EndpointProjection(current, maskSecrets) : null,
                changedFields = r.Current is { } latest ? ChangedFieldsForConflict(latest, endpoint) : Array.Empty<string>(),
            }),
            UpdateStatus.Duplicate => Error("同一项目下已存在相同请求方法和路径的接口"),
            _ => EndpointResult(r.Endpoint!, _projects.Get(existing.ProjectId), maskSecrets),
        };
    }

    [McpServerTool(Name = "delete_endpoint"), Description("删除接口（不可恢复，历史版本一并删除）。为防止误删，必须显式传 confirm=true 才会真正执行；未传时只返回提示。")]
    public string DeleteEndpoint(
        [Description("接口 id")] string id,
        [Description("确认删除，必须为 true")] bool confirm = false)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var ep = _endpoints.Get(id);
        if (ep is null) return Error($"接口不存在：{id}");
        if (_access.GetEndpointEditDenial(ep.ProjectId) is { } denial) return Error(denial);
        if (!confirm)
            return Error($"未执行删除：目标为 {ep.Method} {ep.Path}（{ep.Name}）。确认删除请传入 confirm=true 再次调用");

        return _endpoints.Delete(id)
            ? JsonDefaults.Serialize(new { deleted = true, id })
            : Error($"接口不存在：{id}");
    }

    private static bool TryApplyPatch(EndpointDetail existing, EndpointWriteInput submitted, out EndpointWriteInput? result, out string? error)
    {
        result = null; error = null;
        var node = JsonSerializer.SerializeToNode(existing, JsonDefaults.Options)?.AsObject();
        if (node is null) { error = "无法读取当前接口定义"; return false; }
        var patch = submitted.Patch!;
        foreach (var item in patch)
        {
            var name = item.Key.ToLowerInvariant();
            switch (name)
            {
                case "group":
                    node["tag"] = item.Value?.DeepClone();
                    break;
                case "tag":
                    node["tag"] = item.Value?.DeepClone();
                    break;
                case "request":
                    if (item.Value is not JsonObject requestPatch) { error = "patch.request 必须是对象"; return false; }
                    MergeObject(node["request"] as JsonObject ?? new JsonObject(), requestPatch, out var mergedRequest);
                    node["request"] = mergedRequest;
                    break;
                case "responses":
                    if (item.Value is not JsonArray responsePatch) { error = "patch.responses 必须是数组"; return false; }
                    if (!MergeResponses(node["responses"] as JsonArray ?? new JsonArray(), responsePatch, out var mergedResponses, out error)) return false;
                    node["responses"] = mergedResponses;
                    break;
                case "name": case "method": case "path": case "summary": case "description": case "status": case "sortorder": case "tags":
                    node[CanonicalProperty(name)] = item.Value?.DeepClone();
                    break;
                case "changenote":
                    if (item.Value is null) submitted.ChangeNote = null;
                    else if (item.Value is JsonValue changeNoteValue && changeNoteValue.TryGetValue<string>(out var note)) submitted.ChangeNote = note;
                    else { error = "patch.changeNote 必须是字符串"; return false; }
                    break;
                default:
                    error = $"patch 不支持字段：{item.Key}";
                    return false;
            }
        }
        try
        {
            result = JsonSerializer.Deserialize<EndpointWriteInput>(node.ToJsonString(), JsonDefaults.Options);
            if (result is null) { error = "patch 合并后无法读取接口定义"; return false; }
            result.Id = submitted.Id; result.Version = submitted.Version; result.ChangeNote = submitted.ChangeNote;
            result.Group = node["tag"]?.GetValue<string>(); result.Patch = null;
            return true;
        }
        catch (Exception ex) { error = $"patch 合并失败：{ex.Message}"; return false; }
    }

    private static string CanonicalProperty(string name) => name switch
    {
        "sortorder" => "sortOrder",
        _ => name,
    };

    private static void MergeObject(JsonObject current, JsonObject patch, out JsonObject merged)
    {
        merged = current;
        foreach (var item in patch)
        {
            if (item.Value is JsonObject patchObject && merged[item.Key] is JsonObject currentObject)
                MergeObject(currentObject, patchObject, out var child);
            else
                merged[item.Key] = item.Value?.DeepClone();
        }
    }

    private static bool MergeResponses(JsonArray current, JsonArray patch, out JsonArray merged, out string? error)
    {
        merged = patch.Count == 0 ? new JsonArray() : current; error = null;
        if (patch.Count == 0) return true;
        foreach (var item in patch)
        {
            if (item is not JsonObject responsePatch || responsePatch["status"] is null) { error = "patch.responses 每项必须包含 status"; return false; }
            int status;
            try { status = responsePatch["status"]!.GetValue<int>(); }
            catch { error = "patch.responses.status 必须是整数"; return false; }
            var existing = current.OfType<JsonObject>().FirstOrDefault(x => x["status"]?.GetValue<int>() == status);
            if (existing is null) merged.Add(responsePatch.DeepClone());
            else MergeObject(existing, responsePatch, out _);
        }
        return true;
    }

    private static string[] ChangedFieldsForConflict(EndpointDetail current, EndpointDetail submitted)
    {
        var a = JsonSerializer.SerializeToNode(current, JsonDefaults.Options)?.AsObject();
        var b = JsonSerializer.SerializeToNode(submitted, JsonDefaults.Options)?.AsObject();
        if (a is null || b is null) return Array.Empty<string>();
        var fields = new[] { "name", "method", "path", "tag", "tags", "summary", "description", "status", "sortOrder", "request", "responses" };
        return fields.Where(field => !JsonNode.DeepEquals(a[field], b[field])).ToArray();
    }

    private static object SummaryProjection(EndpointSummary s) => new
    {
        id = s.Id,
        method = s.Method,
        path = s.Path,
        name = s.Name,
        group = s.Tag,
        tag = s.Tag,
        tags = s.Tags,
        summary = s.Summary,
        status = s.Status,
        version = s.Version,
        updatedAt = s.UpdatedAt,
    };

    /// <summary>用结构化定义中的非空字段覆盖 curl 解析结果。</summary>
    private static void Overlay(EndpointDetail target, EndpointDetail src)
    {
        if (!string.IsNullOrWhiteSpace(src.Name)) target.Name = src.Name;
        if (!string.IsNullOrWhiteSpace(src.Method)) target.Method = src.Method;
        if (!string.IsNullOrWhiteSpace(src.Path)) target.Path = src.Path;
        if (!string.IsNullOrWhiteSpace(src.Tag)) target.Tag = src.Tag;
        if (src.Tags is not null) target.Tags = src.Tags;
        if (!string.IsNullOrWhiteSpace(src.Summary)) target.Summary = src.Summary;
        if (!string.IsNullOrWhiteSpace(src.Description)) target.Description = src.Description;
        if (!string.IsNullOrWhiteSpace(src.Status)) target.Status = src.Status;
        if (src.SortOrder != 0) target.SortOrder = src.SortOrder;
        if (src.Request is not null) target.Request = src.Request;
        if (src.Responses is { Count: > 0 }) target.Responses = src.Responses;
    }

    [McpServerTool(Name = "list_endpoint_revisions"), Description("列出接口历史（版本号、保存时间、操作人 changedBy 和备注 changeNote）。按版本从新到旧返回，旧版本可能缺少操作人或备注。")]
    public string ListEndpointRevisions([Description("接口 id")] string id)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var endpoint = _endpoints.Get(id);
        if (endpoint is null) return Error("接口不存在");
        if (!_access.CanAccess(endpoint.ProjectId)) return Error("无权访问此接口所属项目");
        return JsonDefaults.Serialize(new { endpointId = id, revisions = _endpoints.ListRevisions(id) });
    }

    private static void ApplyClassification(EndpointDetail endpoint, string? nestedGroup,
        string? group, string? tag, string[]? tags)
    {
        endpoint.Tag = group ?? nestedGroup ?? tag ?? endpoint.Tag;
        if (tags is not null) endpoint.Tags = tags.ToList();
    }

    private static string EndpointResult(EndpointDetail endpoint, Project? project, bool maskSecrets) =>
        JsonDefaults.Serialize(new
        {
            projectKey = project?.Key,
            projectName = project?.Name,
            baseUrl = project?.BaseUrl,
            endpoint = EndpointProjection(endpoint, maskSecrets),
        });

    private static JsonObject EndpointProjection(EndpointDetail endpoint, bool maskSecrets)
    {
        var json = JsonSerializer.SerializeToNode(endpoint, JsonDefaults.Options)!.AsObject();
        if (endpoint.Tag is not null) json["group"] = endpoint.Tag;
        NormalizeProjectedJson(json);
        if (!maskSecrets) return json;

        if (json["request"] is JsonObject request)
        {
            MaskHeaders(request["headers"]);
            if (request["auth"] is JsonObject auth)
            {
                if (auth["token"] is not null) auth["token"] = VariableReference.MaskValue(auth["token"]!.GetValue<string>());
                if (auth["password"] is not null) auth["password"] = VariableReference.MaskValue(auth["password"]!.GetValue<string>());
            }
        }
        if (json["responses"] is JsonArray responses)
            foreach (var response in responses) MaskHeaders(response?["headers"]);
        return json;
    }

    private static void NormalizeProjectedJson(JsonObject json)
    {
        if (json["request"] is JsonObject request && request["body"] is JsonObject body)
        {
            body["schema"] = SchemaJson.NormalizeForRead(body["schema"]);
            body["example"] = SchemaJson.NormalizeExample(body["example"]);
        }
        if (json["responses"] is JsonArray responses)
            foreach (var response in responses.OfType<JsonObject>())
            {
                response["schema"] = SchemaJson.NormalizeForRead(response["schema"]);
                response["example"] = SchemaJson.NormalizeExample(response["example"]);
            }
    }

    private static void MaskHeaders(JsonNode? headers)
    {
        if (headers is not JsonArray array) return;
        foreach (var header in array.OfType<JsonObject>())
            if (header["name"]?.GetValue<string>() is { } name && CurlGenerator.IsSecretHeader(name) && header["example"] is not null)
                header["example"] = VariableReference.MaskHeader(header["example"]!.GetValue<string>());
    }

    private static string Error(string message) => JsonDefaults.Serialize(new { error = message });
}
