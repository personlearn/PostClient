using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PostClient.Api.Tests;

public sealed partial class AuthTests
{
    [Fact]
    public async Task ConfirmedDuplicatesKeepSeparateDefinitionsAndRequireIdForAmbiguousMcpCalls()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var projectResponse = await admin.PostAsJsonAsync("/api/projects", new
        {
            key = "sales", name = "Sales", baseUrl = "https://example.test/service/",
        });
        Assert.Equal(HttpStatusCode.Created, projectResponse.StatusCode);
        var projectId = (await projectResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var route = $"/api/projects/{projectId}/endpoints";
        var first = new { name = "新增批次", method = "POST", path = "/batches" };
        var second = new { name = "新增差异批次", method = " post ", path = "batches" };
        var created = await admin.PostAsJsonAsync(route, first);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var originalId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var warning = await admin.PostAsJsonAsync(route, second);
        Assert.Equal(HttpStatusCode.Conflict, warning.StatusCode);
        var conflict = await warning.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("duplicate_endpoint", conflict.GetProperty("code").GetString());
        Assert.Equal(originalId, conflict.GetProperty("endpointId").GetString());
        var match = Assert.Single(conflict.GetProperty("matches").EnumerateArray());
        Assert.Equal(first.name, match.GetProperty("name").GetString());
        Assert.Equal("https://example.test/service/batches", match.GetProperty("url").GetString());
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>(route)).GetProperty("total").GetInt32());

        var confirmed = await admin.PostAsJsonAsync(route + "?allowDuplicate=true", second);
        Assert.Equal(HttpStatusCode.Created, confirmed.StatusCode);
        var duplicate = await confirmed.Content.ReadFromJsonAsync<JsonObject>();
        var newId = duplicate!["id"]!.GetValue<string>();
        Assert.NotEqual(originalId, newId);
        Assert.Equal(1, duplicate["version"]!.GetValue<int>());
        duplicate["summary"] = "编辑副本";
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/endpoints/{newId}", duplicate)).StatusCode);
        var thirdAttempt = await admin.PostAsJsonAsync(route, new { name = "第三条", first.method, first.path });
        Assert.Equal(HttpStatusCode.Conflict, thirdAttempt.StatusCode);
        var matches = (await thirdAttempt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("matches");
        Assert.Equal(new[] { first.name, second.name }.Order(), matches.EnumerateArray().Select(m => m.GetProperty("name").GetString()).Order());

        await InitializeMcp(admin);
        var byPath = await Tool(admin, "get_endpoint", new { projectKey = "sales", first.method, first.path });
        Assert.Contains("接口 ID", byPath.GetProperty("error").GetString());
        Assert.Equal(2, byPath.GetProperty("matches").GetArrayLength());
        var sync = await Tool(admin, "sync_endpoints", new
        {
            projectKey = "sales", mode = "commit", items = new[] { new { endpoint = first, expectedVersion = 1 } },
        });
        Assert.Equal("conflict", sync.GetProperty("items")[0].GetProperty("status").GetString());
        var byId = (await Tool(admin, "get_endpoint", new { id = originalId })).GetProperty("endpoint");
        Assert.Equal(1, byId.GetProperty("version").GetInt32());
        Assert.Equal(first.name, byId.GetProperty("name").GetString());
    }

    [Fact]
    public async Task McpSyncPreviewsThenCommitsRetriesAndSkipsWithoutAddingVersions()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        await CreateProject(admin, "sales");
        await InitializeMcp(admin);
        var tools = (await Rpc(admin, "tools/list", new { })).GetProperty("tools");
        Assert.Contains(tools.EnumerateArray(), tool => tool.GetProperty("name").GetString() == "sync_endpoints");
        var initial = (await Tool(admin, "create_endpoint", new
        {
            projectKey = "sales", tag = "legacy-group",
            endpoint = new { name = "修改批次", method = "PATCH", path = "/batches/{id}", tags = new[] { "first", "second" } },
        })).GetProperty("endpoint");
        var id = initial.GetProperty("id").GetString();
        var update = new
        {
            name = "修改批次", method = " patch ", path = "batches/{id}", group = "miniprogarm", tag = "ignored",
            tags = new[] { "second", "first" },
            request = new { body = new { type = "json", example = new { IsDifferenceReport = 0 } } },
        };
        var create = new
        {
            name = "新增批次", method = "POST", path = "/batches", tag = "miniprogarm", tags = new[] { "销量精确提报" },
        };
        const string createNote = "新增可选参数 IsDifferenceReport，1 表示差异提报，0 表示普通提报，省略时按 0 保存。";
        const string updateNote = "省略或传 null 保留原值，显式传 0 可取消差异提报标记。";
        var preview = (await Tool(admin, "sync_endpoints", new
        {
            projectKey = "sales", changeNote = createNote,
            items = new object[] { new { endpoint = update, changeNote = updateNote }, new { endpoint = create } },
        })).GetProperty("items");
        Assert.Equal("updated", preview[0].GetProperty("status").GetString());
        Assert.Equal(id, preview[0].GetProperty("endpointId").GetString());
        Assert.Equal(1, preview[0].GetProperty("expectedVersion").GetInt32());
        Assert.Equal(new[] { "group", "request.body" }, preview[0].GetProperty("changedFields").Deserialize<string[]>());
        Assert.Equal("created", preview[1].GetProperty("status").GetString());
        Assert.Equal(0, preview[1].GetProperty("expectedVersion").GetInt32());
        Assert.Equal(1, (await Tool(admin, "list_endpoints", new { projectKey = "sales" })).GetProperty("total").GetInt32());
        Assert.Single((await Tool(admin, "list_endpoint_revisions", new { id })).GetProperty("revisions").EnumerateArray());

        var concurrent = JsonNode.Parse(initial.GetRawText())!.AsObject();
        concurrent["summary"] = "Another editor saved first";
        Assert.Equal(2, (await Tool(admin, "update_endpoint", new { endpoint = concurrent })).GetProperty("endpoint").GetProperty("version").GetInt32());
        var commitArgs = new
        {
            projectKey = "sales", mode = "commit", changeNote = createNote,
            items = new object[]
            {
                new { endpoint = update, expectedVersion = 1, changeNote = updateNote },
                new { endpoint = create, expectedVersion = 0 },
                new { endpoint = new { method = "invalid", path = "/invalid" } },
                new { endpoint = create, expectedVersion = 0 },
            },
        };
        var results = (await Tool(admin, "sync_endpoints", commitArgs)).GetProperty("items");
        Assert.Equal("conflict", results[0].GetProperty("status").GetString());
        Assert.Equal(2, results[0].GetProperty("currentVersion").GetInt32());
        Assert.Equal(id, results[0].GetProperty("endpointId").GetString());
        Assert.Equal("created", results[1].GetProperty("status").GetString());
        Assert.Equal(1, results[1].GetProperty("version").GetInt32());
        var createdId = results[1].GetProperty("endpointId").GetString();
        Assert.Equal("error", results[2].GetProperty("status").GetString());
        Assert.Equal("error", results[3].GetProperty("status").GetString());

        var retryArgs = new
        {
            projectKey = "sales", mode = "commit",
            items = new[] { new { endpoint = new { update.name, update.method, update.path, update.group, update.tags, update.request, summary = "Another editor saved first" }, expectedVersion = 2, changeNote = updateNote } },
        };
        var retried = (await Tool(admin, "sync_endpoints", retryArgs)).GetProperty("items")[0];
        Assert.Equal("updated", retried.GetProperty("status").GetString());
        Assert.Equal(id, retried.GetProperty("endpointId").GetString());
        Assert.Equal(3, retried.GetProperty("version").GetInt32());
        Assert.Equal("skipped", (await Tool(admin, "sync_endpoints", retryArgs)).GetProperty("items")[0].GetProperty("status").GetString());
        Assert.Equal("skipped", (await Tool(admin, "sync_endpoints", commitArgs)).GetProperty("items")[1].GetProperty("status").GetString());
        var unchanged = (await Tool(admin, "sync_endpoints", new { projectKey = "sales", items = retryArgs.items })).GetProperty("items")[0];
        Assert.Equal("skipped", unchanged.GetProperty("status").GetString());
        Assert.Empty(unchanged.GetProperty("changedFields").EnumerateArray());
        var removedTag = (await Tool(admin, "sync_endpoints", new { projectKey = "sales", mode = "commit", items = new[] { new { endpoint = new { name = "changed", method = "PATCH", path = "/batches/{id}" } } } })).GetProperty("items")[0];
        Assert.Equal("conflict", removedTag.GetProperty("status").GetString());
        Assert.Equal(3, removedTag.GetProperty("currentVersion").GetInt32());

        var history = await admin.GetFromJsonAsync<JsonElement>($"/api/endpoints/{id}/revisions");
        Assert.Equal(new[] { 3, 2, 1 }, history.EnumerateArray().Select(row => row.GetProperty("version").GetInt32()));
        Assert.Equal(updateNote, history[0].GetProperty("changeNote").GetString());
        Assert.Equal("superadmin", history[0].GetProperty("changedBy").GetString());
        Assert.True(history[0].GetProperty("createdAt").TryGetDateTimeOffset(out _));
        Assert.False(history[1].TryGetProperty("changeNote", out _));
        var createdHistory = (await Tool(admin, "list_endpoint_revisions", new { id = createdId })).GetProperty("revisions");
        Assert.Equal(createNote, Assert.Single(createdHistory.EnumerateArray()).GetProperty("changeNote").GetString());
    }

    [Fact]
    public async Task McpSingleResultPreservesLegacyFieldsAndMasksSecretsOnSuccessAndConflict()
    {
        using var app = new AuthApp();
        var (admin, _, jwt) = await Login(app);
        using var client = admin;
        await CreateProject(client, "secure");
        await InitializeMcp(client);
        const string bearer = "sample-target-bearer";
        const string cookie = "sample-target-cookie";
        const string apiKey = "sample-api-key";
        var fromCurl = await Tool(client, "create_endpoint", new
        {
            projectKey = "secure", curl = "curl -X POST 'https://example.test/curl-group' -H 'X-Sample: demo'",
            endpoint = new { name = "cURL example", group = "curl-group", tag = "old" },
        });
        var parsed = fromCurl.GetProperty("endpoint");
        Assert.Equal("POST", parsed.GetProperty("method").GetString());
        Assert.Equal("/curl-group", parsed.GetProperty("path").GetString());
        Assert.Equal("curl-group", parsed.GetProperty("tag").GetString());
        Assert.Single(parsed.GetProperty("request").GetProperty("headers").EnumerateArray());
        var created = await Tool(client, "create_endpoint", new
        {
            projectKey = "secure", tag = "old", group = "miniprogarm", tags = new[] { "销量精确提报" }, maskSecrets = true,
            changeNote = "记录文档的请求头和认证示例。",
            endpoint = new
            {
                name = "示例", method = "GET", path = "/secure", group = "nested",
                request = new { auth = new { type = "bearer", token = bearer }, headers = new[] { new { name = "Cookie", example = cookie }, new { name = "X-Api-Key", example = apiKey } } },
                responses = new[] { new { status = 200, headers = new[] { new { name = "Set-Cookie", example = cookie } } } },
            },
        });
        var endpoint = created.GetProperty("endpoint");
        var id = endpoint.GetProperty("id").GetString();
        Assert.Equal("secure", created.GetProperty("projectKey").GetString());
        Assert.Equal("miniprogarm", endpoint.GetProperty("group").GetString());
        Assert.Equal("miniprogarm", endpoint.GetProperty("tag").GetString());
        AssertMasked(created);
        var maskedGet = await Tool(client, "get_endpoint", new { id, maskSecrets = true });
        Assert.Equal(created.GetRawText(), maskedGet.GetRawText());
        var unmasked = (await Tool(client, "get_endpoint", new { id })).GetProperty("endpoint");
        Assert.Contains(bearer, unmasked.GetRawText());
        var change = JsonNode.Parse(unmasked.GetRawText())!.AsObject();
        change["summary"] = "修改摘要";
        var updated = await Tool(client, "update_endpoint", new { endpoint = change, group = "renamed", tag = "ignored", maskSecrets = true });
        AssertMasked(updated);
        Assert.Equal("renamed", updated.GetProperty("endpoint").GetProperty("tag").GetString());
        Assert.Equal("secure", updated.GetProperty("projectKey").GetString());
        var stale = await Tool(client, "update_endpoint", new { endpoint = change, maskSecrets = true });
        AssertMasked(stale);
        Assert.Equal(2, stale.GetProperty("current").GetProperty("version").GetInt32());
        var batch = await Tool(client, "sync_endpoints", new { projectKey = "secure", mode = "commit", items = new[] { new { endpoint = change, expectedVersion = 1 } } });
        Assert.Equal("conflict", batch.GetProperty("items")[0].GetProperty("status").GetString());
        foreach (var secret in new[] { bearer, cookie, apiKey, jwt }) Assert.DoesNotContain(secret, batch.GetRawText());
        Assert.Equal(1, (await Tool(client, "list_endpoints", new { projectKey = "secure", group = "renamed", tag = "old", tags = new[] { "销量精确提报" } })).GetProperty("total").GetInt32());
        Assert.Equal(1, (await Tool(client, "search_endpoints", new { group = "renamed", tags = new[] { "销量精确提报" } })).GetProperty("total").GetInt32());
        var docs = await Rpc(client, "tools/call", new { name = "get_project_doc", arguments = new { projectKey = "secure", group = "renamed", tag = "old", maskSecrets = true } });
        var md = docs.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains("/secure", md);
        foreach (var secret in new[] { bearer, cookie, apiKey, jwt }) Assert.DoesNotContain(secret, md);

        void AssertMasked(JsonElement result)
        {
            var text = result.GetRawText();
            Assert.Contains("<redacted>", text);
            foreach (var secret in new[] { bearer, cookie, apiKey, jwt }) Assert.DoesNotContain(secret, text);
        }
    }

    [Fact]
    public async Task McpSyncRequiresEditRightsAndRevisionListingRequiresReadRights()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "restricted");
        var projectId = project.GetProperty("id").GetString()!;
        var created = await admin.PostAsJsonAsync($"/api/projects/{projectId}/endpoints", new { name = "only admin", method = "GET", path = "/restricted", changeNote = "API note" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        await CreateUser(admin, "viewer", [projectId]);
        await CreateUser(admin, "outsider", []);
        using var viewer = (await Login(app, "viewer", "test-password")).Client;
        using var outsider = (await Login(app, "outsider", "test-password")).Client;
        await InitializeMcp(viewer);
        await InitializeMcp(outsider);
        var items = new[] { new { endpoint = new { name = "x", method = "POST", path = "/new" }, expectedVersion = 0 } };
        foreach (var mode in new[] { "preview", "commit" })
        {
            Assert.Contains("编辑权限", (await Tool(viewer, "sync_endpoints", new { projectKey = "restricted", items, mode })).GetProperty("error").GetString());
            Assert.Contains("无权", (await Tool(outsider, "sync_endpoints", new { projectKey = "restricted", items, mode })).GetProperty("error").GetString());
        }
        Assert.Equal("API note", (await Tool(viewer, "list_endpoint_revisions", new { id })).GetProperty("revisions")[0].GetProperty("changeNote").GetString());
        Assert.Contains("无权", (await Tool(outsider, "list_endpoint_revisions", new { id })).GetProperty("error").GetString());
    }
    [Fact]
    public async Task McpPatchUpdatePreservesFieldsAndNormalizesLegacySchemas()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        await CreateProject(admin, "schema-patch");
        await InitializeMcp(admin);

        var created = await Tool(admin, "create_endpoint", new
        {
            projectKey = "schema-patch",
            endpoint = new
            {
                name = "发票查询", method = "POST", path = "/invoices/query",
                request = new { body = new { type = "json", schema = new { type = "object", properties = new { query = new { type = "string" } } } } },
                responses = new[] { new
                {
                    status = 200, description = "成功",
                    schema = "{\"type\":\"object\",\"properties\":{\"code\":{\"type\":\"integer\",\"description\":\"业务响应码\"}}}",
                    example = "{\"code\":200}"
                } }
            }
        });
        var initial = created.GetProperty("endpoint");
        Assert.Equal(JsonValueKind.Object, initial.GetProperty("responses")[0].GetProperty("schema").ValueKind);
        Assert.Equal(JsonValueKind.Object, initial.GetProperty("responses")[0].GetProperty("example").ValueKind);
        var id = initial.GetProperty("id").GetString()!;
        var version = initial.GetProperty("version").GetInt32();

        var updated = await Tool(admin, "update_endpoint", new
        {
            endpoint = new
            {
                id, version,
                patch = new { responses = new[] { new { status = 200, description = "查询成功" } } }
            }
        });
        var current = updated.GetProperty("endpoint");
        Assert.Equal("发票查询", current.GetProperty("name").GetString());
        Assert.Equal("POST", current.GetProperty("method").GetString());
        Assert.Equal("查询成功", current.GetProperty("responses")[0].GetProperty("description").GetString());
        Assert.Equal("业务响应码", current.GetProperty("responses")[0].GetProperty("schema").GetProperty("properties").GetProperty("code").GetProperty("description").GetString());

        var stale = await Tool(admin, "update_endpoint", new
        {
            endpoint = new { id, version, patch = new { description = "过期修改" } }
        });
        Assert.Equal("VERSION_CONFLICT", stale.GetProperty("code").GetString());
        Assert.Equal(2, stale.GetProperty("currentVersion").GetInt32());
        Assert.Equal(1, stale.GetProperty("submittedVersion").GetInt32());
        Assert.True(stale.GetProperty("currentEndpoint").ValueKind == JsonValueKind.Object);
        Assert.Contains("description", stale.GetProperty("changedFields").EnumerateArray().Select(x => x.GetString()));

        var invalid = await Tool(admin, "create_endpoint", new
        {
            projectKey = "schema-patch",
            endpoint = new { name = "非法响应", method = "GET", path = "/invalid", responses = new[] { new { status = 200, schema = "{bad" } } }
        });
        Assert.Contains("Schema", invalid.GetProperty("error").GetString());
    }

    [Fact]
    public async Task EndpointMetadataOnlyChangesDoNotCreateNewVersion()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "endpoint-metadata-version");
        var projectId = project.GetProperty("id").GetString()!;
        var route = $"/api/projects/{projectId}/endpoints";
        var createdResponse = await admin.PostAsJsonAsync(route, new
        {
            name = "原名称", method = "GET", path = "/metadata", summary = "原标题",
            tag = "原分组", tags = new[] { "原标签" }, description = "接口正文",
        });
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetString()!;

        var metadataUpdate = await admin.PutAsJsonAsync($"/api/endpoints/{id}", new
        {
            name = "新名称", method = "GET", path = "/metadata", summary = "原标题",
            tag = "新分组", tags = new[] { "新标签" }, description = "接口正文", version = 1,
        });
        Assert.Equal(HttpStatusCode.OK, metadataUpdate.StatusCode);
        var metadataResult = await metadataUpdate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, metadataResult.GetProperty("version").GetInt32());
        var metadataHistory = await admin.GetFromJsonAsync<JsonElement[]>($"/api/endpoints/{id}/revisions");
        Assert.Single(metadataHistory!);

        var contentUpdate = await admin.PutAsJsonAsync($"/api/endpoints/{id}", new
        {
            name = "新名称", method = "GET", path = "/metadata", summary = "原标题",
            tag = "新分组", tags = new[] { "新标签" }, description = "接口正文已修改", version = 1,
        });
        Assert.Equal(HttpStatusCode.OK, contentUpdate.StatusCode);
        var contentResult = await contentUpdate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, contentResult.GetProperty("version").GetInt32());
        var contentHistory = await admin.GetFromJsonAsync<JsonElement[]>($"/api/endpoints/{id}/revisions");
        Assert.Equal(new[] { 2, 1 }, contentHistory!.Select(item => item.GetProperty("version").GetInt32()));
    }
}