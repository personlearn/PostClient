using Microsoft.EntityFrameworkCore;
using PostClient.Core;

namespace PostClient.Data;

public enum LocalFileUpdateStatus { Ok, NotFound, Conflict }
public sealed record LocalFileUpdateResult(LocalFileUpdateStatus Status, ProjectLocalFile? File, ProjectLocalFile? Current);

public sealed class ProjectLocalFileRepository(IDbContextFactory<PostClientDbContext> factory)
{
    public (List<ProjectLocalFileSummary> Items, int Total) List(string projectId, string? keyword = null,
        IEnumerable<string>? tags = null, bool? pinned = null)
    {
        using var db = factory.CreateDbContext();
        IEnumerable<ProjectLocalFile> files = db.ProjectLocalFiles.AsNoTracking()
            .Where(f => f.ProjectId == projectId).ToList();
        var search = keyword?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
            files = files.Where(f => f.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || f.FileName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (f.Extension?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || f.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase)));
        var normalizedTags = EndpointRules.NormalizeTags(tags);
        foreach (var tag in normalizedTags)
            files = files.Where(f => f.Tags.Contains(tag, StringComparer.Ordinal));
        if (pinned is not null) files = files.Where(f => f.IsPinned == pinned.Value);
        var ordered = files.OrderByDescending(f => f.IsPinned).ThenByDescending(f => f.UpdatedAt).ThenByDescending(f => f.CreatedAt);
        var total = files.Count();
        return (ordered.Select(ToSummary).ToList(), total);
    }

    public ProjectLocalFile? Get(string id)
    {
        using var db = factory.CreateDbContext();
        return db.ProjectLocalFiles.AsNoTracking().SingleOrDefault(f => f.Id == id);
    }

    public ProjectLocalFile Create(string projectId, ProjectLocalFile input, string? changedBy)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var now = Clock.NowIso();
        var file = BuildForWrite(IdGen.NewId(), projectId, input, 1, now, now, changedBy, changedBy);
        db.ProjectLocalFiles.Add(file);
        db.SaveChanges();
        transaction.Commit();
        return file;
    }

    public LocalFileUpdateResult Update(string id, ProjectLocalFile input, string? changedBy)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var current = db.ProjectLocalFiles.SingleOrDefault(f => f.Id == id);
        if (current is null) return new(LocalFileUpdateStatus.NotFound, null, null);
        if (input.Version != current.Version) return new(LocalFileUpdateStatus.Conflict, null, current);
        var updated = BuildForWrite(id, current.ProjectId, input, current.Version + 1, current.CreatedAt, Clock.NowIso(), current.CreatedBy, changedBy);
        db.Entry(current).CurrentValues.SetValues(updated);
        current.Tags = updated.Tags;
        try { db.SaveChanges(); }
        catch (DbUpdateConcurrencyException) { return new(LocalFileUpdateStatus.Conflict, null, Get(id)); }
        transaction.Commit();
        return new(LocalFileUpdateStatus.Ok, updated, null);
    }

    public bool Delete(string id)
    {
        using var db = factory.CreateDbContext();
        return db.ProjectLocalFiles.Where(f => f.Id == id).ExecuteDelete() > 0;
    }

    private static ProjectLocalFileSummary ToSummary(ProjectLocalFile file) => new()
    {
        Id = file.Id, ProjectId = file.ProjectId, Name = file.Name, FileName = file.FileName,
        MimeType = file.MimeType, Extension = file.Extension, Size = file.Size, ModifiedAt = file.ModifiedAt,
        Tags = file.Tags, IsPinned = file.IsPinned, Version = file.Version, CreatedAt = file.CreatedAt,
        UpdatedAt = file.UpdatedAt, CreatedBy = file.CreatedBy, UpdatedBy = file.UpdatedBy,
    };

    private static ProjectLocalFile BuildForWrite(string id, string projectId, ProjectLocalFile input, int version,
        string createdAt, string updatedAt, string? createdBy, string? updatedBy) => new()
    {
        Id = id, ProjectId = projectId, Name = input.Name.Trim(), FileName = input.FileName.Trim(),
        MimeType = string.IsNullOrWhiteSpace(input.MimeType) ? null : input.MimeType.Trim(),
        Extension = string.IsNullOrWhiteSpace(input.Extension) ? null : input.Extension.Trim().ToLowerInvariant(),
        Size = Math.Max(0, input.Size), ModifiedAt = string.IsNullOrWhiteSpace(input.ModifiedAt) ? null : input.ModifiedAt.Trim(),
        Tags = EndpointRules.NormalizeTags(input.Tags), IsPinned = input.IsPinned, Version = version,
        CreatedAt = createdAt, UpdatedAt = updatedAt, CreatedBy = createdBy, UpdatedBy = updatedBy,
    };
}
