using Microsoft.EntityFrameworkCore;
using PostClient.Core;

namespace PostClient.Data;

public enum DocumentUpdateStatus { Ok, NotFound, Conflict }
public sealed record DocumentUpdateResult(DocumentUpdateStatus Status, ProjectDocument? Document, ProjectDocument? Current);

public sealed class ProjectDocumentRepository(IDbContextFactory<PostClientDbContext> factory)
{
    public (List<ProjectDocumentSummary> Items, int Total) List(string projectId, string? keyword = null, string? documentType = null,
        IEnumerable<string>? tags = null, bool? pinned = null, int? page = null, int? pageSize = null)
    {
        using var db = factory.CreateDbContext();

        // Document tags are stored through a JSON value converter. Materialize the
        // project rows before applying tag and keyword filters so SQLite does not have
        // to translate LINQ operations over the converted collection.
        IEnumerable<ProjectDocument> filtered = db.ProjectDocuments.AsNoTracking()
            .Where(d => d.ProjectId == projectId)
            .ToList();

        var normalizedTags = EndpointRules.NormalizeTags(tags);
        var search = keyword?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            filtered = filtered.Where(d => d.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || d.Content.Contains(search, StringComparison.OrdinalIgnoreCase)
                || d.DocumentType.Contains(search, StringComparison.OrdinalIgnoreCase)
                || d.Tags.Any(tag => tag.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }
        if (!string.IsNullOrWhiteSpace(documentType))
            filtered = filtered.Where(d => string.Equals(d.DocumentType, documentType.Trim(), StringComparison.Ordinal));
        if (pinned is not null)
            filtered = filtered.Where(d => d.IsPinned == pinned.Value);
        foreach (var tag in normalizedTags)
            filtered = filtered.Where(d => d.Tags.Contains(tag, StringComparer.Ordinal));

        var total = filtered.Count();
        IEnumerable<ProjectDocument> ordered = filtered.OrderByDescending(d => d.IsPinned).ThenByDescending(d => d.UpdatedAt).ThenByDescending(d => d.CreatedAt);
        if (page is not null && pageSize is not null)
            ordered = ordered.Skip((Math.Max(1, page.Value) - 1) * Math.Clamp(pageSize.Value, 1, 200))
                .Take(Math.Clamp(pageSize.Value, 1, 200));
        var items = ordered.Select(d => new ProjectDocumentSummary
        {
            Id = d.Id, ProjectId = d.ProjectId, Title = d.Title, DocumentType = d.DocumentType, Tags = d.Tags,
            IsPinned = d.IsPinned, Version = d.Version, CreatedAt = d.CreatedAt, UpdatedAt = d.UpdatedAt,
            CreatedBy = d.CreatedBy, UpdatedBy = d.UpdatedBy,
        }).ToList();
        return (items, total);
    }

    public ProjectDocument? Get(string id)
    {
        using var db = factory.CreateDbContext();
        return db.ProjectDocuments.AsNoTracking().SingleOrDefault(d => d.Id == id);
    }

    public ProjectDocument Create(string projectId, ProjectDocument input, string? changedBy)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var now = Clock.NowIso();
        var document = BuildForWrite(IdGen.NewId(), projectId, input, 1, now, now, changedBy, changedBy);
        db.ProjectDocuments.Add(document);
        AddRevision(db, document, input.ChangeNote, changedBy);
        db.SaveChanges();
        transaction.Commit();
        return document;
    }

    public DocumentUpdateResult Update(string id, ProjectDocument input, string? changedBy)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var current = db.ProjectDocuments.SingleOrDefault(d => d.Id == id);
        if (current is null) return new(DocumentUpdateStatus.NotFound, null, null);
        if (input.Version != current.Version) return new(DocumentUpdateStatus.Conflict, null, current);
        var now = Clock.NowIso();
        var updated = BuildForWrite(id, current.ProjectId, input, current.Version + 1, current.CreatedAt, now, current.CreatedBy, changedBy);
        updated.Tags = input.Tags ?? current.Tags;
        var contentChanged = !string.Equals(current.Content, updated.Content, StringComparison.Ordinal);
        if (!contentChanged) updated.Version = current.Version;
        db.Entry(current).CurrentValues.SetValues(updated);
        current.Tags = updated.Tags;
        if (contentChanged) AddRevision(db, updated, input.ChangeNote, changedBy);
        try { db.SaveChanges(); }
        catch (DbUpdateConcurrencyException) { return new(DocumentUpdateStatus.Conflict, null, Get(id)); }
        transaction.Commit();
        return new(DocumentUpdateStatus.Ok, updated, null);
    }

    public bool Delete(string id)
    {
        using var db = factory.CreateDbContext();
        return db.ProjectDocuments.Where(d => d.Id == id).ExecuteDelete() > 0;
    }

    public List<ProjectDocumentRevision> ListRevisions(string documentId)
    {
        using var db = factory.CreateDbContext();
        return db.ProjectDocumentRevisions.AsNoTracking().Where(r => r.DocumentId == documentId)
            .OrderByDescending(r => r.Version).ThenByDescending(r => r.CreatedAt).ToList();
    }

    public ProjectDocument? GetRevision(string documentId, long revisionId)
    {
        using var db = factory.CreateDbContext();
        var revision = db.ProjectDocumentRevisions.AsNoTracking().SingleOrDefault(r => r.DocumentId == documentId && r.Id == revisionId);
        if (revision is null) return null;
        var current = db.ProjectDocuments.AsNoTracking().SingleOrDefault(d => d.Id == documentId);
        if (current is null) return null;
        return new ProjectDocument
        {
            Id = documentId, ProjectId = current.ProjectId, Title = revision.Title, DocumentType = revision.DocumentType,
            Content = revision.Content, Tags = revision.Tags, IsPinned = revision.IsPinned, Version = revision.Version,
            CreatedAt = current.CreatedAt, UpdatedAt = revision.CreatedAt, CreatedBy = current.CreatedBy, UpdatedBy = revision.ChangedBy,
        };
    }

    public DocumentUpdateResult RestoreRevision(string documentId, long revisionId, int expectedVersion, string? changedBy)
    {
        var revision = GetRevision(documentId, revisionId);
        var current = Get(documentId);
        if (revision is null || current is null) return new(DocumentUpdateStatus.NotFound, null, null);
        revision.Id = documentId;
        revision.ProjectId = current.ProjectId;
        revision.Version = expectedVersion;
        return Update(documentId, revision, changedBy);
    }

    public List<string> ListTags(string projectId)
    {
        using var db = factory.CreateDbContext();

        // Tags are stored as JSON-backed collections. Expand them after materializing the
        // rows because SQLite cannot translate SelectMany over both collection mappings
        // consistently across the primitive-collection and value-converter models.
        var endpointTags = db.Endpoints.AsNoTracking()
            .Where(e => e.ProjectId == projectId)
            .ToList()
            .SelectMany(e => e.Tags ?? []);
        var documentTags = db.ProjectDocuments.AsNoTracking()
            .Where(d => d.ProjectId == projectId)
            .ToList()
            .SelectMany(d => d.Tags ?? []);
        var localFileTags = db.ProjectLocalFiles.AsNoTracking()
            .Where(f => f.ProjectId == projectId)
            .ToList()
            .SelectMany(f => f.Tags ?? []);

        return endpointTags.Concat(documentTags).Concat(localFileTags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(t => t)
            .ToList();
    }

    private static ProjectDocument BuildForWrite(string id, string projectId, ProjectDocument input, int version, string createdAt,
        string updatedAt, string? createdBy, string? updatedBy) => new()
    {
        Id = id, ProjectId = projectId, Title = input.Title.Trim(), DocumentType = input.DocumentType.Trim(), Content = input.Content,
        Tags = EndpointRules.NormalizeTags(input.Tags), IsPinned = input.IsPinned, Version = version, CreatedAt = createdAt, UpdatedAt = updatedAt,
        CreatedBy = createdBy, UpdatedBy = updatedBy,
    };

    private static void AddRevision(PostClientDbContext db, ProjectDocument document, string? changeNote, string? changedBy) =>
        db.ProjectDocumentRevisions.Add(new ProjectDocumentRevision
        {
            DocumentId = document.Id, Version = document.Version, Title = document.Title, DocumentType = document.DocumentType,
            Content = document.Content, Tags = document.Tags, IsPinned = document.IsPinned,
            ChangeNote = string.IsNullOrWhiteSpace(changeNote) ? null : changeNote.Trim(), ChangedBy = changedBy, CreatedAt = document.UpdatedAt,
        });
}
