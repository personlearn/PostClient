using System.Text.RegularExpressions;
using PostClient.Core;
using PostClient.Data;
using PostClient.Api.Auth;

namespace PostClient.Api.Endpoints;

public static class ProjectsEndpoints
{
    public static void MapProjectsApi(this WebApplication app)
    {
        var g = app.MapGroup("/api/projects");

        g.MapGet("", (ProjectRepository repo, AccessControl access) => Results.Ok(repo.List().Where(p => access.CanAccess(p.Id))));

        g.MapGet("/{id}", (string id, ProjectRepository repo) =>
            repo.Get(id) is { } p ? Results.Ok(p) : ApiResults.Error("项目不存在", 404));

        g.MapPost("", (Project input, ProjectRepository repo, HttpRequest request) =>
        {
            Normalize(input);
            if (Validate(input, repo, null) is { } err) return err;
            var now = Clock.NowIso();
            input.Id = IdGen.NewId();
            input.CreatedAt = now;
            input.UpdatedAt = now;
            input.EndpointCount = 0;
            try { repo.Create(input); }
            catch (Exception ex) when (PersistenceErrors.IsUniqueViolation(ex))
            { return ApiResults.Error($"项目标识“{input.Key}”已存在", 409); }
            return Results.Created($"{request.PathBase}/api/projects/{input.Id}", input);
        });

        g.MapPut("/{id}", (string id, Project input, ProjectRepository repo) =>
        {
            var existing = repo.Get(id);
            if (existing is null) return ApiResults.Error("项目不存在", 404);
            Normalize(input);
            if (Validate(input, repo, id, existing) is { } err) return err;
            input.Id = id;
            input.CreatedAt = existing.CreatedAt;
            input.UpdatedAt = Clock.NowIso();
            try { repo.Update(input); }
            catch (Exception ex) when (PersistenceErrors.IsUniqueViolation(ex))
            { return ApiResults.Error($"项目标识“{input.Key}”已存在", 409); }
            input.Environments ??= existing.Environments;
            return Results.Ok(input);
        });

        g.MapDelete("/{id}", (string id, ProjectRepository repo) =>
            repo.Delete(id) ? Results.NoContent() : ApiResults.Error("项目不存在", 404));

        // ---- 项目下的接口列表 / 新建 ----
        g.MapGet("/{projectId}/endpoints", (string projectId, string? keyword, string? tag, string? method, int? page, int? pageSize, string[]? tags,
            ProjectRepository projects, EndpointRepository repo) =>
        {
            if (projects.Get(projectId) is null) return ApiResults.Error("项目不存在", 404);
            var (items, total) = repo.List(projectId, keyword, tag, method, page, pageSize, tags);
            return Results.Ok(new { items, total });
        });

        g.MapPost("/{projectId}/endpoints", (string projectId, bool? allowDuplicate, EndpointWriteInput input,
            ProjectRepository projects, EndpointRepository repo, HttpRequest request, AccessControl access) =>
        {
            if (projects.Get(projectId) is not { } project) return ApiResults.Error("项目不存在", 404);
            if (input.Group is not null) input.Tag = input.Group;
            if (EndpointWriteInput.ValidateNote(input.ChangeNote) is { } noteError) return ApiResults.Error(noteError, 400);
            if (EndpointRules.NormalizeAndValidate(input) is { } err) return ApiResults.Error(err, 400);
            try
            {
                var created = repo.Create(projectId, input, input.ChangeNote, access.Current?.Username, allowDuplicate == true);
                return Results.Created($"{request.PathBase}/api/endpoints/{created.Id}", created);
            }
            catch (DuplicateEndpointException ex)
            {
                var matches = repo.ListMatches(projectId, ex.Method, ex.Path);
                var baseUrl = project.BaseUrl?.TrimEnd('/');
                return Results.Conflict(new
                {
                    error = ex.Message,
                    code = "duplicate_endpoint",
                    endpointId = matches.FirstOrDefault()?.Id,
                    matches = matches.Select(match => new { match.Id, match.Name, match.Method, url = baseUrl + match.Path }),
                });
            }
        });
    }

    private static void Normalize(Project p)
    {
        p.Key = (p.Key ?? "").Trim().ToLowerInvariant();
        p.Name = (p.Name ?? "").Trim();
        p.Description = string.IsNullOrWhiteSpace(p.Description) ? null : p.Description.Trim();
        p.BaseUrl = string.IsNullOrWhiteSpace(p.BaseUrl) ? null : p.BaseUrl.Trim().TrimEnd('/');
    }

    private static IResult? Validate(Project p, ProjectRepository repo, string? selfId, Project? existing = null)
    {
        if (p.Name.Length == 0) return ApiResults.Error("项目名称不能为空", 400);
        if (p.Name.Length > 100) return ApiResults.Error("项目名称不能超过 100 个字符", 400);
        if (!Regex.IsMatch(p.Key, "^[a-z0-9][a-z0-9_-]{0,31}$"))
            return ApiResults.Error("项目标识需为 1-32 位小写字母、数字、中划线或下划线，且以字母或数字开头", 400);
        if (p.BaseUrl is not null &&
            (!Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)))
            return ApiResults.Error("Base URL 需为 http:// 或 https:// 开头的完整地址", 400);
        if (p.Environments is not null)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var environmentIds = new HashSet<string>(StringComparer.Ordinal);
            var environments = new List<ProjectEnvironment>();
            foreach (var environment in p.Environments)
            {
                var name = environment?.Name?.Trim();
                if (string.IsNullOrEmpty(name) || name.Length > 50 || name.Any(char.IsControl))
                    return ApiResults.Error("环境名称不能为空、超过 50 个字符或包含控制字符", 400);
                if (!names.Add(name)) return ApiResults.Error($"环境名称重复：{name}", 400);

                var baseUrl = environment?.BaseUrl?.Trim().TrimEnd('/');
                if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
                    uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host) ||
                    baseUrl!.IndexOfAny(['?', '#']) >= 0 || uri.UserInfo.Length > 0)
                    return ApiResults.Error($"环境「{name}」的 Base URL 必须是完整的 HTTP 或 HTTPS 地址，且不能包含用户信息、查询参数或片段", 400);
                var previous = existing?.Environments?.Find(item => item.Id == environment?.Id) ?? existing?.FindEnvironment(name);
                var environmentId = previous?.Id ?? IdGen.NewId();
                if (!environmentIds.Add(environmentId)) return ApiResults.Error("不能重复使用同一项目环境", 400);
                environments.Add(new(name, baseUrl) { Id = environmentId });
            }
            p.Environments = environments;
        }
        if (repo.KeyExists(p.Key, selfId)) return ApiResults.Error($"项目标识“{p.Key}”已存在", 409);
        return null;
    }
}
