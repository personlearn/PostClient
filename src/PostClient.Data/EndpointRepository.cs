using Microsoft.Data.Sqlite;
using PostClient.Core;

namespace PostClient.Data;

public sealed class DuplicateEndpointException : Exception
{
    public string Method { get; }
    public string Path { get; }
    public DuplicateEndpointException(string method, string path)
        : base($"该接口已存在：{method} {path}") { Method = method; Path = path; }
}

public enum UpdateStatus { Ok, NotFound, Conflict, Duplicate }

public sealed record UpdateResult(UpdateStatus Status, EndpointDetail? Endpoint, EndpointDetail? Current);

public sealed record ImportResult(int Created, int Updated, int Deleted);

public sealed class EndpointRepository
{
    private readonly Database _db;
    public EndpointRepository(Database db) => _db = db;

    private const string SummaryColumns =
        "id, project_id, name, method, path, tag, summary, status, sort_order, version, created_at, updated_at";

    private const string DetailColumns =
        "id, project_id, name, method, path, tag, summary, description, status, request_json, responses_json, sort_order, version, created_at, updated_at";

    private const string InsertSql = """
        INSERT INTO endpoints (id, project_id, name, method, path, tag, summary, description, status, request_json, responses_json, sort_order, version, created_at, updated_at)
        VALUES (@id, @project_id, @name, @method, @path, @tag, @summary, @description, @status, @request_json, @responses_json, @sort_order, @version, @created_at, @updated_at)
        """;

    private const string UpdateSql = """
        UPDATE endpoints SET
          name = @name, method = @method, path = @path, tag = @tag, summary = @summary, description = @description,
          status = @status, request_json = @request_json, responses_json = @responses_json, sort_order = @sort_order,
          version = @version, updated_at = @updated_at
        WHERE id = @id AND version = @expected_version
        """;

    private const string DuplicateSql = """
        SELECT 1 FROM endpoints
        WHERE project_id = @project_id AND method = @method AND path = @path AND id <> @id
        LIMIT 1
        """;

    // ---------------------------------------------------------------- 查询

    public (List<EndpointSummary> Items, int Total) List(
        string projectId, string? keyword = null, string? tag = null, string? method = null,
        int? page = null, int? pageSize = null)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();

        var where = new List<string> { "project_id = @project_id" };
        cmd.Parameters.AddWithValue("@project_id", projectId);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            where.Add("""
                (name LIKE @kw ESCAPE '\' OR path LIKE @kw ESCAPE '\' OR IFNULL(summary,'') LIKE @kw ESCAPE '\'
                 OR IFNULL(description,'') LIKE @kw ESCAPE '\' OR IFNULL(tag,'') LIKE @kw ESCAPE '\')
                """);
            cmd.Parameters.AddWithValue("@kw", LikePattern(keyword));
        }
        if (tag is not null)
        {
            where.Add("IFNULL(tag,'') = @tag");
            cmd.Parameters.AddWithValue("@tag", tag.Trim());
        }
        if (!string.IsNullOrWhiteSpace(method))
        {
            where.Add("method = @method");
            cmd.Parameters.AddWithValue("@method", method.Trim().ToUpperInvariant());
        }
        var whereSql = string.Join(" AND ", where);

        cmd.CommandText = $"SELECT COUNT(*) FROM endpoints WHERE {whereSql}";
        var total = Convert.ToInt32(cmd.ExecuteScalar());

        var sql = $"SELECT {SummaryColumns} FROM endpoints WHERE {whereSql} ORDER BY IFNULL(tag,'') COLLATE NOCASE, sort_order, path, method";
        if (page is not null && pageSize is not null)
        {
            sql += " LIMIT @limit OFFSET @offset";
            cmd.Parameters.AddWithValue("@limit", pageSize.Value);
            cmd.Parameters.AddWithValue("@offset", (Math.Max(1, page!.Value) - 1) * pageSize.Value);
        }
        cmd.CommandText = sql;
        var items = new List<EndpointSummary>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read()) items.Add(ReadSummary(r));
        }
        return (items, total);
    }

    public List<EndpointDetail> ListDetails(string projectId, string? tag = null)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {DetailColumns} FROM endpoints
            WHERE project_id = @project_id {(tag is null ? "" : "AND IFNULL(tag,'') = @tag")}
            ORDER BY IFNULL(tag,'') COLLATE NOCASE, sort_order, path, method
            """;
        cmd.Parameters.AddWithValue("@project_id", projectId);
        if (tag is not null) cmd.Parameters.AddWithValue("@tag", tag.Trim());
        using var r = cmd.ExecuteReader();
        var list = new List<EndpointDetail>();
        while (r.Read()) list.Add(ReadDetail(r));
        return list;
    }

    public EndpointDetail? Get(string id)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {DetailColumns} FROM endpoints WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadDetail(r) : null;
    }

    public EndpointDetail? GetByPath(string projectId, string method, string path)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {DetailColumns} FROM endpoints WHERE project_id = @project_id AND method = @method AND path = @path";
        cmd.Parameters.AddWithValue("@project_id", projectId);
        cmd.Parameters.AddWithValue("@method", method);
        cmd.Parameters.AddWithValue("@path", path);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadDetail(r) : null;
    }

    public List<EndpointSummary> Search(string keyword, string? projectId = null, int limit = 30, string? userId = null)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT e.id, e.project_id, e.name, e.method, e.path, e.tag, e.summary, e.status, e.sort_order, e.version,
                   e.created_at, e.updated_at, p.key AS project_key, p.name AS project_name
            FROM endpoints e JOIN projects p ON p.id = e.project_id
            WHERE (e.name LIKE @kw ESCAPE '\' OR e.path LIKE @kw ESCAPE '\' OR IFNULL(e.summary,'') LIKE @kw ESCAPE '\'
                   OR IFNULL(e.description,'') LIKE @kw ESCAPE '\' OR IFNULL(e.tag,'') LIKE @kw ESCAPE '\')
              {(projectId is null ? "" : "AND e.project_id = @project_id")}
              {(userId is null ? "" : "AND EXISTS (SELECT 1 FROM user_projects up WHERE up.project_id=e.project_id AND up.user_id=@user_id)")}
            ORDER BY e.updated_at DESC
            LIMIT @limit
            """;
        cmd.Parameters.AddWithValue("@kw", LikePattern(keyword));
        cmd.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 500));
        if (projectId is not null) cmd.Parameters.AddWithValue("@project_id", projectId);
        if (userId is not null) cmd.Parameters.AddWithValue("@user_id", userId);
        using var r = cmd.ExecuteReader();
        var list = new List<EndpointSummary>();
        while (r.Read())
        {
            var s = ReadSummary(r);
            s.ProjectKey = Col(r, "project_key");
            s.ProjectName = Col(r, "project_name");
            list.Add(s);
        }
        return list;
    }

    // ---------------------------------------------------------------- 写入

    public EndpointDetail Create(string projectId, EndpointDetail input)
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();
        if (DuplicateExists(conn, tx, projectId, input.Method, input.Path, null))
            throw new DuplicateEndpointException(input.Method, input.Path);

        var now = Clock.NowIso();
        var ep = BuildForWrite(IdGen.NewId(), projectId, input, 1, now, now);
        try
        {
            using (var cmd = Cmd(conn, tx, InsertSql))
            {
                BindDetail(cmd, ep);
                cmd.ExecuteNonQuery();
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new DuplicateEndpointException(input.Method, input.Path);
        }
        InsertRevision(conn, tx, ep.Id, ep.Version, ep, now);
        tx.Commit();
        return ep;
    }

    public UpdateResult Update(string id, EndpointDetail input)
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();

        var current = GetInternal(conn, tx, id);
        if (current is null) return new UpdateResult(UpdateStatus.NotFound, null, null);
        if (input.Version != current.Version) return new UpdateResult(UpdateStatus.Conflict, null, current);
        if (DuplicateExists(conn, tx, current.ProjectId, input.Method, input.Path, id))
            return new UpdateResult(UpdateStatus.Duplicate, null, current);

        var now = Clock.NowIso();
        var newVersion = current.Version + 1;
        var updated = BuildForWrite(id, current.ProjectId, input, newVersion, current.CreatedAt, now);
        try
        {
            using (var cmd = Cmd(conn, tx, UpdateSql))
            {
                BindDetail(cmd, updated);
                cmd.Parameters.AddWithValue("@expected_version", current.Version);
                if (cmd.ExecuteNonQuery() == 0)
                {
                    tx.Rollback();
                    return new UpdateResult(UpdateStatus.Conflict, null, GetInternal(conn, null, id));
                }
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            tx.Rollback();
            return new UpdateResult(UpdateStatus.Duplicate, null, GetInternal(conn, null, id));
        }
        InsertRevision(conn, tx, id, newVersion, updated, now);
        tx.Commit();
        return new UpdateResult(UpdateStatus.Ok, updated, null);
    }

    public bool Delete(string id)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM endpoints WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return cmd.ExecuteNonQuery() > 0;
    }

    // ---------------------------------------------------------------- 变更历史

    public List<RevisionInfo> ListRevisions(string endpointId)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, version, created_at, snapshot_json FROM endpoint_revisions WHERE endpoint_id = @id ORDER BY version DESC, id DESC";
        cmd.Parameters.AddWithValue("@id", endpointId);
        using var r = cmd.ExecuteReader();
        var list = new List<RevisionInfo>();
        while (r.Read())
        {
            var snap = JsonDefaults.Deserialize<EndpointDetail>(r.GetString(3));
            list.Add(new RevisionInfo
            {
                Id = r.GetInt64(0),
                Version = r.GetInt32(1),
                CreatedAt = r.GetString(2),
                Name = snap?.Name,
                Method = snap?.Method,
                Path = snap?.Path,
            });
        }
        return list;
    }

    public EndpointDetail? GetRevision(string endpointId, long revisionId)
    {
        using var conn = _db.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT snapshot_json FROM endpoint_revisions WHERE endpoint_id = @id AND id = @rev";
        cmd.Parameters.AddWithValue("@id", endpointId);
        cmd.Parameters.AddWithValue("@rev", revisionId);
        var json = cmd.ExecuteScalar() as string;
        return JsonDefaults.Deserialize<EndpointDetail>(json);
    }

    public UpdateResult RestoreRevision(string endpointId, long revisionId)
    {
        var snap = GetRevision(endpointId, revisionId);
        if (snap is null) return new UpdateResult(UpdateStatus.NotFound, null, null);
        var current = Get(endpointId);
        if (current is null) return new UpdateResult(UpdateStatus.NotFound, null, null);
        snap.Id = endpointId;
        snap.ProjectId = current.ProjectId;
        snap.Version = current.Version;
        return Update(endpointId, snap);
    }

    // ---------------------------------------------------------------- 导入

    /// <summary>批量导入（单个事务，要么全部成功要么全部回滚）。replace=true 时先清空项目下已有接口。</summary>
    public ImportResult Import(string projectId, IReadOnlyList<EndpointDetail> items, bool replace)
    {
        using var conn = _db.Open();
        using var tx = conn.BeginTransaction();
        int created = 0, updated = 0, deleted = 0;

        if (replace)
        {
            using var del = Cmd(conn, tx, "DELETE FROM endpoints WHERE project_id = @project_id");
            del.Parameters.AddWithValue("@project_id", projectId);
            deleted = del.ExecuteNonQuery();
        }

        foreach (var item in items)
        {
            var now = Clock.NowIso();
            string? existingId = null;
            int existingVersion = 0;
            string existingCreatedAt = now;

            using (var find = Cmd(conn, tx, "SELECT id, version, created_at FROM endpoints WHERE project_id = @project_id AND method = @method AND path = @path"))
            {
                find.Parameters.AddWithValue("@project_id", projectId);
                find.Parameters.AddWithValue("@method", item.Method);
                find.Parameters.AddWithValue("@path", item.Path);
                using var r = find.ExecuteReader();
                if (r.Read())
                {
                    existingId = r.GetString(0);
                    existingVersion = r.GetInt32(1);
                    existingCreatedAt = r.GetString(2);
                }
            }

            var ep = BuildForWrite(existingId ?? IdGen.NewId(), projectId, item, existingVersion + 1, existingCreatedAt, now);
            if (existingId is null)
            {
                using var ins = Cmd(conn, tx, InsertSql);
                BindDetail(ins, ep);
                ins.ExecuteNonQuery();
                created++;
            }
            else
            {
                using var upd = Cmd(conn, tx, UpdateSql);
                BindDetail(upd, ep);
                upd.Parameters.AddWithValue("@expected_version", existingVersion);
                upd.ExecuteNonQuery();
                updated++;
            }
            InsertRevision(conn, tx, ep.Id, ep.Version, ep, now);
        }

        tx.Commit();
        return new ImportResult(created, updated, deleted);
    }

    // ---------------------------------------------------------------- 内部工具

    private const string InsertRevisionSql =
        "INSERT INTO endpoint_revisions (endpoint_id, version, snapshot_json, created_at) VALUES (@endpoint_id, @version, @snapshot_json, @created_at)";

    private static void InsertRevision(SqliteConnection conn, SqliteTransaction tx, string endpointId, int version, EndpointDetail snapshot, string createdAt)
    {
        using var cmd = Cmd(conn, tx, InsertRevisionSql);
        cmd.Parameters.AddWithValue("@endpoint_id", endpointId);
        cmd.Parameters.AddWithValue("@version", version);
        cmd.Parameters.AddWithValue("@snapshot_json", JsonDefaults.Serialize(snapshot));
        cmd.Parameters.AddWithValue("@created_at", createdAt);
        cmd.ExecuteNonQuery();
    }

    private static bool DuplicateExists(SqliteConnection conn, SqliteTransaction tx, string projectId, string method, string path, string? excludeId)
    {
        using var cmd = Cmd(conn, tx, DuplicateSql);
        cmd.Parameters.AddWithValue("@project_id", projectId);
        cmd.Parameters.AddWithValue("@method", method);
        cmd.Parameters.AddWithValue("@path", path);
        cmd.Parameters.AddWithValue("@id", excludeId ?? "");
        return cmd.ExecuteScalar() is not null;
    }

    private static EndpointDetail? GetInternal(SqliteConnection conn, SqliteTransaction? tx, string id)
    {
        using var cmd = Cmd(conn, tx, $"SELECT {DetailColumns} FROM endpoints WHERE id = @id");
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadDetail(r) : null;
    }

    private static SqliteCommand Cmd(SqliteConnection conn, SqliteTransaction? tx, string sql)
    {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (tx is not null) cmd.Transaction = tx;
        return cmd;
    }

    private static EndpointDetail BuildForWrite(string id, string projectId, EndpointDetail input, int version, string createdAt, string updatedAt) => new()
    {
        Id = id,
        ProjectId = projectId,
        Name = input.Name,
        Method = input.Method,
        Path = input.Path,
        Tag = input.Tag,
        Summary = input.Summary,
        Description = input.Description,
        Status = input.Status,
        SortOrder = input.SortOrder,
        Version = version,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        Request = input.Request ?? new RequestDef(),
        Responses = input.Responses ?? new List<ResponseDef>(),
    };

    private static void BindDetail(SqliteCommand cmd, EndpointDetail ep)
    {
        cmd.Parameters.AddWithValue("@id", ep.Id);
        cmd.Parameters.AddWithValue("@project_id", ep.ProjectId);
        cmd.Parameters.AddWithValue("@name", ep.Name);
        cmd.Parameters.AddWithValue("@method", ep.Method);
        cmd.Parameters.AddWithValue("@path", ep.Path);
        cmd.Parameters.AddWithValue("@tag", (object?)ep.Tag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@summary", (object?)ep.Summary ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@description", (object?)ep.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", ep.Status);
        cmd.Parameters.AddWithValue("@request_json", JsonDefaults.Serialize(ep.Request));
        cmd.Parameters.AddWithValue("@responses_json", JsonDefaults.Serialize(ep.Responses));
        cmd.Parameters.AddWithValue("@sort_order", ep.SortOrder);
        cmd.Parameters.AddWithValue("@version", ep.Version);
        cmd.Parameters.AddWithValue("@created_at", ep.CreatedAt);
        cmd.Parameters.AddWithValue("@updated_at", ep.UpdatedAt);
    }

    private static EndpointSummary ReadSummary(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        ProjectId = r.GetString(1),
        Name = r.GetString(2),
        Method = r.GetString(3),
        Path = r.GetString(4),
        Tag = r.IsDBNull(5) ? null : r.GetString(5),
        Summary = r.IsDBNull(6) ? null : r.GetString(6),
        Status = r.GetString(7),
        SortOrder = r.GetInt32(8),
        Version = r.GetInt32(9),
        CreatedAt = r.GetString(10),
        UpdatedAt = r.GetString(11),
    };

    private static EndpointDetail ReadDetail(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        ProjectId = r.GetString(1),
        Name = r.GetString(2),
        Method = r.GetString(3),
        Path = r.GetString(4),
        Tag = r.IsDBNull(5) ? null : r.GetString(5),
        Summary = r.IsDBNull(6) ? null : r.GetString(6),
        Description = r.IsDBNull(7) ? null : r.GetString(7),
        Status = r.GetString(8),
        Request = JsonDefaults.Deserialize<RequestDef>(r.GetString(9)) ?? new RequestDef(),
        Responses = JsonDefaults.Deserialize<List<ResponseDef>>(r.GetString(10)) ?? new List<ResponseDef>(),
        SortOrder = r.GetInt32(11),
        Version = r.GetInt32(12),
        CreatedAt = r.GetString(13),
        UpdatedAt = r.GetString(14),
    };

    private static string? Col(SqliteDataReader r, string name)
    {
        for (int i = 0; i < r.FieldCount; i++)
            if (r.GetName(i) == name) return r.IsDBNull(i) ? null : r.GetString(i);
        return null;
    }

    private static string LikePattern(string keyword) =>
        "%" + keyword.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}
