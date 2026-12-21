using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PostClient.Api.Tests;

public sealed partial class AuthTests
{
    [Fact]
    public async Task ProjectEnvironmentsSelectDocumentationWithoutChangingTheLegacyDefault()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        const string defaultUrl = "https://default.example.test";
        const string qaUrl = "https://qa.example.test/gateway";
        var created = await admin.PostAsJsonAsync("/api/projects", new
        {
            key = "environments", name = "Environments", baseUrl = defaultUrl,
            environments = new[] { new { name = " 测试 ", baseUrl = qaUrl + "/" } },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await created.Content.ReadFromJsonAsync<JsonElement>();
        var projectId = project.GetProperty("id").GetString();
        var projectPath = $"/api/projects/{projectId}";
        var updated = await admin.PutAsJsonAsync(projectPath, new
        {
            key = "environments", name = "Renamed", baseUrl = defaultUrl,
            environments = new[] { new { name = "测试", baseUrl = qaUrl }, new { name = "Staging", baseUrl = "https://stage.example.test" } },
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var legacyUpdate = await admin.PutAsJsonAsync(projectPath, new { key = "environments", name = "Legacy update", baseUrl = defaultUrl });
        Assert.Equal(HttpStatusCode.OK, legacyUpdate.StatusCode);
        var persisted = await admin.GetFromJsonAsync<JsonElement>(projectPath);
        Assert.Equal(2, persisted.GetProperty("environments").GetArrayLength());
        Assert.Equal(qaUrl, persisted.GetProperty("environments")[0].GetProperty("baseUrl").GetString());

        var endpointResponse = await admin.PostAsJsonAsync(projectPath + "/endpoints", new { name = "查库存", method = "GET", path = "/inventory" });
        Assert.Equal(HttpStatusCode.Created, endpointResponse.StatusCode);
        var endpointId = (await endpointResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var endpointPath = $"/api/endpoints/{endpointId}";
        var environment = Uri.EscapeDataString("测试");
        Assert.Contains(defaultUrl + "/inventory", await admin.GetStringAsync(projectPath + "/doc"));
        foreach (var path in new[] { projectPath + "/doc", projectPath + "/export", endpointPath + "/doc", endpointPath + "/curl" })
        {
            var content = await admin.GetStringAsync(path + "?environment=" + environment);
            Assert.Contains(qaUrl + "/inventory", content);
            Assert.DoesNotContain(defaultUrl, content);
        }
        using var zip = new ZipArchive(new MemoryStream(await admin.GetByteArrayAsync(projectPath + $"/export?format=zip&environment={environment}")));
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            var content = await reader.ReadToEndAsync();
            Assert.Contains(qaUrl, content);
            Assert.DoesNotContain(defaultUrl, content);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(endpointPath + "/curl?environment=missing")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(projectPath, new
        {
            key = "environments", name = "Duplicate",
            environments = new[] { new { name = "STAGING", baseUrl = qaUrl }, new { name = "staging", baseUrl = defaultUrl } },
        })).StatusCode);
        await InitializeMcp(admin);
        var projects = await Tool(admin, "list_projects", new { });
        Assert.Equal(2, Assert.Single(projects.EnumerateArray()).GetProperty("environments").GetArrayLength());
        var mcpDoc = await Rpc(admin, "tools/call", new { name = "get_project_doc", arguments = new { endpointId, environment = "测试" } });
        Assert.Contains(qaUrl + "/inventory", mcpDoc.GetProperty("content")[0].GetProperty("text").GetString());

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(projectPath, new { key = "environments", name = "Clear", baseUrl = defaultUrl, environments = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(projectPath + "/doc?environment=" + environment)).StatusCode);
    }
}
