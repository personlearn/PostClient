using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PostClient.Data;

namespace PostClient.Api.Tests;

public sealed partial class AuthTests
{
    [Fact]
    public async Task ProjectVariablesAreScopedEncryptedAndOnlyResolvedForDebugging()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var payload = new { key = "variables", name = "Variables", environments = new[] { new { name = "QA", baseUrl = "https://qa.example.test" } } };
        var created = await admin.PostAsJsonAsync("/api/projects", payload);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await created.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = project.GetProperty("id").GetString()!;
        var projectPath = $"/api/projects/{projectId}";
        var variables = projectPath + "/variables";
        const string commonToken = "fixture-common-token-value";
        const string namedToken = "fixture-environment-token-value";
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(variables + "/token", new { value = commonToken })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(variables + "/token?environment=QA", new { value = namedToken })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(variables + "/user", new { value = "shared-user" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(variables + "/123", new { value = "invalid" })).StatusCode);
        using (var db = app.Services.GetRequiredService<Database>().CreateDbContext())
        {
            var stored = db.ProjectVariables.Where(v => v.ProjectId == projectId).ToArray();
            Assert.Equal(3, stored.Length);
            foreach (var entry in stored) AssertNoCredentials(entry.ProtectedValue);
        }

        var definitions = await admin.GetFromJsonAsync<JsonElement>(variables + "?environment=QA");
        AssertNoCredentials(definitions.GetRawText());
        Assert.Equal("token", definitions[0].GetProperty("name").GetString());
        Assert.False(definitions[0].GetProperty("inherited").GetBoolean());
        Assert.True(definitions[1].GetProperty("inherited").GetBoolean());
        await CreateUser(admin, "viewer", [projectId]);
        await CreateUser(admin, "outsider", []);
        using var viewer = (await Login(app, "viewer", "test-password")).Client;
        using var outsider = (await Login(app, "outsider", "test-password")).Client;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(variables + "/token", new { value = "blocked" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(variables)).StatusCode);
        var selection = new { environment = "qa", names = new[] { "token" } };
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(variables + "/resolve", selection)).StatusCode);
        var selected = await viewer.PostAsJsonAsync(variables + "/resolve", selection);
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        Assert.True(selected.Headers.CacheControl?.NoStore);
        var resolved = await selected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(namedToken, resolved.GetProperty("token").GetString());
        Assert.Single(resolved.EnumerateObject());
        Assert.Equal(HttpStatusCode.BadRequest, (await viewer.PostAsJsonAsync(variables + "/resolve", new { names = new[] { "unknown" } })).StatusCode);

        var endpoint = await admin.PostAsJsonAsync(projectPath + "/endpoints", new
        {
            name = "Sample", method = "GET", path = "/inventory",
            request = new { auth = new { type = "bearer", token = "{token}" }, headers = new[] { new { name = "X-Api-Key", example = "{token}" } } },
        });
        Assert.Equal(HttpStatusCode.Created, endpoint.StatusCode);
        var id = (await endpoint.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var endpointPath = $"/api/endpoints/{id}";
        foreach (var route in new[] { projectPath, projectPath + "/doc?mask=true", endpointPath, endpointPath + "/curl?mask=true", projectPath + "/export?format=jsonl" })
        {
            var content = await viewer.GetStringAsync(route);
            AssertNoCredentials(content);
            if (route != projectPath) Assert.Contains("{token}", content);
        }
        using var zip = new ZipArchive(new MemoryStream(await viewer.GetByteArrayAsync(projectPath + "/export?format=zip&mask=true")));
        var document = Assert.Single(zip.Entries, entry => entry.Name != "index.md");
        using (var reader = new StreamReader(document.Open()))
        {
            var markdown = await reader.ReadToEndAsync();
            Assert.Contains("Bearer {token}", markdown);
            AssertNoCredentials(markdown);
        }
        await InitializeMcp(viewer);
        var tool = await Tool(viewer, "get_endpoint", new { id, maskSecrets = true });
        Assert.Contains("{token}", tool.GetRawText());
        AssertNoCredentials(tool.GetRawText());

        var scopeId = project.GetProperty("environments")[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(projectPath, new
        {
            payload.key, payload.name, environments = new[] { new { id = scopeId, name = "Staging", baseUrl = "https://stage.example.test" } },
        })).StatusCode);
        var afterRename = await viewer.PostAsJsonAsync(variables + "/resolve", new { environment = "Staging", selection.names });
        Assert.Equal(namedToken, (await afterRename.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(variables + "/token?environment=Staging")).StatusCode);
        var fallback = await viewer.PostAsJsonAsync(variables + "/resolve", new { environment = "Staging", selection.names });
        Assert.Equal(commonToken, (await fallback.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(variables + "/token?environment=Staging", new { value = namedToken })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(projectPath, new { payload.key, payload.name, environments = Array.Empty<object>() })).StatusCode);
        using var dbAfterRemoval = app.Services.GetRequiredService<Database>().CreateDbContext();
        Assert.DoesNotContain(dbAfterRemoval.ProjectVariables.Where(v => v.ProjectId == projectId), v => v.EnvironmentId == scopeId);

        void AssertNoCredentials(string text)
        {
            Assert.DoesNotContain(commonToken, text);
            Assert.DoesNotContain(namedToken, text);
            Assert.DoesNotContain("shared-user", text);
        }
    }
}
