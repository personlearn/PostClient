using Microsoft.EntityFrameworkCore;
using PostClient.Core;

namespace PostClient.Data;

public sealed class ProjectRepository(IDbContextFactory<PostClientDbContext> factory)
{
    public List<Project> List()
    {
        using var db = factory.CreateDbContext();
        return db.Projects.AsNoTracking().OrderByDescending(p => p.UpdatedAt)
            .ThenBy(p => EF.Functions.Collate(p.Name, "NOCASE"))
            .Select(p => new Project
            {
                Id = p.Id, Key = p.Key, Name = p.Name, Description = p.Description, BaseUrl = p.BaseUrl, Environments = p.Environments,
                CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt,
                EndpointCount = db.Endpoints.Count(e => e.ProjectId == p.Id),
            }).ToList();
    }

    public Project? Get(string id)
    {
        using var db = factory.CreateDbContext();
        return db.Projects.AsNoTracking().SingleOrDefault(p => p.Id == id);
    }

    public Project? GetByKey(string key)
    {
        using var db = factory.CreateDbContext();
        return db.Projects.AsNoTracking().SingleOrDefault(p => p.Key == key.Trim());
    }

    public bool KeyExists(string key, string? excludeId)
    {
        using var db = factory.CreateDbContext();
        return db.Projects.Any(p => p.Key == key && p.Id != (excludeId ?? ""));
    }

    public void Create(Project project)
    {
        using var db = factory.CreateDbContext();
        db.Projects.Add(project);
        db.SaveChanges();
    }

    public bool Update(Project project)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var updated = db.Projects.Where(p => p.Id == project.Id).ExecuteUpdate(update =>
        {
            update.SetProperty(p => p.Key, project.Key).SetProperty(p => p.Name, project.Name)
                .SetProperty(p => p.Description, project.Description).SetProperty(p => p.BaseUrl, project.BaseUrl)
                .SetProperty(p => p.UpdatedAt, project.UpdatedAt);
            if (project.Environments is not null)
                update.SetProperty(p => p.Environments, project.Environments);
        }) > 0;
        if (updated && project.Environments is not null)
        {
            var environmentIds = project.Environments.Select(item => item.Id).ToArray();
            db.ProjectVariables.Where(v => v.ProjectId == project.Id && v.EnvironmentId != "" && !environmentIds.Contains(v.EnvironmentId))
                .ExecuteDelete();
        }
        transaction.Commit();
        return updated;
    }

    public bool Delete(string id)
    {
        using var db = factory.CreateDbContext();
        return db.Projects.Where(p => p.Id == id).ExecuteDelete() > 0;
    }
}
