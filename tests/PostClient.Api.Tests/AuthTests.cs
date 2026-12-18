using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using PostClient.Core;
using PostClient.Data;

namespace PostClient.Api.Tests;

public sealed class AuthApp : WebApplicationFactory<Program>
{
    public string DbFile { get; } = Path.Combine(Path.GetTempPath(), "postclient-auth-tests", Guid.NewGuid().ToString("N"), "test.db");
    public string? InitialPassword { get; init; }
    public string? ExistingDb { get; init; }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Data:DbPath", ExistingDb ?? DbFile);
        if (InitialPassword is not null) builder.UseSetting("Auth:InitialAdminPassword", InitialPassword);
    }
}

public sealed partial class AuthTests
{
    private static async Task<(HttpClient Client, JsonElement User, string Token)> Login(AuthApp app, string name = "superadmin", string? password = null)
    {
        var client = app.CreateClient();
        if (password is null)
        {
            var setup = await client.GetFromJsonAsync<JsonElement>("/api/auth/setup");
            password = setup.GetProperty("welcome").GetProperty("password").GetString()!;
        }
        var response = await client.PostAsJsonAsync("/api/auth/login", new { username = name, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var token = json.GetProperty("token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return (client, json.GetProperty("user"), token);
    }

    private static async Task<JsonElement> CreateProject(HttpClient client, string key)
    {
        var response = await client.PostAsJsonAsync("/api/projects", new { key, name = key });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> CreateUser(HttpClient client, string name, string[] projects, string role = "user")
    {
        var response = await client.PostAsJsonAsync("/api/users", new { username = name, password = "test-password", role, enabled = true, projectIds = projects });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tokenVersion", text, StringComparison.OrdinalIgnoreCase);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("configured-password", "configured-password")]
    public async Task Bootstrap_UsesConfiguredOrRandomPassword_AndHashesIt(string? configured, string? expected)
    {
        using var app = new AuthApp { InitialPassword = configured };
        using var anonymous = app.CreateClient();
        var setup = await anonymous.GetFromJsonAsync<JsonElement>("/api/auth/setup");
        var actual = setup.GetProperty("welcome").GetProperty("password").GetString()!;
        if (expected is null) Assert.Matches("^[A-Za-z0-9_-]{32}$", actual);
        else Assert.Equal(expected, actual);
        expected = actual;
        var (client, user, _) = await Login(app, password: expected);
        Assert.Equal("admin", user.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users")).StatusCode);
        var stored = app.Services.GetRequiredService<UserRepository>().GetByUsername("superadmin")!;
        Assert.NotEqual(expected, stored.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<UserAccount>().VerifyHashedPassword(stored, stored.PasswordHash, expected));
        Assert.Equal(Path.GetFullPath(app.DbFile), app.Services.GetRequiredService<Database>().DbPath);
    }

    [Fact]
    public async Task Restart_DoesNotResetPassword_AndRetainsSigningKey_AndExistingProjects()
    {
        string database;
        string token;
        using (var first = new AuthApp { InitialPassword = "first-password" })
        {
            var login = await Login(first, password: "first-password");
            token = login.Token; database = first.DbFile;
            await CreateProject(login.Client, "existing");
        }
        using var second = new AuthApp { InitialPassword = "different-password", ExistingDb = database };
        var again = await Login(second, password: "first-password");
        Assert.Single((await again.Client.GetFromJsonAsync<JsonElement>("/api/projects")).EnumerateArray());
        using var oldTokenClient = second.CreateClient();
        oldTokenClient.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await oldTokenClient.GetAsync("/api/auth/me")).StatusCode);
        using var anonymous = second.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "different-password" })).StatusCode);
    }

    [Fact]
    public async Task EveryApiAndMcpRequiresLogin_AndLegacyApiKeyCannotBypass()
    {
        using var app = new AuthApp();
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", "legacy-key");
        foreach (var path in new[] { "/api/projects", "/api/users", "/api/auth/me", "/api/endpoints/unknown", "/mcp" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login", new { username = "superadmin", password = "wrong" })).StatusCode);
    }

    [Fact]
    public async Task ProjectPermissionsProtectAllApiResources_AndCannotBeEscalated()
    {
        using var app = new AuthApp();
        var (admin, _, _) = await Login(app);
        var allowed = await CreateProject(admin, "allowed");
        var denied = await CreateProject(admin, "denied");
        var allowedId = allowed.GetProperty("id").GetString()!;
        var deniedId = denied.GetProperty("id").GetString()!;
        var response = await admin.PostAsJsonAsync($"/api/projects/{deniedId}/endpoints", new { name = "private", method = "GET", path = "/private" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var endpoint = await response.Content.ReadFromJsonAsync<JsonElement>();
        var endpointId = endpoint.GetProperty("id").GetString();
        await CreateUser(admin, "limited", [allowedId]);
        var (user, _, _) = await Login(app, "limited", "test-password");
        var visible = await user.GetFromJsonAsync<JsonElement>("/api/projects");
        Assert.Equal(allowedId, Assert.Single(visible.EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync($"/api/projects/{allowedId}")).StatusCode);
        foreach (var path in new[] { $"/api/projects/{deniedId}", $"/api/projects/{deniedId}/endpoints", $"/api/projects/{deniedId}/doc", $"/api/projects/{deniedId}/export?format=jsonl", $"/api/endpoints/{endpointId}", $"/api/endpoints/{endpointId}/doc", $"/api/endpoints/{endpointId}/curl", $"/api/endpoints/{endpointId}/revisions", $"/api/endpoints/{endpointId}/revisions/1", "/api/users" })
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/projects", new { key = "new", name = "new" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync($"/api/projects/{allowedId}", allowed)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync($"/api/projects/{allowedId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/users", new { username = "escalated", role = "admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync($"/api/endpoints/{endpointId}", endpoint)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync($"/api/endpoints/{endpointId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync($"/api/endpoints/{endpointId}/revisions/1/restore", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync($"/api/projects/{deniedId}/import", new StringContent(""))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync($"/api/projects/{deniedId}/endpoints", new { name = "x", method = "GET", path = "/x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync($"/api/projects/{allowedId}/endpoints", new { name = "visible", method = "GET", path = "/visible" })).StatusCode);
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>("/api/projects")).GetArrayLength());
    }

    [Fact]
    public async Task PermissionChangesPasswordResetsLogoutAndDisableRevokeExistingTokens()
    {
        using var app = new AuthApp();
        var (admin, _, _) = await Login(app);
        var project = await CreateProject(admin, "assigned");
        var projectId = project.GetProperty("id").GetString()!;
        var record = await CreateUser(admin, "limited", [projectId]);
        var userId = record.GetProperty("id").GetString();
        var (old, _, _) = await Login(app, "limited", "test-password");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = "limited", role = "user", enabled = true, projectIds = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await old.GetAsync("/api/projects")).StatusCode);
        var (limited, _, _) = await Login(app, "limited", "test-password");
        Assert.Empty((await limited.GetFromJsonAsync<JsonElement>("/api/projects")).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = "limited", password = "reset-password", role = "user", enabled = true, projectIds = new[] { projectId } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await limited.GetAsync("/api/projects")).StatusCode);
        var (reset, _, _) = await Login(app, "limited", "reset-password");
        Assert.Equal(HttpStatusCode.NoContent, (await reset.PostAsJsonAsync("/api/auth/password", new { currentPassword = "reset-password", newPassword = "changed-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reset.GetAsync("/api/auth/me")).StatusCode);
        var (changed, _, _) = await Login(app, "limited", "changed-password");
        Assert.Equal(HttpStatusCode.NoContent, (await changed.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await changed.GetAsync("/api/projects")).StatusCode);
        var (disabled, _, _) = await Login(app, "limited", "changed-password");
        await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = "limited", role = "user", enabled = false, projectIds = new[] { projectId } });
        Assert.Equal(HttpStatusCode.Unauthorized, (await disabled.GetAsync("/api/projects")).StatusCode);
        using var anon = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/auth/login", new { username = "limited", password = "changed-password" })).StatusCode);
    }

    [Fact]
    public async Task BuiltinAndCurrentAdminCannotBeDeletedOrDemoted()
    {
        using var app = new AuthApp();
        var (admin, record, _) = await Login(app);
        var id = record.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.DeleteAsync($"/api/users/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync($"/api/users/{id}", new { username = "superadmin", role = "user", enabled = true, projectIds = Array.Empty<string>() })).StatusCode);
        await CreateUser(admin, "secondadmin", [], "admin");
        var (second, user, _) = await Login(app, "secondadmin", "test-password");
        var secondId = user.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await second.DeleteAsync($"/api/users/{secondId}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await second.PutAsJsonAsync($"/api/users/{secondId}", new { username = "secondadmin", role = "user", enabled = false, projectIds = Array.Empty<string>() })).StatusCode);
    }

    [Fact]
    public async Task ForgedExpiredAndWrongAudienceTokensAreRejected()
    {
        using var app = new AuthApp();
        var (_, user, realToken) = await Login(app);
        using var client = app.CreateClient();
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(realToken);
        var tokens = app.Services.GetRequiredService<PostClient.Api.Auth.JwtTokens>();
        foreach (var (expires, issuer, audience, key) in new[]
        {
            (DateTime.UtcNow.AddMinutes(1), "PostClient", "PostClient", new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('x', 64)))),
            (DateTime.UtcNow.AddMinutes(-5), "PostClient", "PostClient", tokens.Validation.IssuerSigningKey),
            (DateTime.UtcNow.AddMinutes(1), "wrong", "PostClient", tokens.Validation.IssuerSigningKey),
            (DateTime.UtcNow.AddMinutes(1), "PostClient", "wrong", tokens.Validation.IssuerSigningKey),
        })
        {
            var jwt = new JwtSecurityToken(issuer, audience, parsed.Claims.Where(c => c.Type is not ("exp" or "nbf" or "iss" or "aud")), DateTime.UtcNow.AddHours(-1), expires, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/projects")).StatusCode);
        }
    }

    private static async Task<JsonElement> Rpc(HttpClient client, string method, object parameters, int? id = 1)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Accept.Add(new("application/json"));
        request.Headers.Accept.Add(new("text/event-stream"));
        request.Content = JsonContent.Create(id is null
            ? (object)new { jsonrpc = "2.0", method, @params = parameters }
            : new { jsonrpc = "2.0", id, method, @params = parameters });
        var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"MCP {method}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var sessions))
        {
            client.DefaultRequestHeaders.Remove("Mcp-Session-Id");
            client.DefaultRequestHeaders.Add("Mcp-Session-Id", sessions.Single());
        }
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(text)) return default;
        if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
            text = text.Split('\n').First(line => line.StartsWith("data:", StringComparison.Ordinal))[5..].Trim();
        var message = JsonSerializer.Deserialize<JsonElement>(text);
        Assert.False(message.TryGetProperty("error", out _), text);
        return message.GetProperty("result");
    }

    private static async Task InitializeMcp(HttpClient client)
    {
        await Rpc(client, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "auth-tests", version = "1.0" } });
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2025-06-18");
        await Rpc(client, "notifications/initialized", new { }, null);
    }

    private static async Task<JsonElement> Tool(HttpClient client, string name, object args)
    {
        var result = await Rpc(client, "tools/call", new { name, arguments = args });
        return JsonSerializer.Deserialize<JsonElement>(result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    [Fact]
    public async Task TagsRoundTripAcrossMcpAndHttpAndFilterDocumentsIndependentlyFromGroups()
    {
        using var app = new AuthApp();
        var (admin, _, _) = await Login(app);
        var project = await CreateProject(admin, "tagged");
        var projectPath = $"/api/projects/{project.GetProperty("id").GetString()}";
        await InitializeMcp(admin);
        var created = await Tool(admin, "create_endpoint", new
        {
            projectKey = "tagged", tag = "group-one", tags = new[] { " shared ", "ready", "shared", " " },
            endpoint = new { name = "Included example", method = "GET", path = "/included" },
        });
        var item = created.GetProperty("endpoint");
        var endpointPath = $"/api/endpoints/{item.GetProperty("id").GetString()}";
        Assert.Equal("group-one", item.GetProperty("tag").GetString());
        Assert.Equal(new[] { "shared", "ready" }, item.GetProperty("tags").Deserialize<string[]>());
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync(projectPath + "/endpoints", new
        {
            name = "Excluded example", method = "GET", path = "/excluded", tag = "ready", tags = new[] { "shared" },
        })).StatusCode);
        var filtered = await admin.GetFromJsonAsync<JsonElement>(projectPath + "/endpoints?tags=shared&tags=ready&page=1&pageSize=1");
        Assert.Equal(1, filtered.GetProperty("total").GetInt32());
        Assert.Equal(item.GetProperty("id").GetString(), filtered.GetProperty("items")[0].GetProperty("id").GetString());
        var listed = await Tool(admin, "list_endpoints", new { projectKey = "tagged", tag = "group-one", tags = new[] { "ready" } });
        Assert.Equal(1, listed.GetProperty("total").GetInt32());
        var searched = await Tool(admin, "search_endpoints", new { tags = new[] { "ready" } });
        Assert.Equal(1, searched.GetProperty("total").GetInt32());
        var keyword = await Tool(admin, "search_endpoints", new { keyword = "shared" });
        Assert.Equal(2, keyword.GetProperty("total").GetInt32());
        var markdown = await admin.GetStringAsync(projectPath + "/doc?tags=ready");
        Assert.Contains("Included example", markdown);
        Assert.Contains("标签：shared、ready", markdown);
        Assert.DoesNotContain("Excluded example", markdown);
        var exported = await admin.GetStringAsync(projectPath + "/export?format=jsonl&tags=ready");
        Assert.Equal("/included", JsonSerializer.Deserialize<JsonElement>(exported).GetProperty("endpoint").GetProperty("path").GetString());
        var mcpDoc = await Rpc(admin, "tools/call", new
        {
            name = "get_project_doc", arguments = new { projectKey = "tagged", tags = new[] { "ready" } },
        });
        Assert.Equal(markdown, mcpDoc.GetProperty("content")[0].GetProperty("text").GetString());

        var revisions = await admin.GetFromJsonAsync<JsonElement>(endpointPath + "/revisions");
        var revisionId = revisions[0].GetProperty("id").GetInt64();
        var legacyUpdate = await admin.PutAsJsonAsync(endpointPath, new { name = "Updated", method = "GET", path = "/included", version = 1 });
        Assert.Equal(HttpStatusCode.OK, legacyUpdate.StatusCode);
        var updated = await legacyUpdate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, updated.GetProperty("tags").GetArrayLength());
        var cleared = await Tool(admin, "update_endpoint", new
        {
            endpoint = new { id = item.GetProperty("id").GetString(), name = "Updated", method = "GET", path = "/included", version = 2, tags = Array.Empty<string>() },
        });
        Assert.Empty(cleared.GetProperty("endpoint").GetProperty("tags").EnumerateArray());
        var restore = await admin.PostAsJsonAsync($"{endpointPath}/revisions/{revisionId}/restore", new { });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal(2, (await restore.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tags").GetArrayLength());
    }

    [Fact]
    public async Task OnlyExplicitPerProjectEditGrantsAllowEndpointMutations()
    {
        using var app = new AuthApp();
        var (admin, _, _) = await Login(app);
        var readOnly = (await CreateProject(admin, "reader")).GetProperty("id").GetString()!;
        var writable = (await CreateProject(admin, "writer")).GetProperty("id").GetString()!;
        var invalid = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "invalid", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { readOnly }, editableProjectIds = new[] { writable },
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var grant = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "mixed", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { readOnly, writable }, editableProjectIds = new[] { writable },
        });
        Assert.Equal(HttpStatusCode.Created, grant.StatusCode);
        var (user, account, _) = await Login(app, "mixed", "test-password");
        Assert.Equal(writable, Assert.Single(account.GetProperty("editableProjectIds").EnumerateArray()).GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await user.DeleteAsync($"/api/projects/{writable}")).StatusCode);

        var endpointInput = new { name = "example", method = "GET", path = "/example" };
        foreach (var (projectId, writer) in new[] { (readOnly, false), (writable, true) })
        {
            var projectPath = $"/api/projects/{projectId}";
            var create = await (writer ? user : admin).PostAsJsonAsync($"{projectPath}/endpoints", endpointInput);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            var endpoint = await create.Content.ReadFromJsonAsync<JsonElement>();
            var endpointPath = $"/api/endpoints/{endpoint.GetProperty("id").GetString()}";
            Assert.Equal(HttpStatusCode.OK, (await user.GetAsync(endpointPath)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await user.GetAsync(endpointPath + "/doc")).StatusCode);
            var revisions = await user.GetFromJsonAsync<JsonElement>(endpointPath + "/revisions");
            var revisionId = Assert.Single(revisions.EnumerateArray()).GetProperty("id").GetInt64();
            var expected = writer ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
            Assert.Equal(expected, (await user.PutAsJsonAsync(endpointPath, endpoint)).StatusCode);
            Assert.Equal(expected, (await user.PostAsJsonAsync($"{endpointPath}/revisions/{revisionId}/restore", new { })).StatusCode);
            Assert.Equal(expected, (await user.PostAsync(projectPath + "/import", new StringContent(JsonSerializer.Serialize(endpointInput)))).StatusCode);
            Assert.Equal(writer ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden, (await user.DeleteAsync(endpointPath)).StatusCode);
        }
        // The debug endpoint still authorizes readers, even when its own input validation fails.
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/http/send", new { url = "invalid" })).StatusCode);
        var userId = account.GetProperty("id").GetString();
        var revoke = await admin.PutAsJsonAsync($"/api/users/{userId}", new
        {
            username = "mixed", role = "user", enabled = true,
            projectIds = new[] { readOnly, writable }, editableProjectIds = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/auth/me")).StatusCode);
        var (reader, _, _) = await Login(app, "mixed", "test-password");
        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"/api/projects/{writable}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync($"/api/projects/{writable}/endpoints", endpointInput)).StatusCode);
    }

    [Fact]
    public async Task McpToolsEnforceProjectScopeForQueriesSearchDocumentsAndMutations()
    {
        using var app = new AuthApp();
        var (admin, _, _) = await Login(app);
        var allowed = await CreateProject(admin, "allowed");
        var denied = await CreateProject(admin, "denied");
        var allowedId = allowed.GetProperty("id").GetString()!;
        var deniedId = denied.GetProperty("id").GetString()!;
        var allowedResponse = await admin.PostAsJsonAsync($"/api/projects/{allowedId}/endpoints", new { name = "needle allowed", method = "GET", path = "/allowed" });
        var allowedEndpoint = await allowedResponse.Content.ReadFromJsonAsync<JsonElement>();
        var deniedResponse = await admin.PostAsJsonAsync($"/api/projects/{deniedId}/endpoints", new { name = "needle denied", method = "GET", path = "/denied" });
        var deniedEndpoint = await deniedResponse.Content.ReadFromJsonAsync<JsonElement>();
        var allowedEndpointId = allowedEndpoint.GetProperty("id").GetString();
        var deniedEndpointId = deniedEndpoint.GetProperty("id").GetString();
        var record = await CreateUser(admin, "limited", [allowedId]);
        var (limited, _, _) = await Login(app, "limited", "test-password");
        await InitializeMcp(limited);
        var toolNames = (await Rpc(limited, "tools/list", new { })).GetProperty("tools")
            .EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToHashSet();
        Assert.Subset(toolNames, new HashSet<string?>
        {
            "list_projects", "list_endpoints", "search_endpoints", "get_endpoint", "get_project_doc",
            "parse_curl", "create_endpoint", "update_endpoint", "delete_endpoint", "sync_endpoints", "list_endpoint_revisions",
        });
        Assert.Equal("allowed", Assert.Single((await Tool(limited, "list_projects", new { })).EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal(allowedEndpointId, (await Tool(limited, "get_endpoint", new { id = allowedEndpointId })).GetProperty("endpoint").GetProperty("id").GetString());
        var search = await Tool(limited, "search_endpoints", new { keyword = "needle", limit = 1 });
        Assert.Equal(1, search.GetProperty("total").GetInt32());
        Assert.Equal(allowedEndpointId, search.GetProperty("items")[0].GetProperty("id").GetString());
        foreach (var (name, args) in new (string, object)[]
        {
            ("list_endpoints", new { projectKey = "denied" }),
            ("search_endpoints", new { keyword = "needle", projectKey = "denied" }),
            ("get_endpoint", new { id = deniedEndpointId }),
            ("get_endpoint", new { projectKey = "denied", method = "GET", path = "/denied" }),
            ("get_project_doc", new { projectKey = "denied" }),
            ("get_project_doc", new { endpointId = deniedEndpointId }),
            ("create_endpoint", new { projectKey = "denied", endpoint = new { name = "x", method = "GET", path = "/x" } }),
            ("update_endpoint", new { endpoint = deniedEndpoint }),
            ("delete_endpoint", new { id = deniedEndpointId, confirm = true }),
        })
        {
            var error = await Tool(limited, name, args);
            Assert.Contains("无权", error.GetProperty("error").GetString());
        }
        foreach (var (name, args) in new (string, object)[]
        {
            ("create_endpoint", new { projectKey = "allowed", endpoint = new { name = "x", method = "GET", path = "/x" } }),
            ("update_endpoint", new { endpoint = allowedEndpoint }),
            ("delete_endpoint", new { id = allowedEndpointId, confirm = true }),
        })
        {
            var error = await Tool(limited, name, args);
            Assert.Contains("接口编辑权限", error.GetProperty("error").GetString());
        }
        await InitializeMcp(admin);
        Assert.Equal(2, (await Tool(admin, "list_projects", new { })).GetArrayLength());
        Assert.Equal(deniedEndpointId, (await Tool(admin, "get_endpoint", new { id = deniedEndpointId })).GetProperty("endpoint").GetProperty("id").GetString());
        // An already initialized MCP session must stop working after an administrator revokes access.
        var userId = record.GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/users/{userId}", new { username = "limited", role = "user", enabled = true, projectIds = Array.Empty<string>() })).StatusCode);
        using var rejected = await limited.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 8, method = "tools/list", @params = new { } });
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }
}
