using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PostClient.Api.Tests;

public sealed partial class AuthTests
{
    [Fact]
    public async Task DocumentPermissionIsIndependentAndVersionConflictsAreReported()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "documents");
        var projectId = project.GetProperty("id").GetString()!;

        var noDocumentUser = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "endpoint-reader", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = Array.Empty<string>(), editableDocumentProjectIds = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, noDocumentUser.StatusCode);
        using var noDocumentClient = (await Login(app, "endpoint-reader", "test-password")).Client;
        Assert.Equal(HttpStatusCode.Forbidden, (await noDocumentClient.GetAsync($"/api/projects/{projectId}/documents")).StatusCode);

        var documentUser = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "document-editor", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = new[] { projectId }, editableDocumentProjectIds = new[] { projectId },
        });
        Assert.Equal(HttpStatusCode.Created, documentUser.StatusCode);
        using var editor = (await Login(app, "document-editor", "test-password")).Client;
        var created = await editor.PostAsJsonAsync($"/api/projects/{projectId}/documents", new
        {
            title = "需求说明", documentType = "requirement", content = "# 初始内容", tags = new[] { "销量" }, changeNote = "新增初始需求说明",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = await created.Content.ReadFromJsonAsync<JsonElement>();
        var documentId = document.GetProperty("id").GetString()!;
        Assert.Equal(1, document.GetProperty("version").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync($"/api/documents/{documentId}")).StatusCode);

        var conflict = await editor.PutAsJsonAsync($"/api/documents/{documentId}", new
        {
            title = "并发修改", documentType = "requirement", content = "# 新内容", tags = new[] { "销量" }, version = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, conflict.StatusCode);
        var update = await editor.PutAsJsonAsync($"/api/documents/{documentId}", new
        {
            title = "并发修改", documentType = "requirement", content = "# 新内容", tags = new[] { "销量" }, version = 1,
            changeNote = "补充正文说明",
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var revisions = await editor.GetFromJsonAsync<JsonElement[]>($"/api/documents/{documentId}/revisions");
        Assert.Equal(2, revisions!.Length);
        Assert.Equal("补充正文说明", revisions[0].GetProperty("changeNote").GetString());
    }
    [Fact]
    public async Task DocumentMcpToolsUseDocumentPermissionAndExposeRevisionNotes()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "mcp-documents");
        var projectId = project.GetProperty("id").GetString()!;
        var userResponse = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "mcp-document-editor", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = new[] { projectId }, editableDocumentProjectIds = new[] { projectId },
        });
        Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);
        using var client = (await Login(app, "mcp-document-editor", "test-password")).Client;
        await InitializeMcp(client);
        var created = await Tool(client, "create_project_document", new
        {
            projectKey = "mcp-documents", title = "运维说明", documentType = "operations", content = "# 发布步骤", tags = new[] { "发布" }, changeNote = "新增发布步骤",
        });
        var document = created.GetProperty("document");
        var id = document.GetProperty("id").GetString()!;
        var listed = await Tool(client, "list_project_documents", new { projectKey = "mcp-documents" });
        Assert.Equal(id, listed.GetProperty("items")[0].GetProperty("id").GetString());
        var revisions = await Tool(client, "list_project_document_revisions", new { id });
        Assert.Equal("新增发布步骤", revisions.GetProperty("revisions")[0].GetProperty("changeNote").GetString());

        var noAccessResponse = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "mcp-document-outsider", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = Array.Empty<string>(), editableDocumentProjectIds = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, noAccessResponse.StatusCode);
        using var outsider = (await Login(app, "mcp-document-outsider", "test-password")).Client;
        await InitializeMcp(outsider);
        Assert.Contains("查看权限", (await Tool(outsider, "get_project_document", new { id })).GetProperty("error").GetString());
    }

    [Fact]
    public async Task LocalFileMetadataUsesDocumentPermissionAndSharedTagsWithoutUploadingContent()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "local-files");
        var projectId = project.GetProperty("id").GetString()!;
        var path = $"/api/projects/{projectId}/local-files";
        var created = await admin.PostAsJsonAsync(path, new
        {
            name = "设计文档", fileName = "设计文档.docx",
            mimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            extension = "docx", size = 12345, modifiedAt = "2026-12-25T00:00:00Z", tags = new[] { "本地资料" },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var file = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = file.GetProperty("id").GetString()!;
        Assert.Equal("设计文档.docx", file.GetProperty("fileName").GetString());
        Assert.False(file.TryGetProperty("content", out _));
        Assert.False(file.TryGetProperty("path", out _));

        var listed = await admin.GetFromJsonAsync<JsonElement>(path + "?tags=%E6%9C%AC%E5%9C%B0%E8%B5%84%E6%96%99");
        Assert.Equal(1, listed.GetProperty("total").GetInt32());
        var tags = await admin.GetFromJsonAsync<string[]>($"/api/projects/{projectId}/tags");
        Assert.Contains("本地资料", tags!);

        var outsiderResponse = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "local-file-outsider", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = Array.Empty<string>(), editableDocumentProjectIds = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, outsiderResponse.StatusCode);
        using var outsider = (await Login(app, "local-file-outsider", "test-password")).Client;
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/local-files/{id}")).StatusCode);
    }

    [Fact]
    public async Task ProjectTagsMergeEndpointAndDocumentTagsWithoutServerError()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "shared-tags");
        var projectId = project.GetProperty("id").GetString()!;
        var projectPath = $"/api/projects/{projectId}";

        var endpoint = await admin.PostAsJsonAsync($"{projectPath}/endpoints", new
        {
            name = "标签接口", method = "GET", path = "/tags", tag = "接口分组",
            tags = new[] { "共享", "接口标签" },
        });
        Assert.Equal(HttpStatusCode.Created, endpoint.StatusCode);

        var document = await admin.PostAsJsonAsync($"{projectPath}/documents", new
        {
            title = "标签文档", documentType = "reference", content = "# 标签",
            tags = new[] { "共享", "文档标签" },
        });
        Assert.Equal(HttpStatusCode.Created, document.StatusCode);

        var response = await admin.GetAsync($"{projectPath}/tags");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var tags = await response.Content.ReadFromJsonAsync<string[]>();
        Assert.Equal(new[] { "共享", "接口标签", "文档标签" }, tags);
    }

    [Fact]
    public async Task DocumentListFiltersByTypeAndTagWithoutServerError()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "document-filter");
        var projectId = project.GetProperty("id").GetString()!;
        var projectPath = $"/api/projects/{projectId}";

        var matching = await admin.PostAsJsonAsync($"{projectPath}/documents", new
        {
            title = "拜访八步骤", documentType = "requirement", content = "# 需求",
            tags = new[] { "拜访八步骤", "销售" },
        });
        Assert.Equal(HttpStatusCode.Created, matching.StatusCode);
        var excluded = await admin.PostAsJsonAsync($"{projectPath}/documents", new
        {
            title = "拜访八步骤运维", documentType = "operations", content = "# 运维",
            tags = new[] { "拜访八步骤" },
        });
        Assert.Equal(HttpStatusCode.Created, excluded.StatusCode);

        var response = await admin.GetAsync($"{projectPath}/documents?documentType=requirement&tags={Uri.EscapeDataString("拜访八步骤")}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("total").GetInt32());
        Assert.Equal("拜访八步骤", result.GetProperty("items")[0].GetProperty("title").GetString());
    }


    [Fact]
    public async Task GetProjectDocumentSupportsSectionKeywordAndCharacterLimit()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "document-sections");
        var projectId = project.GetProperty("id").GetString()!;
        var userResponse = await admin.PostAsJsonAsync("/api/users", new
        {
            username = "section-reader", password = "test-password", role = "user", enabled = true,
            projectIds = new[] { projectId }, editableProjectIds = Array.Empty<string>(),
            documentProjectIds = new[] { projectId }, editableDocumentProjectIds = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);
        using var client = (await Login(app, "section-reader", "test-password")).Client;
        await InitializeMcp(admin);
        var created = await Tool(admin, "create_project_document", new
        {
            projectKey = "document-sections", title = "接口设计", documentType = "reference",
            content = "# 总览\n\n摘要\n\n## 6. 冲预付申请主表\n\nDistributorCode 是经销商编码。\n\n### 字段\n\ninvoiceId 是发票 ID。\n\n## 7. 其他\n\n其他内容。"
        });
        await InitializeMcp(client);
        var id = created.GetProperty("document").GetProperty("id").GetString()!;
        var section = await Tool(client, "get_project_document", new { id, section = "6. 冲预付申请主表", includeMetadata = true });
        Assert.True(section.TryGetProperty("document", out _), section.GetRawText());
        var sectionContent = section.GetProperty("document").GetProperty("content").GetString()!;
        Assert.Contains("DistributorCode", sectionContent);
        Assert.DoesNotContain("## 7. 其他", sectionContent);
        Assert.Equal("## 6. 冲预付申请主表", section.GetProperty("metadata").GetProperty("matchedSection").GetString());

        var keyword = await Tool(client, "get_project_document", new { id, keyword = "invoiceId", maxChars = 10 });
        Assert.True(keyword.GetProperty("truncated").GetBoolean());
        Assert.True(keyword.GetProperty("document").GetProperty("content").GetString()!.Length <= 10);
    }

    [Fact]
    public async Task DocumentMetadataOnlyChangesDoNotCreateNewVersion()
    {
        using var app = new AuthApp();
        using var admin = (await Login(app)).Client;
        var project = await CreateProject(admin, "document-metadata-version");
        var projectId = project.GetProperty("id").GetString()!;
        var createResponse = await admin.PostAsJsonAsync($"/api/projects/{projectId}/documents", new
        {
            title = "原标题", documentType = "reference", content = "# 正文",
            tags = new[] { "原标签" }, isPinned = false,
        });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetString()!;

        var metadataUpdate = await admin.PutAsJsonAsync($"/api/documents/{id}", new
        {
            title = "新标题", documentType = "reference", content = "# 正文",
            tags = new[] { "新标签" }, isPinned = true, version = 1,
        });
        Assert.Equal(HttpStatusCode.OK, metadataUpdate.StatusCode);
        var metadataResult = await metadataUpdate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, metadataResult.GetProperty("version").GetInt32());
        var metadataHistory = await admin.GetFromJsonAsync<JsonElement[]>($"/api/documents/{id}/revisions");
        Assert.Single(metadataHistory!);

        var contentUpdate = await admin.PutAsJsonAsync($"/api/documents/{id}", new
        {
            title = "新标题", documentType = "reference", content = "# 正文已修改",
            tags = new[] { "新标签" }, isPinned = true, version = 1,
        });
        Assert.Equal(HttpStatusCode.OK, contentUpdate.StatusCode);
        var contentResult = await contentUpdate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, contentResult.GetProperty("version").GetInt32());
        var contentHistory = await admin.GetFromJsonAsync<JsonElement[]>($"/api/documents/{id}/revisions");
        Assert.Equal(new[] { 2, 1 }, contentHistory!.Select(item => item.GetProperty("version").GetInt32()));
    }
}