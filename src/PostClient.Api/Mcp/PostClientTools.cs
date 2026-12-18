using System.ComponentModel;
using ModelContextProtocol.Server;
using PostClient.Core;
using PostClient.Core.Curl;
using PostClient.Core.Markdown;
using PostClient.Data;
using PostClient.Api.Auth;

namespace PostClient.Api.Mcp;

/// <summary>通过 MCP 暴露给外部 AI 客户端的接口管理工具，底层复用同一套仓储与文档生成逻辑。</summary>
[McpServerToolType]
public sealed class PostClientTools
{
    private readonly ProjectRepository _projects;
    private readonly EndpointRepository _endpoints;
    private readonly AccessControl _access;

    public PostClientTools(ProjectRepository projects, EndpointRepository endpoints, AccessControl access)
    {
        _projects = projects;
        _endpoints = endpoints;
        _access = access;
    }

    [McpServerTool(Name = "list_projects"), Description("列出 PostClient 中的所有项目（id、key 项目标识、名称、描述、BaseUrl、接口数量）。其他工具需要 projectKey 时先调用本工具。")]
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
            endpointCount = p.EndpointCount,
            updatedAt = p.UpdatedAt,
        });
        return JsonDefaults.Serialize(list);
    }

    [McpServerTool(Name = "list_endpoints"), Description("按项目列出接口摘要（id、请求方法、路径、名称、分组、标签、摘要、状态、version 版本号）。支持关键字、分组、标签、请求方法筛选和分页。修改接口前先调用本工具或 get_endpoint 拿到最新 version。")]
    public string ListEndpoints(
        [Description("项目标识（项目 key，可通过 list_projects 获取）")] string projectKey,
        [Description("可选：关键字，匹配名称/路径/摘要/描述/分组")] string? keyword = null,
        [Description("可选：分组名（沿用 tag 字段）")] string? tag = null,
        [Description("可选：请求方法，如 GET、POST")] string? method = null,
        [Description("页码，从 1 开始")] int page = 1,
        [Description("每页条数，1-200")] int pageSize = 50,
        [Description("可选：标签数组，接口须包含全部指定标签")] string[]? tags = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var p = _projects.GetByKey(projectKey);
        if (p is null) return Error($"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目");
        if (!_access.CanAccess(p.Id)) return Error("无权访问此项目");

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var (items, total) = _endpoints.List(p.Id, keyword, tag, method?.ToUpperInvariant(), page, pageSize, tags);
        return JsonDefaults.Serialize(new
        {
            projectKey = p.Key,
            total,
            page,
            pageSize,
            items = items.Select(SummaryProjection),
        });
    }

    [McpServerTool(Name = "search_endpoints"), Description("按关键字或标签跨项目搜索接口（关键字匹配名称、路径、摘要、描述、分组、标签），返回匹配接口摘要、所属项目标识及 version。")]
    public string SearchEndpoints(
        [Description("可选：搜索关键字；只按标签搜索时可省略")] string? keyword = null,
        [Description("可选：限定某个项目标识")] string? projectKey = null,
        [Description("最多返回条数，1-100")] int limit = 30,
        [Description("可选：标签数组，接口须包含全部指定标签")] string[]? tags = null)
    {
        var user = _access.Current;
        if (user is null) return Error("登录已失效，请重新登录");
        if (string.IsNullOrWhiteSpace(keyword) && EndpointRules.NormalizeTags(tags).Count == 0) return Error("请提供关键字或标签");
        string? projectId = null;
        if (!string.IsNullOrWhiteSpace(projectKey))
        {
            var p = _projects.GetByKey(projectKey);
            if (p is null) return Error($"项目不存在：{projectKey}");
            if (!_access.CanAccess(p.Id)) return Error("无权访问此项目");
            projectId = p.Id;
        }
        var hits = _endpoints.Search(keyword?.Trim() ?? "", projectId, Math.Clamp(limit, 1, 100), user.Role == "admin" ? null : user.Id, tags);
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
                tag = h.Tag,
                tags = h.Tags,
                summary = h.Summary,
                version = h.Version,
            }),
        });
    }

    [McpServerTool(Name = "get_endpoint"), Description("获取单个接口的完整定义（请求头、Path/Query 参数、请求体 Schema 与示例、响应定义、version）。通过 id 定位，或通过 projectKey + method + path 定位。")]
    public string GetEndpoint(
        [Description("接口 id（与 projectKey+method+path 二选一）")] string? id = null,
        [Description("项目标识（按路径定位时必填）")] string? projectKey = null,
        [Description("请求方法（按路径定位时必填），如 POST")] string? method = null,
        [Description("接口路径（按路径定位时必填），如 /api/v1/users/{id}")] string? path = null)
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
            ep = _endpoints.GetByPath(p.Id, method.Trim().ToUpperInvariant(), EndpointRules.NormalizePath(path));
        }
        if (ep is null) return Error("接口不存在：请检查 id 或 projectKey + method + path");
        if (!_access.CanAccess(ep.ProjectId)) return Error("无权访问此接口所属项目");

        var project = _projects.Get(ep.ProjectId);
        return JsonDefaults.Serialize(new
        {
            projectKey = project?.Key,
            projectName = project?.Name,
            baseUrl = project?.BaseUrl,
            endpoint = ep,
        });
    }

    [McpServerTool(Name = "get_project_doc"), Description("获取 Markdown 风格的接口文档。传 projectKey 返回整项目文档（含目录）；传 endpointId 返回单个接口文档；项目文档可按 tag（分组）与 tags（标签）筛选；可传 maskSecrets=true 对 Authorization/Cookie 等敏感请求头脱敏。")]
    public string GetProjectDoc(
        [Description("项目标识（传 endpointId 时可省略）")] string? projectKey = null,
        [Description("可选：只导出指定接口 id")] string? endpointId = null,
        [Description("可选：只导出指定分组")] string? tag = null,
        [Description("是否对敏感请求头脱敏，默认 false")] bool maskSecrets = false,
        [Description("可选：项目文档的标签数组，接口须包含全部指定标签")] string[]? tags = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var opts = new MarkdownOptions { MaskSecrets = maskSecrets };

        if (!string.IsNullOrWhiteSpace(endpointId))
        {
            var ep = _endpoints.Get(endpointId);
            if (ep is null) return $"接口不存在：{endpointId}";
            if (!_access.CanAccess(ep.ProjectId)) return Error("无权访问此接口所属项目");
            return MarkdownExporter.Endpoint(_projects.Get(ep.ProjectId), ep, 1, opts);
        }
        if (string.IsNullOrWhiteSpace(projectKey)) return "请提供 projectKey 或 endpointId";
        var project = _projects.GetByKey(projectKey);
        if (project is null) return $"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目";
        if (!_access.CanAccess(project.Id)) return Error("无权访问此项目");

        var eps = _endpoints.ListDetails(project.Id, tag, tags);
        return MarkdownExporter.Project(project, eps, opts);
    }

    [McpServerTool(Name = "parse_curl"), Description("把 cURL 命令解析为接口草稿（请求方法、路径、请求头、参数、请求体 Schema 与示例），只解析不保存。可再用 create_endpoint 保存。")]
    public string ParseCurl([Description("完整的 curl 命令文本，如 curl -X POST 'https://example.com/api' -H 'Content-Type: application/json' -d '{\"a\":1}'")] string curl)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        return JsonDefaults.Serialize(CurlParser.Parse(curl));
    }

    [McpServerTool(Name = "create_endpoint"), Description("在指定项目下新建接口。可以直接传 curl（自动解析），也可以传结构化 endpoint（与 get_endpoint 返回的 endpoint 同结构）；两者同时传入时，endpoint 中的非空字段覆盖 curl 解析结果。name / tag / tags 可指定接口名称、分组和标签。返回创建后的完整接口（含 id 与 version=1）。")]
    public string CreateEndpoint(
        [Description("项目标识（项目 key，可通过 list_projects 获取）")] string projectKey,
        [Description("可选：curl 命令，传入后自动解析为接口定义")] string? curl = null,
        [Description("可选：结构化接口定义 JSON（name、method、path、tag（分组）、tags（标签数组，空数组清除标签）、summary、description、request、responses 等字段）")] EndpointDetail? endpoint = null,
        [Description("可选：接口名称，覆盖解析结果")] string? name = null,
        [Description("可选：分组名，覆盖解析结果")] string? tag = null,
        [Description("可选：接口标签数组")] string[]? tags = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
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
        }
        else return Error("请提供 curl 或 endpoint 其中之一");

        if (!string.IsNullOrWhiteSpace(name)) target.Name = name;
        if (!string.IsNullOrWhiteSpace(tag)) target.Tag = tag;
        if (tags is not null) target.Tags = tags.ToList();
        if (string.IsNullOrWhiteSpace(target.Name)) target.Name = $"{target.Method} {target.Path}".Trim();

        if (EndpointRules.NormalizeAndValidate(target) is { } err) return Error(err);

        try
        {
            var created = _endpoints.Create(p.Id, target);
            return JsonDefaults.Serialize(new { endpoint = created });
        }
        catch (DuplicateEndpointException ex)
        {
            return Error($"接口已存在：{ex.Method} {ex.Path}。如需修改请先 get_endpoint 获取定义，再使用 update_endpoint");
        }
    }

    [McpServerTool(Name = "update_endpoint"), Description("更新接口。必须提供接口 id 和当前 version（乐观锁）；建议先 get_endpoint 获取最新定义，修改后整体提交。version 过期会返回冲突及当前最新定义，需要合并后重试。")]
    public string UpdateEndpoint(
        [Description("完整的接口定义 JSON，必须包含 id 和 version（其余字段：name、method、path、tag（分组）、tags（标签数组，空数组清除标签）、summary、description、status、sortOrder、request、responses）")] EndpointDetail endpoint)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        if (string.IsNullOrWhiteSpace(endpoint.Id)) return Error("缺少 id");
        var existing = _endpoints.Get(endpoint.Id);
        if (existing is null) return Error("接口不存在");
        if (_access.GetEndpointEditDenial(existing.ProjectId) is { } denial) return Error(denial);
        if (endpoint.Version <= 0) return Error("缺少 version：请先调用 get_endpoint 获取最新版本号");

        if (EndpointRules.NormalizeAndValidate(endpoint) is { } err) return Error(err);

        var r = _endpoints.Update(endpoint.Id, endpoint);
        return r.Status switch
        {
            UpdateStatus.NotFound => Error($"接口不存在：{endpoint.Id}"),
            UpdateStatus.Conflict => JsonDefaults.Serialize(new
            {
                error = $"版本冲突：提交的 version={endpoint.Version} 已过期，当前最新 version={r.Current?.Version}。请基于 current 合并修改后重试",
                current = r.Current,
            }),
            UpdateStatus.Duplicate => Error("同一项目下已存在相同请求方法和路径的接口"),
            _ => JsonDefaults.Serialize(new { endpoint = r.Endpoint }),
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

    private static object SummaryProjection(EndpointSummary s) => new
    {
        id = s.Id,
        method = s.Method,
        path = s.Path,
        name = s.Name,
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

    private static string Error(string message) => JsonDefaults.Serialize(new { error = message });
}
