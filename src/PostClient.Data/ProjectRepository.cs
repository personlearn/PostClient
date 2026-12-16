using Microsoft.Data.Sqlite;
using PostClient.Core;

namespace PostClient.Data;

public sealed class ProjectRepository
{
    private readonly Database _db;
    public ProjectRepository(Database db) => _db = db;

    private const string Columns = "id, key, name, description, base_url, created_at, updated_at";

    public List<Project> List()
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.id, p.key, p.name, p.description, p.base_url, p.created_at, p.updated_at,
                   (SELECT COUNT(*) FROM endpoints e WHERE e.project_id = p.id) AS endpoint_count
            FROM projects p
            ORDER BY p.updated_at DESC, p.name COLLATE NOCASE
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<Project>();
        while (r.Read()) list.Add(Read(r, withCount: true));
        return list;
    }

    public Project? Get(string id)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM projects WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public Project? GetByKey(string key)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM projects WHERE key = @key COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@key", key.Trim());
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    public bool KeyExists(string key, string? excludeId)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM projects WHERE key = @key COLLATE NOCASE AND id <> @exclude LIMIT 1";
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@exclude", excludeId ?? "");
        return cmd.ExecuteScalar() is not null;
    }

    public void Create(Project p)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO projects (id, key, name, description, base_url, created_at, updated_at)
            VALUES (@id, @key, @name, @description, @base_url, @created_at, @updated_at)
            """;
        cmd.Parameters.AddWithValue("@id", p.Id);
        cmd.Parameters.AddWithValue("@key", p.Key);
        cmd.Parameters.AddWithValue("@name", p.Name);
        cmd.Parameters.AddWithValue("@description", (object?)p.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@base_url", (object?)p.BaseUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created_at", p.CreatedAt);
        cmd.Parameters.AddWithValue("@updated_at", p.UpdatedAt);
        cmd.ExecuteNonQuery();
    }

    public bool Update(Project p)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE projects SET key = @key, name = @name, description = @description, base_url = @base_url, updated_at = @updated_at
            WHERE id = @id
            """;
        cmd.Parameters.AddWithValue("@id", p.Id);
        cmd.Parameters.AddWithValue("@key", p.Key);
        cmd.Parameters.AddWithValue("@name", p.Name);
        cmd.Parameters.AddWithValue("@description", (object?)p.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@base_url", (object?)p.BaseUrl ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@updated_at", p.UpdatedAt);
        return cmd.ExecuteNonQuery() > 0;
    }

    public bool Delete(string id)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM projects WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    private static Project Read(SqliteDataReader r, bool withCount = false)
    {
        var p = new Project
        {
            Id = r.GetString(0),
            Key = r.GetString(1),
            Name = r.GetString(2),
            Description = r.IsDBNull(3) ? null : r.GetString(3),
            BaseUrl = r.IsDBNull(4) ? null : r.GetString(4),
            CreatedAt = r.GetString(5),
            UpdatedAt = r.GetString(6),
        };
        if (withCount) p.EndpointCount = r.GetInt32(7);
        return p;
    }
}