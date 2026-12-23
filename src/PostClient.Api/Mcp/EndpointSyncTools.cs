using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PostClient.Api.Auth;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Mcp;

public sealed class EndpointSyncDefinition : EndpointWriteInput
{
    public EndpointSyncDefinition()
    {
        Method = "";
        Path = "";
    }
}

public sealed class EndpointSyncItem
{
    [Description("完整接口定义。必须提供 method 和 path；group 表示分组，旧 tag 是别名，tags 表示标签数组")]
    public EndpointSyncDefinition? Endpoint { get; set; }

    [Description("预览返回的 expectedVersion。0 表示只能新增；更新需要当前版本号。相同定义直接跳过")]
    public int? ExpectedVersion { get; set; }

    [Description("可选：覆盖批次公共备注，也可放在 endpoint.changeNote 内")]
    public string? ChangeNote { get; set; }
}

public sealed partial class PostClientTools
{
    private const int MaxSyncItems = 100;

    [McpServerTool(Name = "sync_endpoints"), Description("按项目 + HTTP 方法 + 路径同步 1–100 条接口。默认 mode=preview，只预览；mode=commit 逐条保存，更新时使用预览返回的 expectedVersion。结果按输入顺序返回，包含 created/updated/skipped/conflict/error、endpointId、version 和 changedFields；冲突项返回 currentVersion。重复提交相同定义会跳过。路径匹配多条时返回 conflict，请按接口 ID 单独更新。预览和提交都需要项目的编辑权限。")]
    public string SyncEndpoints(
        [Description("项目标识，可通过 list_projects 获取")] string projectKey,
        [Description("接口数组，每项为 { endpoint: { name, method, path, group, tags, request, responses, ... }, expectedVersion?, changeNote? }")]
        EndpointSyncItem?[] items,
        [Description("preview 预览（默认），commit 提交")] string mode = "preview",
        [Description("公共版本备注，可被单项覆盖，最多 1000 字符")] string? changeNote = null,
        CancellationToken cancellationToken = default)
    {
        var user = _access.Current;
        if (user is null) return Error("登录已失效，请重新登录");
        if (mode is not ("preview" or "commit")) return Error("mode 必须是 preview 或 commit");
        if (items is not { Length: >= 1 and <= MaxSyncItems }) return Error($"每次需提交 1–{MaxSyncItems} 条接口");
        if (EndpointWriteInput.ValidateNote(changeNote) is { } noteError) return Error(noteError);
        var project = _projects.GetByKey(projectKey);
        if (project is null) return Error($"项目不存在：{projectKey}。可先调用 list_projects 查看可用项目");
        if (AccessControl.GetProjectDenial(user, project.Id, mutation: true) is { } denial) return Error(denial);

        var seen = new HashSet<(string Method, string Path)>();
        var results = new List<SyncResult>(items.Length);
        for (var index = 0; index < items.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = items[index];
            try { results.Add(SyncOne(project.Id, item, index, mode == "preview", changeNote, user.Username, seen)); }
            catch (AmbiguousEndpointException ex)
            {
                results.Add(new(index, "conflict", item?.Endpoint?.Method, item?.Endpoint?.Path, Error: ex.Message));
            }
        }
        return JsonDefaults.Serialize(new { projectKey = project.Key, mode, items = results });
    }

    private SyncResult SyncOne(string projectId, EndpointSyncItem? item, int index, bool preview,
        string? commonNote, string actor, HashSet<(string Method, string Path)> seen)
    {
        var target = item?.Endpoint;
        if (target is null || string.IsNullOrWhiteSpace(target.Method) || string.IsNullOrWhiteSpace(target.Path))
            return new(index, "error", Error: "每条接口必须提供 endpoint.method 和 endpoint.path");
        if (item!.ExpectedVersion < 0)
            return new(index, "error", Error: "expectedVersion 不能小于 0");

        var note = item.ChangeNote ?? target.ChangeNote ?? commonNote;
        if (EndpointWriteInput.ValidateNote(note) is { } noteError)
            return new(index, "error", Error: noteError);
        ApplyClassification(target, target.Group, null, null, null);
        if (string.IsNullOrWhiteSpace(target.Name))
            target.Name = $"{target.Method.Trim().ToUpperInvariant()} {EndpointRules.NormalizePath(target.Path)}";
        if (EndpointRules.NormalizeAndValidate(target) is { } validationError)
            return new(index, "error", Error: validationError);

        var result = new SyncResult(index, "error", target.Method, target.Path);
        if (!seen.Add((target.Method, target.Path)))
            return result with { Error = "同一批次中已出现此方法和路径" };

        var current = _endpoints.GetByPath(projectId, target.Method, target.Path);
        var changes = current is null ? [] : ChangedFields(current, target);
        result = result with
        {
            EndpointId = current?.Id, Version = current?.Version, ExpectedVersion = current?.Version ?? 0,
            ChangedFields = changes,
        };
        if (current is not null && changes.Count == 0) return result with { Status = "skipped" };
        if (preview) return result with { Status = current is null ? "created" : "updated" };

        if (current is null && item.ExpectedVersion is null or 0)
        {
            try
            {
                var created = _endpoints.Create(projectId, target, note, actor);
                return result with { Status = "created", EndpointId = created.Id, Version = created.Version };
            }
            catch (DuplicateEndpointException)
            {
                return RecheckConflict();
            }
        }
        if (current is null || current.Version != item.ExpectedVersion)
            return Conflict(result, current, item.ExpectedVersion);

        target.Version = current.Version;
        var updated = _endpoints.Update(current.Id, target, note, actor, requireUniquePath: true);
        return updated.Status == UpdateStatus.Ok
            ? result with { Status = "updated", Version = updated.Endpoint!.Version }
            : RecheckConflict();

        SyncResult RecheckConflict()
        {
            var latest = _endpoints.GetByPath(projectId, target.Method, target.Path);
            if (latest is not null)
            {
                var latestChanges = ChangedFields(latest, target);
                result = result with { ChangedFields = latestChanges };
                if (latestChanges.Count == 0)
                    return result with { Status = "skipped", EndpointId = latest.Id, Version = latest.Version, ExpectedVersion = latest.Version };
            }
            return Conflict(result, latest, item.ExpectedVersion);
        }
    }

    private static SyncResult Conflict(SyncResult result, EndpointDetail? current, int? suppliedVersion) => result with
    {
        Status = "conflict", EndpointId = current?.Id, Version = current?.Version,
        ExpectedVersion = current?.Version ?? 0, CurrentVersion = current?.Version ?? 0,
        Error = suppliedVersion is null ? "更新需要提供预览返回的 expectedVersion" : "版本已变化，请检查当前接口后重试此条",
    };

    private static List<string> ChangedFields(EndpointDetail current, EndpointDetail target)
    {
        var fields = new List<string>();
        if (current.Name != target.Name) fields.Add("name");
        if (current.Tag != target.Tag) fields.Add("group");
        if (target.Tags is { } tags && !(current.Tags ?? []).ToHashSet(StringComparer.Ordinal).SetEquals(tags)) fields.Add("tags");
        if (current.Summary != target.Summary) fields.Add("summary");
        if (current.Description != target.Description) fields.Add("description");
        if (current.Status != target.Status) fields.Add("status");
        if (current.SortOrder != target.SortOrder) fields.Add("sortOrder");
        if (!ContentEquals(current.Request.Headers, target.Request.Headers)) fields.Add("request.headers");
        if (!ContentEquals(current.Request.PathParams, target.Request.PathParams)) fields.Add("request.pathParams");
        if (!ContentEquals(current.Request.QueryParams, target.Request.QueryParams)) fields.Add("request.queryParams");
        if (!ContentEquals(current.Request.Body, target.Request.Body)) fields.Add("request.body");
        if (!ContentEquals(current.Request.Auth, target.Request.Auth)) fields.Add("request.auth");
        if (!ContentEquals(current.Responses, target.Responses)) fields.Add("responses");
        return fields;
    }

    private static bool ContentEquals<T>(T before, T after) => JsonElement.DeepEquals(
        JsonSerializer.SerializeToElement(before, JsonDefaults.Options),
        JsonSerializer.SerializeToElement(after, JsonDefaults.Options));

    private sealed record SyncResult(int Index, string Status, string? Method = null, string? Path = null,
        string? EndpointId = null, int? Version = null, int? ExpectedVersion = null, int? CurrentVersion = null,
        IReadOnlyList<string>? ChangedFields = null, string? Error = null);
}
