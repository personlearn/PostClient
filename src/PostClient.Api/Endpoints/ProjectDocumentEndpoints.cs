using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Endpoints;

public sealed record DocumentWriteInput(string Title, string DocumentType, string Content, List<string>? Tags = null,
    bool? IsPinned = null, int Version = 0, string? ChangeNote = null);
public sealed record DocumentPinInput(int Version, bool IsPinned);
public sealed record DocumentRestoreInput(int Version);
public sealed record LocalFileWriteInput(string Name, string FileName, string? MimeType, string? Extension, long Size,
    string? ModifiedAt = null, List<string>? Tags = null, bool? IsPinned = null, int Version = 0);

public static class ProjectDocumentEndpoints
{
    private static readonly string[] DocumentTypes = ["requirement", "operations", "reference", "other"];

    public static void MapProjectDocumentsApi(this WebApplication app)
    {
        var projects = app.MapGroup("/api/projects");
        projects.MapGet("/{projectId}/documents", (string projectId, string? keyword, string? documentType, string[]? tags,
            bool? pinned, int? page, int? pageSize, ProjectRepository projectRepo, ProjectDocumentRepository repo) =>
        {
            if (projectRepo.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            var result = repo.List(projectId, keyword, documentType, tags, pinned, page, pageSize);
            return Results.Ok(new { items = result.Items, total = result.Total, page = page ?? 1, pageSize = pageSize ?? result.Total });
        });

        projects.MapPost("/{projectId}/documents", (string projectId, DocumentWriteInput input, ProjectRepository projectRepo,
            ProjectDocumentRepository repo, AccessControl access, HttpRequest request) =>
        {
            if (projectRepo.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            if (Validate(input, creating: true) is { } error) return ApiResults.Error(error, 400);
            var document = new ProjectDocument
            {
                Title = input.Title, DocumentType = input.DocumentType, Content = input.Content,
                Tags = input.Tags ?? [], IsPinned = input.IsPinned == true, ChangeNote = input.ChangeNote,
            };
            try
            {
                var created = repo.Create(projectId, document, access.Current?.Username);
                return Results.Created($"{request.PathBase}/api/documents/{created.Id}", created);
            }
            catch (Exception ex) when (PersistenceErrors.IsConstraintViolation(ex)) { return ApiResults.Error("文档保存失败，请刷新后重试", 409); }
        });

        projects.MapGet("/{projectId}/local-files", (string projectId, string? keyword, string[]? tags, bool? pinned,
            ProjectRepository projectRepo, ProjectLocalFileRepository repo) =>
        {
            if (projectRepo.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            var result = repo.List(projectId, keyword, tags, pinned);
            return Results.Ok(new { items = result.Items, total = result.Total });
        });

        projects.MapPost("/{projectId}/local-files", (string projectId, LocalFileWriteInput input,
            ProjectRepository projectRepo, ProjectLocalFileRepository repo, AccessControl access, HttpRequest request) =>
        {
            if (projectRepo.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            if (ValidateLocalFile(input, creating: true) is { } error) return ApiResults.Error(error, 400);
            var file = repo.Create(projectId, ToLocalFile(input), access.Current?.Username);
            return Results.Created($"{request.PathBase}/api/local-files/{file.Id}", file);
        });

        projects.MapGet("/{projectId}/tags", (string projectId, ProjectRepository projectRepo, ProjectDocumentRepository repo, AccessControl access) =>
        {
            if (projectRepo.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            if (access.GetDocumentDenial(projectId, mutation: false) is { } denial) return ApiResults.Error(denial, 403);
            return Results.Ok(repo.ListTags(projectId));
        });

        app.MapGet("/api/documents/{id}", (string id, ProjectDocumentRepository repo) =>
            repo.Get(id) is { } document ? Results.Ok(document) : ApiResults.Error("文档不存在", 404));

        app.MapGet("/api/local-files/{id}", (string id, ProjectLocalFileRepository repo) =>
            repo.Get(id) is { } file ? Results.Ok(file) : ApiResults.Error("本地文件记录不存在", 404));

        app.MapPut("/api/local-files/{id}", (string id, LocalFileWriteInput input, ProjectLocalFileRepository repo, AccessControl access) =>
        {
            if (ValidateLocalFile(input, creating: false) is { } error) return ApiResults.Error(error, 400);
            var current = repo.Get(id);
            if (current is null) return ApiResults.Error("本地文件记录不存在", 404);
            var result = repo.Update(id, ToLocalFile(input, current), access.Current?.Username);
            return result.Status switch
            {
                LocalFileUpdateStatus.NotFound => ApiResults.Error("本地文件记录不存在", 404),
                LocalFileUpdateStatus.Conflict => Results.Json(new { error = "本地文件记录已被其他人修改，请刷新后重试", current = result.Current }, statusCode: 409),
                _ => Results.Ok(result.File),
            };
        });

        app.MapDelete("/api/local-files/{id}", (string id, ProjectLocalFileRepository repo) =>
            repo.Delete(id) ? Results.NoContent() : ApiResults.Error("本地文件记录不存在", 404));

        app.MapPut("/api/documents/{id}", (string id, DocumentWriteInput input, ProjectDocumentRepository repo, AccessControl access) =>
        {
            if (Validate(input, creating: false) is { } error) return ApiResults.Error(error, 400);
            if (input.Version <= 0) return ApiResults.Error("缺少 version：请先读取最新文档再保存", 400);
            var current = repo.Get(id);
            if (current is null) return ApiResults.Error("文档不存在", 404);
            var document = new ProjectDocument
            {
                Title = input.Title, DocumentType = input.DocumentType, Content = input.Content,
                Tags = input.Tags ?? current.Tags, IsPinned = input.IsPinned ?? current.IsPinned, Version = input.Version, ChangeNote = input.ChangeNote,
            };
            var result = repo.Update(id, document, access.Current?.Username);
            return result.Status switch
            {
                DocumentUpdateStatus.NotFound => ApiResults.Error("文档不存在", 404),
                DocumentUpdateStatus.Conflict => Results.Json(new { error = $"文档已被其他人修改（当前版本 v{result.Current?.Version}，你提交的是 v{input.Version}），请刷新后合并修改", currentVersion = result.Current?.Version, current = result.Current }, statusCode: 409),
                _ => Results.Ok(result.Document),
            };
        });

        app.MapPost("/api/documents/{id}/pin", (string id, DocumentPinInput input, ProjectDocumentRepository repo, AccessControl access) =>
        {
            var current = repo.Get(id);
            if (current is null) return ApiResults.Error("文档不存在", 404);
            current.IsPinned = input.IsPinned;
            current.Version = input.Version;
            current.ChangeNote = input.IsPinned ? "置顶文档" : "取消文档置顶";
            var result = repo.Update(id, current, access.Current?.Username);
            return result.Status switch
            {
                DocumentUpdateStatus.Conflict => Results.Json(new { error = "文档已被其他人修改，请刷新后重试", current = result.Current }, statusCode: 409),
                DocumentUpdateStatus.NotFound => ApiResults.Error("文档不存在", 404),
                _ => Results.Ok(result.Document),
            };
        });

        app.MapDelete("/api/documents/{id}", (string id, ProjectDocumentRepository repo) =>
            repo.Delete(id) ? Results.NoContent() : ApiResults.Error("文档不存在", 404));

        app.MapGet("/api/documents/{id}/revisions", (string id, ProjectDocumentRepository repo) =>
            repo.Get(id) is null ? ApiResults.Error("文档不存在", 404) : Results.Ok(repo.ListRevisions(id)));

        app.MapGet("/api/documents/{id}/revisions/{revisionId:long}", (string id, long revisionId, ProjectDocumentRepository repo) =>
            repo.GetRevision(id, revisionId) is { } revision ? Results.Ok(revision) : ApiResults.Error("历史版本不存在", 404));

        app.MapPost("/api/documents/{id}/revisions/{revisionId:long}/restore", (string id, long revisionId, DocumentRestoreInput input,
            ProjectDocumentRepository repo, AccessControl access, HttpRequest request) =>
        {
            if (input.Version <= 0) return ApiResults.Error("缺少当前文档 version", 400);
            var result = repo.RestoreRevision(id, revisionId, input.Version, access.Current?.Username);
            return result.Status switch
            {
                DocumentUpdateStatus.NotFound => ApiResults.Error("文档或历史版本不存在", 404),
                DocumentUpdateStatus.Conflict => Results.Json(new { error = "文档已被其他人修改，请刷新后重试", current = result.Current }, statusCode: 409),
                _ => Results.Ok(result.Document),
            };
        });
    }

    private static ProjectLocalFile ToLocalFile(LocalFileWriteInput input, ProjectLocalFile? current = null) => new()
    {
        Name = input.Name, FileName = input.FileName, MimeType = input.MimeType, Extension = input.Extension,
        Size = input.Size, ModifiedAt = input.ModifiedAt, Tags = input.Tags ?? current?.Tags ?? [],
        IsPinned = input.IsPinned ?? current?.IsPinned ?? false, Version = input.Version,
    };

    private static string? ValidateLocalFile(LocalFileWriteInput input, bool creating)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 200) return "文件名称需为 1–200 个字符";
        if (string.IsNullOrWhiteSpace(input.FileName) || input.FileName.Trim().Length > 500) return "文件名需为 1–500 个字符";
        if (input.Size < 0) return "文件大小不能为负数";
        var tags = EndpointRules.NormalizeTags(input.Tags);
        if (tags.Count > EndpointRules.MaxTags || tags.Any(t => t.Length > 50 || t.Any(char.IsControl))) return "标签不能超过 20 个，每个标签最多 50 个字符";
        if (!creating && input.Version <= 0) return "缺少 version";
        return null;
    }

    private static string? Validate(DocumentWriteInput input, bool creating)
    {
        if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Trim().Length > 200) return "文档标题需为 1–200 个字符";
        if (string.IsNullOrWhiteSpace(input.DocumentType) || input.DocumentType.Trim().Length > 50) return "文档类型需为 1–50 个字符";
        if (!DocumentTypes.Contains(input.DocumentType.Trim(), StringComparer.OrdinalIgnoreCase)) return "不支持的文档类型";
        if (input.Content.Length > 5_000_000) return "文档内容不能超过 5 MB";
        var tags = EndpointRules.NormalizeTags(input.Tags);
        if (tags.Count > EndpointRules.MaxTags || tags.Any(t => t.Length > 50 || t.Any(char.IsControl))) return "标签不能超过 20 个，每个标签最多 50 个字符";
        if (!creating && input.Version <= 0) return "缺少 version";
        if (input.ChangeNote is { Length: > 500 }) return "变更备注不能超过 500 个字符";
        return null;
    }
}
