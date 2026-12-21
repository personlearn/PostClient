using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Core.Markdown;
using PostClient.Data;

namespace PostClient.Api.Endpoints;

public static class EndpointsEndpoints
{
    public static void MapEndpointsApi(this WebApplication app)
    {
        app.MapGet("/api/endpoints/{id}", (string id, EndpointRepository repo) =>
            repo.Get(id) is { } ep ? Results.Ok(ep) : ApiResults.Error("接口不存在", 404));

        app.MapPut("/api/endpoints/{id}", (string id, EndpointWriteInput input, EndpointRepository repo, AccessControl access) =>
        {
            if (input.Version <= 0) return ApiResults.Error("缺少 version：请先读取最新接口再保存", 400);
            if (input.Group is not null) input.Tag = input.Group;
            if (EndpointWriteInput.ValidateNote(input.ChangeNote) is { } noteError) return ApiResults.Error(noteError, 400);
            if (EndpointRules.NormalizeAndValidate(input) is { } err) return ApiResults.Error(err, 400);
            var r = repo.Update(id, input, input.ChangeNote, access.Current?.Username);
            return r.Status switch
            {
                UpdateStatus.NotFound => ApiResults.Error("接口不存在", 404),
                UpdateStatus.Conflict => Results.Json(new
                {
                    error = $"接口已被其他人修改（当前版本 v{r.Current?.Version}，你提交的是 v{input.Version}），请刷新后合并修改",
                    current = r.Current,
                }, statusCode: 409),
                UpdateStatus.Duplicate => ApiResults.Error("同一项目下已存在相同请求方法和路径的接口", 409),
                _ => Results.Ok(r.Endpoint),
            };
        });

        app.MapDelete("/api/endpoints/{id}", (string id, EndpointRepository repo) =>
            repo.Delete(id) ? Results.NoContent() : ApiResults.Error("接口不存在", 404));

        // 单个接口的 Markdown 文档
        app.MapGet("/api/endpoints/{id}/doc", (string id, bool? mask, string? environment, EndpointRepository repo, ProjectRepository projects) =>
        {
            var ep = repo.Get(id);
            if (ep is null) return ApiResults.Error("接口不存在", 404);
            var project = projects.Get(ep.ProjectId);
            if (project is null) return ApiResults.Error("项目不存在", 404);
            if (!project.TryResolveBaseUrl(environment, out var baseUrl)) return ApiResults.Error("项目环境不存在", 400);
            var md = MarkdownExporter.Endpoint(project, ep, 2, new MarkdownOptions { MaskSecrets = mask == true, BaseUrl = baseUrl });
            return Results.Text(md, "text/markdown; charset=utf-8");
        });

        // 单个接口的 cURL 示例
        app.MapGet("/api/endpoints/{id}/curl", (string id, bool? mask, string? environment, EndpointRepository repo, ProjectRepository projects) =>
        {
            var ep = repo.Get(id);
            if (ep is null) return ApiResults.Error("接口不存在", 404);
            var project = projects.Get(ep.ProjectId);
            if (project is null) return ApiResults.Error("项目不存在", 404);
            if (!project.TryResolveBaseUrl(environment, out var baseUrl)) return ApiResults.Error("项目环境不存在", 400);
            var curl = CurlGenerator.Generate(ep, baseUrl, mask == true);
            return Results.Ok(new { curl });
        });

        // 变更历史
        app.MapGet("/api/endpoints/{id}/revisions", (string id, EndpointRepository repo) =>
        {
            if (repo.Get(id) is null) return ApiResults.Error("接口不存在", 404);
            return Results.Ok(repo.ListRevisions(id));
        });

        app.MapGet("/api/endpoints/{id}/revisions/{revId:long}", (string id, long revId, EndpointRepository repo) =>
        {
            var snap = repo.GetRevision(id, revId);
            return snap is null ? ApiResults.Error("历史版本不存在", 404) : Results.Ok(snap);
        });

        app.MapPost("/api/endpoints/{id}/revisions/{revId:long}/restore", (string id, long revId, EndpointRepository repo, AccessControl access) =>
        {
            var r = repo.RestoreRevision(id, revId, access.Current?.Username);
            return r.Status switch
            {
                UpdateStatus.NotFound => ApiResults.Error("接口或历史版本不存在", 404),
                UpdateStatus.Conflict => Results.Json(new { error = "接口已被修改，请刷新后重试", current = r.Current }, statusCode: 409),
                UpdateStatus.Duplicate => ApiResults.Error("恢复失败：当前项目下已存在相同请求方法和路径的接口", 409),
                _ => Results.Ok(r.Endpoint),
            };
        });
    }
}