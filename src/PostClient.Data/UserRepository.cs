using Microsoft.Data.Sqlite;
using PostClient.Core;

namespace PostClient.Data;

public sealed class UserRepository(Database db)
{
    public UserAccount? Get(string id) => Find("id", id);
    public UserAccount? GetByUsername(string username) => Find("username", username);

    private UserAccount? Find(string column, string value)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT id, username, password_hash, role, enabled, token_version, created_at FROM users WHERE {column} = @value COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@value", value);
        UserAccount? user;
        using (var r = cmd.ExecuteReader()) user = r.Read() ? Read(r) : null;
        if (user is not null) user.ProjectIds = ProjectIds(conn, user.Id);
        return user;
    }

    public List<UserAccount> List()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, username, password_hash, role, enabled, token_version, created_at FROM users ORDER BY created_at, username COLLATE NOCASE";
        var users = new List<UserAccount>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) users.Add(Read(r));
        foreach (var user in users) user.ProjectIds = ProjectIds(conn, user.Id);
        return users;
    }

    // Foreign keys validate all project assignments in the same transaction as the user.
    public void Create(UserAccount user, bool ignoreExisting = false) => Create(user, ignoreExisting, initialAdmin: false);

    public void CreateInitialAdmin(UserAccount user) => Create(user, ignoreExisting: true, initialAdmin: true);

    private void Create(UserAccount user, bool ignoreExisting, bool initialAdmin)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            INSERT {(ignoreExisting ? "OR IGNORE" : "")} INTO users
              (id, username, password_hash, role, enabled, token_version, created_at)
            VALUES (@id, @username, @hash, @role, @enabled, @version, @created)
            """;
        Bind(cmd, user);
        if (cmd.ExecuteNonQuery() > 0)
        {
            Assign(conn, tx, user);
            if (initialAdmin)
            {
                // Commit the welcome marker together with the new account. Never mark an existing account.
                cmd.Parameters.Clear();
                cmd.CommandText = "INSERT INTO auth_settings (key, value) VALUES ('initial_admin_welcome', @version)";
                cmd.Parameters.AddWithValue("@version", user.TokenVersion);
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    public UserAccount? GetWelcomeAdmin()
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT u.id, u.username, u.password_hash, u.role, u.enabled, u.token_version, u.created_at
            FROM users u JOIN auth_settings s ON s.key='initial_admin_welcome' AND s.value=u.token_version
            WHERE u.username='superadmin' AND u.role='admin' AND u.enabled=1
            """;
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public void CompleteWelcome(string userId)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM auth_settings WHERE key='initial_admin_welcome'
            AND EXISTS (SELECT 1 FROM users WHERE id=@id AND username='superadmin')
            """;
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.ExecuteNonQuery();
    }

    public bool Update(UserAccount user)
    {
        using var conn = db.Open();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE users SET username=@username, password_hash=@hash, role=@role,
              enabled=@enabled, token_version=@version WHERE id=@id
            """;
        Bind(cmd, user);
        if (cmd.ExecuteNonQuery() == 0) return false;
        Assign(conn, tx, user);
        tx.Commit();
        return true;
    }

    public bool Delete(string id)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM users WHERE id=@id";
        cmd.Parameters.AddWithValue("@id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    // Password changes and logout never overwrite role/project changes made concurrently by an administrator.
    public bool UpdateCredentials(string id, string expectedVersion, string newVersion, string? passwordHash = null)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE users SET token_version=@next, password_hash=COALESCE(@hash, password_hash)
            WHERE id=@id AND token_version=@expected AND enabled=1
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@expected", expectedVersion);
        cmd.Parameters.AddWithValue("@next", newVersion);
        cmd.Parameters.AddWithValue("@hash", (object?)passwordHash ?? DBNull.Value);
        return cmd.ExecuteNonQuery() > 0;
    }

    public string GetOrCreateSigningKey(string candidate)
    {
        using var conn = db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO auth_settings (key, value) VALUES ('jwt_signing_key', @value)";
        cmd.Parameters.AddWithValue("@value", candidate);
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT value FROM auth_settings WHERE key='jwt_signing_key'";
        return (string)cmd.ExecuteScalar()!;
    }

    private static void Assign(SqliteConnection conn, SqliteTransaction tx, UserAccount user)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM user_projects WHERE user_id=@id";
        cmd.Parameters.AddWithValue("@id", user.Id);
        cmd.ExecuteNonQuery();
        foreach (var projectId in user.ProjectIds.Distinct(StringComparer.Ordinal))
        {
            cmd.Parameters.Clear();
            cmd.CommandText = "INSERT INTO user_projects (user_id, project_id) VALUES (@user, @project)";
            cmd.Parameters.AddWithValue("@user", user.Id);
            cmd.Parameters.AddWithValue("@project", projectId);
            cmd.ExecuteNonQuery();
        }
    }

    private static List<string> ProjectIds(SqliteConnection conn, string userId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT project_id FROM user_projects WHERE user_id=@id ORDER BY project_id";
        cmd.Parameters.AddWithValue("@id", userId);
        var ids = new List<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetString(0));
        return ids;
    }

    private static void Bind(SqliteCommand cmd, UserAccount user)
    {
        cmd.Parameters.AddWithValue("@id", user.Id);
        cmd.Parameters.AddWithValue("@username", user.Username);
        cmd.Parameters.AddWithValue("@hash", user.PasswordHash);
        cmd.Parameters.AddWithValue("@role", user.Role);
        cmd.Parameters.AddWithValue("@enabled", user.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@version", user.TokenVersion);
        cmd.Parameters.AddWithValue("@created", user.CreatedAt);
    }

    private static UserAccount Read(SqliteDataReader r) => new()
    {
        Id = r.GetString(0), Username = r.GetString(1), PasswordHash = r.GetString(2),
        Role = r.GetString(3), Enabled = r.GetInt32(4) != 0,
        TokenVersion = r.GetString(5), CreatedAt = r.GetString(6),
    };
}
