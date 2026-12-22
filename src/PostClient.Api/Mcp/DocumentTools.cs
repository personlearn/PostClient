using System.ComponentModel;
using ModelContextProtocol.Server;
using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Mcp;

public sealed partial class PostClientTools
{
    [McpServerTool(Name = "list_project_documents"), Description("列出项目 Markdown 文档。需要项目的文档查看权限。默认按置顶优先、更新时间倒序返回，列表不返回正文内容。")]
    public string ListProjectDocuments(
        [Description("项目标识（项目 key）")] string projectKey,
        [Description("可选关键字，匹配标题、类型、正文和标签")] string? keyword = null,
        [Description("可选文档类型，可用 requirement、operations、reference、other")] string? documentType = null,
        [Description("可选标签数组，文档须包含全部标签")] string[]? tags = null,
        [Description("可选，true 只看置顶，false 只看未置顶")] bool? pinned = null,
        [Description("页码，从 1 开始")] int page = 1,
        [Description("每页条数，1-200")] int pageSize = 50)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var project = _projects.GetByKey(projectKey);
        if (project is null) return Error($"项目不存在：{projectKey}");
        if (!_access.CanAccessDocuments(project.Id)) return Error("没有此项目的文档查看权限");
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var result = _documents.List(project.Id, keyword, documentType, tags, pinned, page, pageSize);
        return JsonDefaults.Serialize(new { projectKey, total = result.Total, page, pageSize, items = result.Items });
    }

    [McpServerTool(Name = "get_project_document"), Description("读取项目 Markdown 文档的完整内容和元数据。需要文档查看权限。")]
    public string GetProjectDocument([Description("文档 id")] string id)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var document = _documents.Get(id);
        if (document is null) return Error("文档不存在");
        if (!_access.CanAccessDocuments(document.ProjectId)) return Error("没有此文档的查看权限");
        return JsonDefaults.Serialize(new { document });
    }

    [McpServerTool(Name = "create_project_document"), Description("创建项目 Markdown 文档。需要文档编辑权限。documentType 可用 requirement、operations、reference、other。tags 可传多个项目共用标签。changeNote 用一两句话说明新增内容。")]
    public string CreateProjectDocument(
        [Description("项目标识（项目 key）")] string projectKey,
        [Description("文档标题")] string title,
        [Description("文档类型：requirement、operations、reference 或 other")] string documentType,
        [Description("Markdown 正文")] string content,
        [Description("标签数组")] string[]? tags = null,
        [Description("是否置顶")] bool isPinned = false,
        [Description("本次版本变更备注")] string? changeNote = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var project = _projects.GetByKey(projectKey);
        if (project is null) return Error($"项目不存在：{projectKey}");
        if (_access.GetDocumentDenial(project.Id, mutation: true) is { } denial) return Error(denial);
        if (ValidateDocument(title, documentType, content, tags, changeNote) is { } validation) return Error(validation);
        var document = _documents.Create(project.Id, new ProjectDocument
        {
            Title = title, DocumentType = documentType, Content = content, Tags = tags?.ToList() ?? [], IsPinned = isPinned, ChangeNote = changeNote,
        }, _access.Current.Username);
        return JsonDefaults.Serialize(new { projectKey, document });
    }

    [McpServerTool(Name = "update_project_document"), Description("更新项目 Markdown 文档。需要文档编辑权限，必须传入读取时的 version。版本冲突会返回当前文档和当前版本，读取最新版本后只重试冲突项。")]
    public string UpdateProjectDocument(
        [Description("文档 id")] string id,
        [Description("当前 version")] int version,
        [Description("文档标题")] string title,
        [Description("文档类型：requirement、operations、reference 或 other")] string documentType,
        [Description("Markdown 正文")] string content,
        [Description("标签数组")] string[]? tags = null,
        [Description("是否置顶，省略时保留原值")] bool? isPinned = null,
        [Description("本次版本变更备注")] string? changeNote = null)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var current = _documents.Get(id);
        if (current is null) return Error("文档不存在");
        if (_access.GetDocumentDenial(current.ProjectId, mutation: true) is { } denial) return Error(denial);
        if (ValidateDocument(title, documentType, content, tags, changeNote) is { } validation) return Error(validation);
        var result = _documents.Update(id, new ProjectDocument
        {
            Title = title, DocumentType = documentType, Content = content, Tags = tags?.ToList() ?? current.Tags,
            IsPinned = isPinned ?? current.IsPinned, Version = version, ChangeNote = changeNote,
        }, _access.Current.Username);
        return result.Status switch
        {
            DocumentUpdateStatus.Conflict => JsonDefaults.Serialize(new { error = "文档版本冲突，请先读取最新版本", currentVersion = result.Current?.Version, current = result.Current }),
            DocumentUpdateStatus.NotFound => Error("文档不存在"),
            _ => JsonDefaults.Serialize(new { document = result.Document }),
        };
    }

    [McpServerTool(Name = "delete_project_document"), Description("删除项目 Markdown 文档。需要文档编辑权限，必须传 confirm=true。")]
    public string DeleteProjectDocument([Description("文档 id")] string id, [Description("确认删除")] bool confirm = false)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var document = _documents.Get(id);
        if (document is null) return Error("文档不存在");
        if (_access.GetDocumentDenial(document.ProjectId, mutation: true) is { } denial) return Error(denial);
        if (!confirm) return Error($"未执行删除：目标为《{document.Title}》，确认删除请传 confirm=true");
        return _documents.Delete(id) ? JsonDefaults.Serialize(new { deleted = true, id }) : Error("文档不存在");
    }

    [McpServerTool(Name = "pin_project_document"), Description("置顶或取消置顶项目 Markdown 文档。需要文档编辑权限，操作会生成新的文档版本。")]
    public string PinProjectDocument([Description("文档 id")] string id, [Description("读取时的当前 version")] int version, [Description("true 置顶，false 取消置顶")] bool pinned)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var document = _documents.Get(id);
        if (document is null) return Error("文档不存在");
        if (_access.GetDocumentDenial(document.ProjectId, mutation: true) is { } denial) return Error(denial);
        document.Version = version; document.IsPinned = pinned; document.ChangeNote = pinned ? "置顶文档" : "取消文档置顶";
        var result = _documents.Update(id, document, _access.Current.Username);
        return result.Status == DocumentUpdateStatus.Conflict
            ? JsonDefaults.Serialize(new { error = "文档版本冲突，请先读取最新版本", currentVersion = result.Current?.Version, current = result.Current })
            : JsonDefaults.Serialize(new { document = result.Document });
    }

    [McpServerTool(Name = "list_project_document_revisions"), Description("列出项目文档的版本历史，包括版本号、时间、操作人和变更备注。需要文档查看权限。")]
    public string ListProjectDocumentRevisions([Description("文档 id")] string id)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var document = _documents.Get(id);
        if (document is null) return Error("文档不存在");
        if (!_access.CanAccessDocuments(document.ProjectId)) return Error("没有此文档的查看权限");
        return JsonDefaults.Serialize(new { documentId = id, revisions = _documents.ListRevisions(id) });
    }

    [McpServerTool(Name = "restore_project_document_revision"), Description("恢复项目文档的历史版本。需要文档编辑权限，必须提供当前 version，恢复会生成新的版本。")]
    public string RestoreProjectDocumentRevision([Description("文档 id")] string id, [Description("历史 revision id")] long revisionId, [Description("当前文档 version")] int version)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var document = _documents.Get(id);
        if (document is null) return Error("文档不存在");
        if (_access.GetDocumentDenial(document.ProjectId, mutation: true) is { } denial) return Error(denial);
        var result = _documents.RestoreRevision(id, revisionId, version, _access.Current.Username);
        return result.Status switch
        {
            DocumentUpdateStatus.Conflict => JsonDefaults.Serialize(new { error = "文档版本冲突，请先读取最新版本", currentVersion = result.Current?.Version, current = result.Current }),
            DocumentUpdateStatus.NotFound => Error("文档或历史版本不存在"),
            _ => JsonDefaults.Serialize(new { document = result.Document }),
        };
    }

    [McpServerTool(Name = "list_project_tags"), Description("列出项目接口和 Markdown 文档共用的标签。需要项目访问权限。")]
    public string ListProjectTags([Description("项目标识（项目 key）")] string projectKey)
    {
        if (_access.Current is null) return Error("登录已失效，请重新登录");
        var project = _projects.GetByKey(projectKey);
        if (project is null) return Error($"项目不存在：{projectKey}");
        if (!_access.CanAccess(project.Id)) return Error("无权访问此项目");
        return JsonDefaults.Serialize(new { projectKey, tags = _documents.ListTags(project.Id) });
    }

    private static string? ValidateDocument(string title, string type, string content, string[]? tags, string? changeNote)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200) return "文档标题需为 1–200 个字符";
        if (type is not ("requirement" or "operations" or "reference" or "other")) return "不支持的文档类型";
        if (content.Length > 5_000_000) return "文档内容不能超过 5 MB";
        var labels = EndpointRules.NormalizeTags(tags);
        if (labels.Count > EndpointRules.MaxTags || labels.Any(t => t.Length > 50 || t.Any(char.IsControl))) return "标签不能超过 20 个，每个标签最多 50 个字符";
        return changeNote is { Length: > 500 } ? "变更备注不能超过 500 个字符" : null;
    }
}
