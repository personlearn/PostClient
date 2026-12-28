using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Tests;

public sealed class DataTests
{
    private static Database NewDatabase(bool initialize = true)
    {
        var db = new Database(Path.Combine(Path.GetTempPath(), "postclient-ef-tests", Guid.NewGuid().ToString("N"), "test.db"));
        if (initialize) db.Initialize();
        return db;
    }

    private static Project Project(Database db, string key = "sample")
    {
        var project = new Project { Id = IdGen.NewId(), Key = key, Name = key, CreatedAt = Clock.NowIso(), UpdatedAt = Clock.NowIso() };
        new ProjectRepository(db).Create(project);
        return project;
    }

    private static EndpointDetail Endpoint(string path, string name = "接口") => new()
    {
        Name = name, Method = "POST", Path = path, Summary = "摘要", Description = "中文描述",
        Request = new RequestDef
        {
            Headers = [new ParamDef { Name = "X-Example", Example = "a&b" }],
            Body = new RequestBodyDef { Type = "json", Example = JsonNode.Parse("{\"中文\":[1,true,null]}") },
        },
        Responses = [new ResponseDef { Status = 201, Description = "已创建" }],
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialMigrationAdoptsLegacyDatabaseWithoutLosingData(bool includesAccounts)
    {
        var db = NewDatabase(initialize: false);
        var endpoint = Endpoint("/legacy");
        endpoint.Id = "legacy-endpoint"; endpoint.ProjectId = "legacy-project"; endpoint.Version = 3;
        endpoint.CreatedAt = endpoint.UpdatedAt = Clock.NowIso();
        var snapshot = JsonDefaults.Serialize(endpoint);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db.DbPath, ForeignKeys = true }.ToString()))
        {
            connection.Open();
            var ddl = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-schema.sql"));
            if (!includesAccounts)
                ddl = Regex.Replace(ddl, @"CREATE TABLE IF NOT EXISTS (users|auth_settings|user_projects) \([\s\S]*?\);", "");
            ExecuteLegacy(connection, ddl);
            ExecuteLegacy(connection, """
                INSERT INTO projects VALUES ('legacy-project', 'legacy', '旧项目', '描述', 'https://example.test', @now, @now);
                INSERT INTO endpoints (id, project_id, name, method, path, request_json, responses_json, version, created_at, updated_at)
                  VALUES ('legacy-endpoint', 'legacy-project', @name, 'POST', '/legacy', @request, @responses, 3, @now, @now);
                INSERT INTO endpoint_revisions (id, endpoint_id, version, snapshot_json, created_at)
                  VALUES (100, 'legacy-endpoint', 3, @snapshot, @now);
                """, ("@now", endpoint.CreatedAt), ("@name", endpoint.Name), ("@request", JsonDefaults.Serialize(endpoint.Request)),
                ("@responses", JsonDefaults.Serialize(endpoint.Responses)), ("@snapshot", snapshot));
            if (includesAccounts)
                ExecuteLegacy(connection, """
                    INSERT INTO users VALUES ('legacy-user', 'LegacyUser', 'existing-hash', 'user', 1, 'existing-version', @now);
                    INSERT INTO user_projects VALUES ('legacy-user', 'legacy-project');
                    INSERT INTO auth_settings VALUES ('jwt_signing_key', 'existing-signing-key');
                    """, ("@now", endpoint.CreatedAt));
        }

        db.Initialize();
        db.Initialize();
        var projects = new ProjectRepository(db);
        var legacyProject = projects.GetByKey("LEGACY")!;
        Assert.Equal("旧项目", legacyProject.Name);
        Assert.True(legacyProject.TryResolveBaseUrl(null, out var defaultBaseUrl));
        Assert.Equal("https://example.test", defaultBaseUrl);
        Assert.Equal(1, Assert.Single(projects.List()).EndpointCount);
        var endpoints = new EndpointRepository(db);
        var migrated = endpoints.Get("legacy-endpoint")!;
        Assert.Equal(3, migrated.Version);
        Assert.Empty(migrated.Tags!);
        Assert.Equal(JsonDefaults.Serialize(endpoint.Request), JsonDefaults.Serialize(migrated.Request));
        Assert.Equal(JsonDefaults.Serialize(endpoint.Responses), JsonDefaults.Serialize(migrated.Responses));
        Assert.Equal(snapshot, JsonDefaults.Serialize(endpoints.GetRevision(endpoint.Id, 100)));
        var migratedRevision = Assert.Single(endpoints.ListRevisions(endpoint.Id));
        Assert.Equal(100, migratedRevision.Id);
        Assert.Null(migratedRevision.ChangeNote);
        Assert.Null(migratedRevision.ChangedBy);
        Assert.True(endpoints.ListRevisions(endpoints.Create("legacy-project", Endpoint("/new")).Id)[0].Id > 100);
        using var context = db.CreateDbContext();
        Assert.Equal(9, context.Database.GetAppliedMigrations().Count());
        Assert.Empty(context.Database.GetPendingMigrations());
        Assert.False(context.Database.HasPendingModelChanges());
        context.Database.OpenConnection();
        using (var command = context.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "PRAGMA journal_mode";
            Assert.Equal("wal", command.ExecuteScalar());
            command.CommandText = "PRAGMA foreign_keys";
            Assert.Equal(1L, command.ExecuteScalar());
        }
        if (includesAccounts)
        {
            var users = new UserRepository(db);
            var user = users.GetByUsername("LEGACYUSER")!;
            Assert.Equal("existing-hash", user.PasswordHash);
            Assert.Equal("existing-version", user.TokenVersion);
            Assert.Equal(["legacy-project"], user.ProjectIds);
            Assert.Empty(user.EditableProjectIds);
            Assert.Equal("existing-signing-key", users.GetOrCreateSigningKey("replacement-must-not-be-used"));
        }
        else Assert.Empty(context.Users);
    }

    [Fact]
    public void VersionConflictsDuplicatePathsAndRevisionRestorePreserveHistory()
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        var first = repo.Create(project.Id, Endpoint("/first"));
        var original = repo.ListRevisions(first.Id).Single();
        first.Description = "已编辑";
        var updated = repo.Update(first.Id, first);
        Assert.Equal(UpdateStatus.Ok, updated.Status);
        Assert.Equal(2, updated.Endpoint!.Version);
        Assert.Equal(UpdateStatus.Conflict, repo.Update(first.Id, first).Status);
        Assert.Throws<DuplicateEndpointException>(() => repo.Create(project.Id, Endpoint("/first")));
        var second = repo.Create(project.Id, Endpoint("/second"));
        second.Path = "/first";
        Assert.Equal(UpdateStatus.Duplicate, repo.Update(second.Id, second).Status);
        var restored = repo.RestoreRevision(first.Id, original.Id);
        Assert.Equal(UpdateStatus.Ok, restored.Status);
        Assert.Equal("接口", restored.Endpoint!.Name);
        Assert.Equal(3, restored.Endpoint.Version);
        Assert.Equal([3, 2, 1], repo.ListRevisions(first.Id).Select(r => r.Version));
        Assert.True(repo.Delete(first.Id));
        Assert.Empty(repo.ListRevisions(first.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportRollsBackAllChangesIncludingDeletedEndpointsAndHistory(bool replace)
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        var original = repo.Create(project.Id, Endpoint("/existing"));
        var revision = repo.ListRevisions(original.Id).Single();
        var invalid = Endpoint("/invalid"); invalid.Name = null!;
        Assert.Throws<DbUpdateException>(() => repo.Import(project.Id, [Endpoint("/new"), invalid], replace));
        Assert.Equal(original.Id, repo.ListDetails(project.Id).Single().Id);
        Assert.Equal(revision.Id, repo.ListRevisions(original.Id).Single().Id);
        Assert.Equal(1, repo.Get(original.Id)!.Version);
    }

    [Fact]
    public void MergeImportKeepsIdentityAndReplaceImportCascadesOldHistory()
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        var original = repo.Create(project.Id, Endpoint("/existing"));
        Assert.Equal(new ImportResult(1, 2, 0), repo.Import(project.Id,
            [Endpoint("/existing", "更新"), Endpoint("/new", "新增"), Endpoint("/new", "同批次更新")], replace: false));
        Assert.Equal(original.Id, repo.GetByPath(project.Id, "POST", "/existing")!.Id);
        Assert.Equal(1, repo.Get(original.Id)!.Version);
        Assert.Equal("同批次更新", repo.GetByPath(project.Id, "POST", "/new")!.Name);
        Assert.Single(repo.ListRevisions(original.Id));
        Assert.Equal(new ImportResult(1, 0, 2), repo.Import(project.Id, [Endpoint("/replacement")], replace: true));
        Assert.Empty(repo.ListRevisions(original.Id));
        Assert.Equal("/replacement", repo.ListDetails(project.Id).Single().Path);
    }

    [Fact]
    public void NestedRequestAndResponseChangesAreTrackedAndRoundTripAsJson()
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        var endpoint = repo.Create(project.Id, Endpoint("/json"));
        using (var context = db.CreateDbContext())
        {
            var tracked = context.Endpoints.Single(e => e.Id == endpoint.Id);
            tracked.Request.Body.Example!["新增"] = "值";
            tracked.Responses[0].Description = "修改响应";
            tracked.Request.Headers.Add(new ParamDef { Name = "X-Added" });
            Assert.Equal(1, context.SaveChanges());
        }
        var actual = repo.Get(endpoint.Id)!;
        Assert.Equal("值", actual.Request.Body.Example!["新增"]!.GetValue<string>());
        Assert.Equal("修改响应", actual.Responses[0].Description);
        Assert.Equal(2, actual.Request.Headers.Count);
    }

    [Fact]
    public void SearchEscapesWildcardsAndProjectDeletesCascadeAssignmentsAndRevisions()
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        repo.Create(project.Id, Endpoint("/literal", @"100%_\示例"));
        repo.Create(project.Id, Endpoint("/other", "100xx示例"));
        Assert.Single(repo.Search(@"%_\"));
        Assert.Equal(1, repo.List(project.Id, keyword: "%", page: 1, pageSize: 1).Total);
        Assert.Equal(2, repo.List(project.Id, method: "post").Total);
        var user = new UserAccount { Id = IdGen.NewId(), Username = "reader", PasswordHash = "hash", TokenVersion = "version", CreatedAt = Clock.NowIso(), ProjectIds = [project.Id] };
        new UserRepository(db).Create(user);
        Assert.True(new ProjectRepository(db).Delete(project.Id));
        using var context = db.CreateDbContext();
        Assert.Empty(context.Endpoints);
        Assert.Empty(context.EndpointRevisions);
        Assert.Empty(context.UserProjects);
        Assert.Single(context.Users);
    }

    [Fact]
    public void CaseInsensitiveUniquenessAndFailedAssignmentsRemainAtomic()
    {
        var db = NewDatabase();
        var project = Project(db, "CaseKey");
        Assert.Throws<DbUpdateException>(() => Project(db, "casekey"));
        var users = new UserRepository(db);
        var user = new UserAccount { Id = IdGen.NewId(), Username = "CaseUser", Role = "user", PasswordHash = "hash", TokenVersion = "original", CreatedAt = Clock.NowIso(), ProjectIds = [project.Id] };
        users.Create(user);
        Assert.NotNull(users.GetByUsername("CASEUSER"));
        Assert.Throws<DbUpdateException>(() => users.Create(new UserAccount { Id = IdGen.NewId(), Username = "caseuser" }));
        user.TokenVersion = "must-rollback"; user.ProjectIds = ["nonexistent-project"];
        Assert.Throws<DbUpdateException>(() => users.Update(user));
        var saved = users.Get(user.Id)!;
        Assert.Equal("original", saved.TokenVersion);
        Assert.Equal([project.Id], saved.ProjectIds);
    }

    [Fact]
    public async Task ConcurrentOperationsUseIndependentContextsAndDetectStaleVersions()
    {
        var db = NewDatabase();
        var project = Project(db);
        var repo = new EndpointRepository(db);
        var original = repo.Create(project.Id, Endpoint("/concurrent"));
        var left = repo.Get(original.Id)!; left.Description = "left";
        var right = repo.Get(original.Id)!; right.Description = "right";
        var results = await Task.WhenAll(Task.Run(() => repo.Update(original.Id, left)), Task.Run(() => repo.Update(original.Id, right)));
        Assert.Single(results, r => r.Status == UpdateStatus.Ok);
        Assert.Single(results, r => r.Status == UpdateStatus.Conflict);
        Assert.Equal(2, repo.ListRevisions(original.Id).Count);
        var users = new UserRepository(db);
        var keys = await Task.WhenAll(Task.Run(() => users.GetOrCreateSigningKey("first")), Task.Run(() => users.GetOrCreateSigningKey("second")));
        Assert.Equal(keys[0], keys[1]);
    }

    private static void ExecuteLegacy(SqliteConnection connection, string sql, params (string Key, string Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (key, value) in parameters) command.Parameters.AddWithValue(key, value);
        command.ExecuteNonQuery();
    }
}
