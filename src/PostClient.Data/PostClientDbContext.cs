using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PostClient.Core;

namespace PostClient.Data;

public sealed class AuthSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class UserProject
{
    public string UserId { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public bool CanEdit { get; set; }
    public bool CanViewDocuments { get; set; }
    public bool CanEditDocuments { get; set; }
}

public sealed class ProjectVariable
{
    public string ProjectId { get; set; } = "";
    public string EnvironmentId { get; set; } = "";
    public string Name { get; set; } = "";
    public string ProtectedValue { get; set; } = "";
}

public sealed class EndpointRevision
{
    public long Id { get; set; }
    public string EndpointId { get; set; } = "";
    public int Version { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string? ChangeNote { get; set; }
    public string? ChangedBy { get; set; }
    public string CreatedAt { get; set; } = "";
}

public sealed class PostClientDbContext(DbContextOptions<PostClientDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectVariable> ProjectVariables => Set<ProjectVariable>();
    public DbSet<EndpointDetail> Endpoints => Set<EndpointDetail>();
    public DbSet<EndpointRevision> EndpointRevisions => Set<EndpointRevision>();
    public DbSet<ProjectDocument> ProjectDocuments => Set<ProjectDocument>();
    public DbSet<ProjectDocumentRevision> ProjectDocumentRevisions => Set<ProjectDocumentRevision>();
    public DbSet<ProjectLocalFile> ProjectLocalFiles => Set<ProjectLocalFile>();
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<UserProject> UserProjects => Set<UserProject>();
    public DbSet<AuthSetting> AuthSettings => Set<AuthSetting>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var projects = model.Entity<Project>();
        projects.ToTable("projects");
        projects.HasKey(p => p.Id);
        projects.HasIndex(p => p.Key).IsUnique().HasDatabaseName("idx_projects_key");
        projects.Property(p => p.Key).UseCollation("NOCASE");
        projects.Ignore(p => p.EndpointCount);
        projects.Property(p => p.Environments).HasColumnName("environments_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<List<ProjectEnvironment>>(value))
            .Metadata.SetValueComparer(new ValueComparer<List<ProjectEnvironment>?>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => value == null ? null : value.ToList()));

        var variables = model.Entity<ProjectVariable>();
        variables.ToTable("project_variables");
        variables.HasKey(v => new { v.ProjectId, v.EnvironmentId, v.Name });
        variables.HasOne<Project>().WithMany().HasForeignKey(v => v.ProjectId).OnDelete(DeleteBehavior.Cascade);

        var users = model.Entity<UserAccount>();
        users.ToTable("users", table => table.HasCheckConstraint("ck_users_role", "role IN ('admin', 'user')"));
        users.HasKey(u => u.Id);
        users.HasIndex(u => u.Username).IsUnique().HasDatabaseName("idx_users_username");
        users.Property(u => u.Username).UseCollation("NOCASE");
        users.Property(u => u.Enabled).HasDefaultValue(true);
        users.Ignore(u => u.ProjectIds);
        users.Ignore(u => u.EditableProjectIds);
        users.Ignore(u => u.DocumentProjectIds);
        users.Ignore(u => u.EditableDocumentProjectIds);

        var assignments = model.Entity<UserProject>();
        assignments.ToTable("user_projects");
        assignments.Property(p => p.CanEdit).HasDefaultValue(false);
        assignments.Property(p => p.CanViewDocuments).HasDefaultValue(false);
        assignments.Property(p => p.CanEditDocuments).HasDefaultValue(false);
        assignments.HasKey(p => new { p.UserId, p.ProjectId });
        assignments.HasOne<UserAccount>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        assignments.HasOne<Project>().WithMany().HasForeignKey(p => p.ProjectId).OnDelete(DeleteBehavior.Cascade);

        var settings = model.Entity<AuthSetting>();
        settings.ToTable("auth_settings");
        settings.HasKey(s => s.Key);

        var endpoints = model.Entity<EndpointDetail>();
        endpoints.ToTable("endpoints");
        endpoints.HasKey(e => e.Id);
        endpoints.HasOne<Project>().WithMany().HasForeignKey(e => e.ProjectId).OnDelete(DeleteBehavior.Cascade);
        endpoints.HasIndex(e => new { e.ProjectId, e.Method, e.Path }).HasDatabaseName("idx_endpoints_identity");
        endpoints.HasIndex(e => new { e.ProjectId, e.Tag }).HasDatabaseName("idx_endpoints_project_tag");
        endpoints.HasIndex(e => new { e.ProjectId, e.SortOrder }).HasDatabaseName("idx_endpoints_project_sort");
        endpoints.Property(e => e.Version).IsConcurrencyToken().HasDefaultValue(1);
        endpoints.Property(e => e.Status).HasDefaultValue("active");
        endpoints.Property(e => e.SortOrder).HasDefaultValue(0);
        endpoints.Ignore(e => e.ProjectKey);
        endpoints.Ignore(e => e.ProjectName);
        endpoints.PrimitiveCollection(e => e.Tags).IsRequired().HasDefaultValueSql("'[]'");
        endpoints.Property(e => e.Request).HasColumnName("request_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<RequestDef>(value) ?? new RequestDef())
            .Metadata.SetValueComparer(new ValueComparer<RequestDef>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => JsonDefaults.Deserialize<RequestDef>(JsonDefaults.Serialize(value))!));
        endpoints.Property(e => e.Responses).HasColumnName("responses_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<List<ResponseDef>>(value) ?? new List<ResponseDef>())
            .Metadata.SetValueComparer(new ValueComparer<List<ResponseDef>>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => JsonDefaults.Deserialize<List<ResponseDef>>(JsonDefaults.Serialize(value))!));

        var revisions = model.Entity<EndpointRevision>();
        revisions.ToTable("endpoint_revisions");
        revisions.HasKey(r => r.Id);
        revisions.HasOne<EndpointDetail>().WithMany().HasForeignKey(r => r.EndpointId).OnDelete(DeleteBehavior.Cascade);
        revisions.HasIndex(r => new { r.EndpointId, r.Version }).HasDatabaseName("idx_revisions_endpoint");

        var documents = model.Entity<ProjectDocument>();
        documents.ToTable("project_documents");
        documents.Ignore(d => d.ChangeNote);
        documents.HasKey(d => d.Id);
        documents.HasOne<Project>().WithMany().HasForeignKey(d => d.ProjectId).OnDelete(DeleteBehavior.Cascade);
        documents.Property(d => d.Version).IsConcurrencyToken().HasDefaultValue(1);
        documents.Property(d => d.Tags).HasColumnName("tags_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<List<string>>(value) ?? new List<string>())
            .Metadata.SetValueComparer(new ValueComparer<List<string>>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => value.ToList()));
        documents.HasIndex(d => new { d.ProjectId, d.UpdatedAt }).HasDatabaseName("idx_documents_project_updated");
        documents.HasIndex(d => new { d.ProjectId, d.IsPinned, d.UpdatedAt }).HasDatabaseName("idx_documents_project_pinned");

        var localFiles = model.Entity<ProjectLocalFile>();
        localFiles.ToTable("project_local_files");
        localFiles.HasKey(f => f.Id);
        localFiles.HasOne<Project>().WithMany().HasForeignKey(f => f.ProjectId).OnDelete(DeleteBehavior.Cascade);
        localFiles.Property(f => f.Tags).HasColumnName("tags_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<List<string>>(value) ?? new List<string>())
            .Metadata.SetValueComparer(new ValueComparer<List<string>>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => value.ToList()));
        localFiles.HasIndex(f => new { f.ProjectId, f.UpdatedAt }).HasDatabaseName("idx_project_local_files_project_updated");

        var documentRevisions = model.Entity<ProjectDocumentRevision>();
        documentRevisions.ToTable("project_document_revisions");
        documentRevisions.HasKey(r => r.Id);
        documentRevisions.HasOne<ProjectDocument>().WithMany().HasForeignKey(r => r.DocumentId).OnDelete(DeleteBehavior.Cascade);
        documentRevisions.Property(r => r.Tags).HasColumnName("tags_json")
            .HasConversion(value => JsonDefaults.Serialize(value), value => JsonDefaults.Deserialize<List<string>>(value) ?? new List<string>())
            .Metadata.SetValueComparer(new ValueComparer<List<string>>(
                (a, b) => JsonDefaults.Serialize(a) == JsonDefaults.Serialize(b),
                value => JsonDefaults.Serialize(value).GetHashCode(),
                value => value.ToList()));
        documentRevisions.HasIndex(r => new { r.DocumentId, r.Version }).HasDatabaseName("idx_document_revisions_document");
        // Match the existing SQLite names; JSON columns keep their explicit names above.
        foreach (var entity in model.Model.GetEntityTypes())
        foreach (var property in entity.GetProperties())
        {
            if (property.Name is nameof(EndpointDetail.Request) or nameof(EndpointDetail.Responses) or nameof(Project.Environments)) continue;
            property.SetColumnName(string.Concat(property.Name.Select((c, i) =>
                char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString())));
        }
    }
}
