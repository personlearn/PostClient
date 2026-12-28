using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PostClient.Core;

namespace PostClient.Data;

public sealed class DuplicateEndpointException(string method, string path) : Exception($"该接口已存在：{method} {path}")
{
    public string Method { get; } = method;
    public string Path { get; } = path;
}

public sealed class AmbiguousEndpointException(string method, string path) : Exception(
    $"{method} {path} 匹配到多条接口，请按接口 ID 操作");

public sealed record EndpointMatch(string Id, string Name, string Method, string Path);

public enum UpdateStatus { Ok, NotFound, Conflict, Duplicate }
public sealed record UpdateResult(UpdateStatus Status, EndpointDetail? Endpoint, EndpointDetail? Current);
public sealed record ImportResult(int Created, int Updated, int Deleted);

public sealed class EndpointRepository(IDbContextFactory<PostClientDbContext> factory)
{
    private static readonly Expression<Func<EndpointDetail, EndpointSummary>> Summary = e => new EndpointSummary
    {
        Id = e.Id, ProjectId = e.ProjectId, Name = e.Name, Method = e.Method, Path = e.Path,
        Tag = e.Tag, Tags = e.Tags, Summary = e.Summary, Status = e.Status, SortOrder = e.SortOrder,
        Version = e.Version, CreatedAt = e.CreatedAt, UpdatedAt = e.UpdatedAt,
    };

    public (List<EndpointSummary> Items, int Total) List(
        string projectId, string? keyword = null, string? tag = null, string? method = null,
        int? page = null, int? pageSize = null, IEnumerable<string>? tags = null)
    {
        using var db = factory.CreateDbContext();
        var query = FilterTags(FilterKeyword(db.Endpoints.AsNoTracking().Where(e => e.ProjectId == projectId), keyword), tags);
        if (tag is not null) query = query.Where(e => (e.Tag ?? "") == tag.Trim());
        if (!string.IsNullOrWhiteSpace(method)) query = query.Where(e => e.Method == method.Trim().ToUpperInvariant());
        var total = query.Count();
        IQueryable<EndpointDetail> ordered = Order(query);
        if (page is not null && pageSize is not null)
            ordered = ordered.Skip((Math.Max(1, page.Value) - 1) * pageSize.Value).Take(pageSize.Value);
        return (ordered.Select(Summary).ToList(), total);
    }

    public List<EndpointDetail> ListDetails(string projectId, string? tag = null, IEnumerable<string>? tags = null)
    {
        using var db = factory.CreateDbContext();
        var query = FilterTags(db.Endpoints.AsNoTracking().Where(e => e.ProjectId == projectId), tags);
        if (tag is not null) query = query.Where(e => (e.Tag ?? "") == tag.Trim());
        return Order(query).ToList();
    }

    public EndpointDetail? Get(string id)
    {
        using var db = factory.CreateDbContext();
        return db.Endpoints.AsNoTracking().SingleOrDefault(e => e.Id == id);
    }

    public EndpointDetail? GetByPath(string projectId, string method, string path)
    {
        using var db = factory.CreateDbContext();
        return SingleMatch(MatchPath(db.Endpoints.AsNoTracking(), projectId, method, path), method, path);
    }

    public List<EndpointSummary> Search(string keyword, string? projectId = null, int limit = 30, string? userId = null, IEnumerable<string>? tags = null, string? group = null)
    {
        using var db = factory.CreateDbContext();
        var query = FilterTags(FilterKeyword(db.Endpoints.AsNoTracking(), keyword), tags);
        if (group is not null) query = query.Where(e => (e.Tag ?? "") == group.Trim());
        if (projectId is not null) query = query.Where(e => e.ProjectId == projectId);
        if (userId is not null) query = query.Where(e => db.UserProjects.Any(p => p.ProjectId == e.ProjectId && p.UserId == userId));
        // Apply project permissions before Take, and avoid loading request/response JSON for summaries.
        var rows = (from e in query.OrderByDescending(e => e.UpdatedAt).Take(Math.Clamp(limit, 1, 500)).Select(Summary)
                    join p in db.Projects on e.ProjectId equals p.Id
                    orderby e.UpdatedAt descending
                    select new { Endpoint = e, ProjectKey = p.Key, ProjectName = p.Name }).ToList();
        foreach (var row in rows)
        {
            row.Endpoint.ProjectKey = row.ProjectKey;
            row.Endpoint.ProjectName = row.ProjectName;
        }
        return rows.Select(row => row.Endpoint).ToList();
    }

    public List<EndpointMatch> ListMatches(string projectId, string method, string path)
    {
        using var db = factory.CreateDbContext();
        return MatchPath(db.Endpoints.AsNoTracking(), projectId, method, path)
            .OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id)
            .Select(e => new EndpointMatch(e.Id, e.Name, e.Method, e.Path)).ToList();
    }

    public EndpointDetail Create(string projectId, EndpointDetail input, string? changeNote = null, string? changedBy = null,
        bool allowDuplicate = false)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        if (!allowDuplicate && MatchPath(db.Endpoints, projectId, input.Method, input.Path).Any())
            throw new DuplicateEndpointException(input.Method, input.Path);
        var now = Clock.NowIso();
        var endpoint = BuildForWrite(IdGen.NewId(), projectId, input, 1, now, now);
        db.Endpoints.Add(endpoint);
        AddRevision(db, endpoint, changeNote, changedBy);
        db.SaveChanges();
        transaction.Commit();
        return endpoint;
    }

    public UpdateResult Update(string id, EndpointDetail input, string? changeNote = null, string? changedBy = null,
        bool requireUniquePath = false)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var current = db.Endpoints.SingleOrDefault(e => e.Id == id);
        if (current is null) return new(UpdateStatus.NotFound, null, null);
        if (input.Version != current.Version) return new(UpdateStatus.Conflict, null, current);
        var changesPath = current.Method != input.Method || current.Path != input.Path;
        if ((changesPath || requireUniquePath) && MatchPath(db.Endpoints, current.ProjectId, input.Method, input.Path).Any(e => e.Id != id))
            return new(UpdateStatus.Duplicate, null, current);
        var now = Clock.NowIso();
        var updated = BuildForWrite(id, current.ProjectId, input, current.Version + 1, current.CreatedAt, now);
        updated.Tags = input.Tags ?? current.Tags;
        var contentChanged = HasContentChanges(current, updated);
        if (!contentChanged) updated.Version = current.Version;
        db.Entry(current).CurrentValues.SetValues(updated);
        if (contentChanged) AddRevision(db, updated, changeNote, changedBy);
        try { db.SaveChanges(); }
        catch (DbUpdateConcurrencyException)
        {
            transaction.Rollback();
            return new(UpdateStatus.Conflict, null, Get(id));
        }
        transaction.Commit();
        return new(UpdateStatus.Ok, updated, null);
    }

    private static bool HasContentChanges(EndpointDetail current, EndpointDetail updated) =>
        !string.Equals(current.Method, updated.Method, StringComparison.Ordinal)
        || !string.Equals(current.Path, updated.Path, StringComparison.Ordinal)
        || !string.Equals(current.Summary, updated.Summary, StringComparison.Ordinal)
        || !string.Equals(current.Description, updated.Description, StringComparison.Ordinal)
        || !string.Equals(JsonDefaults.Serialize(current.Request), JsonDefaults.Serialize(updated.Request), StringComparison.Ordinal)
        || !string.Equals(JsonDefaults.Serialize(current.Responses), JsonDefaults.Serialize(updated.Responses), StringComparison.Ordinal);

    public bool Delete(string id)
    {
        using var db = factory.CreateDbContext();
        return db.Endpoints.Where(e => e.Id == id).ExecuteDelete() > 0;
    }

    public List<RevisionInfo> ListRevisions(string endpointId)
    {
        using var db = factory.CreateDbContext();
        return db.EndpointRevisions.AsNoTracking().Where(r => r.EndpointId == endpointId)
            .OrderByDescending(r => r.Version).ThenByDescending(r => r.Id).ToList()
            .Select(r =>
            {
                var snapshot = JsonDefaults.Deserialize<EndpointDetail>(r.SnapshotJson);
                return new RevisionInfo
                {
                    Id = r.Id, Version = r.Version, CreatedAt = r.CreatedAt, ChangeNote = r.ChangeNote, ChangedBy = r.ChangedBy,
                    Name = snapshot?.Name, Method = snapshot?.Method, Path = snapshot?.Path,
                };
            }).ToList();
    }

    public EndpointDetail? GetRevision(string endpointId, long revisionId)
    {
        using var db = factory.CreateDbContext();
        return JsonDefaults.Deserialize<EndpointDetail>(db.EndpointRevisions
            .Where(r => r.EndpointId == endpointId && r.Id == revisionId).Select(r => r.SnapshotJson).SingleOrDefault());
    }

    public UpdateResult RestoreRevision(string endpointId, long revisionId, string? changedBy = null)
    {
        var snapshot = GetRevision(endpointId, revisionId);
        var current = Get(endpointId);
        if (snapshot is null || current is null) return new(UpdateStatus.NotFound, null, null);
        snapshot.Id = endpointId;
        snapshot.ProjectId = current.ProjectId;
        snapshot.Version = current.Version;
        snapshot.Tags ??= [];
        return Update(endpointId, snapshot, changedBy: changedBy);
    }

    /// <summary>Merge/replace imports and all revision snapshots commit in one transaction.</summary>
    public ImportResult Import(string projectId, IReadOnlyList<EndpointDetail> items, bool replace, string? changedBy = null)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        int created = 0, updated = 0;
        var deleted = replace ? db.Endpoints.Where(e => e.ProjectId == projectId).ExecuteDelete() : 0;
        foreach (var item in items)
        {
            var existing = replace ? null : SingleMatch(MatchPath(db.Endpoints, projectId, item.Method, item.Path), item.Method, item.Path);
            var now = Clock.NowIso();
            var endpoint = BuildForWrite(existing?.Id ?? IdGen.NewId(), projectId, item,
                (existing?.Version ?? 0) + 1, existing?.CreatedAt ?? now, now);
            endpoint.Tags = item.Tags ?? existing?.Tags ?? [];
            if (existing is null)
            {
                db.Endpoints.Add(endpoint);
                AddRevision(db, endpoint, changeNote: null, changedBy);
                created++;
            }
            else
            {
                var contentChanged = HasContentChanges(existing, endpoint);
                if (!contentChanged) endpoint.Version = existing.Version;
                db.Entry(existing).CurrentValues.SetValues(endpoint);
                if (contentChanged) AddRevision(db, endpoint, changeNote: null, changedBy);
                updated++;
            }
            db.SaveChanges();
            db.ChangeTracker.Clear();
        }
        transaction.Commit();
        return new(created, updated, deleted);
    }

    private static IQueryable<EndpointDetail> MatchPath(IQueryable<EndpointDetail> endpoints, string projectId, string method, string path) =>
        endpoints.Where(e => e.ProjectId == projectId && e.Method == method && e.Path == path);

    private static EndpointDetail? SingleMatch(IQueryable<EndpointDetail> matches, string method, string path)
    {
        var candidates = matches.Take(2).ToList();
        if (candidates.Count > 1) throw new AmbiguousEndpointException(method, path);
        return candidates.SingleOrDefault();
    }

    private static void AddRevision(PostClientDbContext db, EndpointDetail endpoint, string? changeNote, string? changedBy) =>
        db.EndpointRevisions.Add(new EndpointRevision
        {
            EndpointId = endpoint.Id, Version = endpoint.Version, SnapshotJson = JsonDefaults.Serialize(endpoint),
            CreatedAt = endpoint.UpdatedAt, ChangedBy = changedBy,
            ChangeNote = string.IsNullOrWhiteSpace(changeNote) ? null : changeNote.Trim(),
        });

    private static IOrderedQueryable<EndpointDetail> Order(IQueryable<EndpointDetail> query) =>
        query.OrderByDescending(e => e.UpdatedAt).ThenByDescending(e => e.CreatedAt).ThenBy(e => EF.Functions.Collate(e.Tag ?? "", "NOCASE")).ThenBy(e => e.SortOrder).ThenBy(e => e.Path).ThenBy(e => e.Method);

    private static IQueryable<EndpointDetail> FilterTags(IQueryable<EndpointDetail> query, IEnumerable<string>? tags)
    {
        var labels = EndpointRules.NormalizeTags(tags);
        if (labels.Count > EndpointRules.MaxTags) return query.Where(_ => false);
        foreach (var tag in labels)
            query = query.Where(e => e.Tags!.Contains(tag));
        return query;
    }

    private static IQueryable<EndpointDetail> FilterKeyword(IQueryable<EndpointDetail> query, string? keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return query;
        var pattern = "%" + keyword.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return query.Where(e => EF.Functions.Like(e.Name, pattern, "\\") || EF.Functions.Like(e.Path, pattern, "\\")
            || EF.Functions.Like(e.Summary ?? "", pattern, "\\") || EF.Functions.Like(e.Description ?? "", pattern, "\\")
            || EF.Functions.Like(e.Tag ?? "", pattern, "\\") || e.Tags!.Any(tag => EF.Functions.Like(tag, pattern, "\\")));
    }

    private static EndpointDetail BuildForWrite(string id, string projectId, EndpointDetail input, int version, string createdAt, string updatedAt) => new()
    {
        Id = id, ProjectId = projectId, Name = input.Name, Method = input.Method, Path = input.Path,
        Tag = input.Tag, Tags = input.Tags ?? [], Summary = input.Summary, Description = input.Description, Status = input.Status,
        SortOrder = input.SortOrder, Version = version, CreatedAt = createdAt, UpdatedAt = updatedAt,
        Request = input.Request ?? new RequestDef(), Responses = input.Responses ?? [],
    };
}
