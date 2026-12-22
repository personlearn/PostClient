using Microsoft.EntityFrameworkCore;
using PostClient.Core;

namespace PostClient.Data;

public sealed class UserRepository(IDbContextFactory<PostClientDbContext> factory)
{
    public UserAccount? Get(string id)
    {
        using var db = factory.CreateDbContext();
        return WithProjects(db, db.Users.AsNoTracking().SingleOrDefault(u => u.Id == id));
    }

    public UserAccount? GetByUsername(string username)
    {
        using var db = factory.CreateDbContext();
        return WithProjects(db, db.Users.AsNoTracking().SingleOrDefault(u => u.Username == username));
    }

    public List<UserAccount> List()
    {
        using var db = factory.CreateDbContext();
        var users = db.Users.AsNoTracking().OrderBy(u => u.CreatedAt).ThenBy(u => u.Username).ToList();
        var assignments = db.UserProjects.AsNoTracking().OrderBy(p => p.ProjectId).ToList().ToLookup(p => p.UserId);
        foreach (var user in users) SetProjects(user, assignments[user.Id]);
        return users;
    }

    public void Create(UserAccount user, bool ignoreExisting = false) => Create(user, ignoreExisting, welcomePassword: null);

    public void CreateInitialAdmin(UserAccount user, string protectedPassword) => Create(user, ignoreExisting: true, welcomePassword: protectedPassword);

    private void Create(UserAccount user, bool ignoreExisting, string? welcomePassword)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        if (ignoreExisting && db.Users.Any(u => u.Id == user.Id || u.Username == user.Username)) return;
        db.Users.Add(user);
        if (welcomePassword is not null)
        {
            db.AuthSettings.AddRange(
                new AuthSetting { Key = "initial_admin_welcome", Value = user.TokenVersion },
                new AuthSetting { Key = "initial_admin_password", Value = welcomePassword });
        }
        db.SaveChanges();
        Assign(db, user);
        db.SaveChanges();
        transaction.Commit();
    }

    public UserAccount? GetWelcomeAdmin()
    {
        using var db = factory.CreateDbContext();
        return (from user in db.Users.AsNoTracking()
                join setting in db.AuthSettings on user.TokenVersion equals setting.Value
                where setting.Key == "initial_admin_welcome" && user.Username == "superadmin" && user.Role == "admin" && user.Enabled
                select user).SingleOrDefault();
    }

    public void CompleteWelcome(string userId)
    {
        using var db = factory.CreateDbContext();
        db.AuthSettings.Where(s => (s.Key == "initial_admin_welcome" || s.Key == "initial_admin_password")
            && db.Users.Any(u => u.Id == userId && u.Username == "superadmin")).ExecuteDelete();
    }

    public string? GetWelcomePassword()
    {
        using var db = factory.CreateDbContext();
        return db.AuthSettings.Where(s => s.Key == "initial_admin_password").Select(s => s.Value).SingleOrDefault();
    }

    public bool Update(UserAccount user)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        if (db.Users.Where(u => u.Id == user.Id).ExecuteUpdate(update => update
            .SetProperty(u => u.Username, user.Username).SetProperty(u => u.PasswordHash, user.PasswordHash)
            .SetProperty(u => u.Role, user.Role).SetProperty(u => u.Enabled, user.Enabled)
            .SetProperty(u => u.TokenVersion, user.TokenVersion)) == 0) return false;
        Assign(db, user);
        db.SaveChanges();
        transaction.Commit();
        return true;
    }

    public bool Delete(string id)
    {
        using var db = factory.CreateDbContext();
        return db.Users.Where(u => u.Id == id).ExecuteDelete() > 0;
    }

    // Credential changes must not overwrite concurrent project/role changes.
    public bool UpdateCredentials(string id, string expectedVersion, string newVersion, string? passwordHash = null)
    {
        using var db = factory.CreateDbContext();
        return db.Users.Where(u => u.Id == id && u.TokenVersion == expectedVersion && u.Enabled).ExecuteUpdate(update => update
            .SetProperty(u => u.TokenVersion, newVersion)
            .SetProperty(u => u.PasswordHash, u => passwordHash ?? u.PasswordHash)) > 0;
    }

    public string GetOrCreateSigningKey(string candidate)
    {
        using var db = factory.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var key = db.AuthSettings.SingleOrDefault(s => s.Key == "jwt_signing_key");
        if (key is null)
        {
            key = new AuthSetting { Key = "jwt_signing_key", Value = candidate };
            db.AuthSettings.Add(key);
            db.SaveChanges();
        }
        transaction.Commit();
        return key.Value;
    }

    private static void Assign(PostClientDbContext db, UserAccount user)
    {
        db.UserProjects.Where(p => p.UserId == user.Id).ExecuteDelete();
        var editable = user.EditableProjectIds.ToHashSet(StringComparer.Ordinal);
        var documentView = user.DocumentProjectIds.ToHashSet(StringComparer.Ordinal);
        var documentEdit = user.EditableDocumentProjectIds.ToHashSet(StringComparer.Ordinal);
        db.UserProjects.AddRange(user.ProjectIds.Distinct(StringComparer.Ordinal)
            .Select(projectId => new UserProject
            {
                UserId = user.Id, ProjectId = projectId, CanEdit = editable.Contains(projectId),
                CanViewDocuments = documentView.Contains(projectId), CanEditDocuments = documentEdit.Contains(projectId),
            }));
    }

    private static UserAccount? WithProjects(PostClientDbContext db, UserAccount? user)
    {
        if (user is not null)
            SetProjects(user, db.UserProjects.AsNoTracking().Where(p => p.UserId == user.Id).OrderBy(p => p.ProjectId).ToList());
        return user;
    }

    private static void SetProjects(UserAccount user, IEnumerable<UserProject> assignments)
    {
        user.ProjectIds = assignments.Select(p => p.ProjectId).ToList();
        user.EditableProjectIds = assignments.Where(p => p.CanEdit).Select(p => p.ProjectId).ToList();
        user.DocumentProjectIds = assignments.Where(p => p.CanViewDocuments || p.CanEditDocuments).Select(p => p.ProjectId).ToList();
        user.EditableDocumentProjectIds = assignments.Where(p => p.CanEditDocuments).Select(p => p.ProjectId).ToList();
    }
}
