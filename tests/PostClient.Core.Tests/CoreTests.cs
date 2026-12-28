using System.Text.Json.Nodes;
using PostClient.Core;
using PostClient.Core.Curl;
using PostClient.Core.Markdown;
using PostClient.Core.Schema;

namespace PostClient.Core.Tests;

public class CurlParserTests
{
    [Fact]
    public void ChromeStyle_PostJson_MultiLine()
    {
        var curl = """
            curl 'https://api.example.com/api/v1/users?page=1&keyword=hello%20world' \
              -H 'accept: application/json' \
              -H 'content-type: application/json' \
              --data-raw '{"username":"demo","profile":{"age":18},"tags":["a"]}'
            """;

        var r = CurlParser.Parse(curl);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("POST", r.Method);
        Assert.Equal("/api/v1/users", r.Path);
        Assert.Equal(2, r.Request.QueryParams.Count);
        Assert.Equal("page", r.Request.QueryParams[0].Name);
        Assert.Equal("1", r.Request.QueryParams[0].Example);
        Assert.Equal("keyword", r.Request.QueryParams[1].Name);
        Assert.Equal("hello world", r.Request.QueryParams[1].Example);
        Assert.Equal(2, r.Request.Headers.Count);
        Assert.Equal("accept", r.Request.Headers[0].Name);

        var body = r.Request.Body;
        Assert.Equal("json", body.Type);
        Assert.Equal("application/json", body.ContentType);
        var schema = (JsonObject)body.Schema!;
        var props = (JsonObject)schema["properties"]!;
        Assert.Equal("string", props["username"]!["type"]!.GetValue<string>());
        Assert.Equal("integer", props["profile"]!["properties"]!["age"]!["type"]!.GetValue<string>());
        Assert.Equal("array", props["tags"]!["type"]!.GetValue<string>());
        Assert.Equal("string", props["tags"]!["items"]!["type"]!.GetValue<string>());
        Assert.Single(r.Responses);
        Assert.Equal(200, r.Responses[0].Status);
    }

    [Fact]
    public void DoubleQuoted_WithEscapedQuotes_PutJson()
    {
        var curl = "curl -X PUT \"https://example.com/api/items/42\" -H \"Authorization: Bearer abc\" -H \"Content-Type: application/json\" -d \"{\\\"name\\\":\\\"widget\\\",\\\"price\\\":9.5}\"";

        var r = CurlParser.Parse(curl);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("PUT", r.Method);
        Assert.Equal("/api/items/42", r.Path);
        Assert.Equal("Authorization", r.Request.Headers[0].Name);
        Assert.Equal("Bearer abc", r.Request.Headers[0].Example);
        Assert.Equal("json", r.Request.Body.Type);
        var props = (JsonObject)r.Request.Body.Schema!["properties"]!;
        Assert.Equal("string", props["name"]!["type"]!.GetValue<string>());
        Assert.Equal("number", props["price"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void JsonFlag_InfersPostAndJsonContentType()
    {
        var r = CurlParser.Parse("curl --json '{\"a\":1}' https://example.com/x");

        Assert.True(r.Ok);
        Assert.Equal("POST", r.Method);
        Assert.Equal("/x", r.Path);
        Assert.Equal("json", r.Request.Body.Type);
        Assert.Equal("application/json", r.Request.Body.ContentType);
        Assert.NotNull(r.Request.Body.Example);
    }

    [Fact]
    public void GetMode_MovesDataIntoQuery()
    {
        var r = CurlParser.Parse("curl -G https://example.com/search -d 'q=hello+world' -d 'lang=zh'");

        Assert.True(r.Ok);
        Assert.Equal("GET", r.Method);
        Assert.Equal("none", r.Request.Body.Type);
        Assert.Equal(2, r.Request.QueryParams.Count);
        Assert.Equal("q", r.Request.QueryParams[0].Name);
        Assert.Equal("hello world", r.Request.QueryParams[0].Example);
        Assert.Equal("lang", r.Request.QueryParams[1].Name);
        Assert.Equal("zh", r.Request.QueryParams[1].Example);
    }

    [Fact]
    public void DebugRequestPreservesEscapedUrlAndOriginalBody()
    {
        const string command = """curl --json '{"id": 9007199254740993}' 'https://example.com/orders%2Fopen?q=hi%20there#section'""";
        var debug = CurlParser.Parse(command, includeRequest: true);
        Assert.Equal("https://example.com/orders%2Fopen?q=hi%20there", debug.Url);
        Assert.Equal("""{"id": 9007199254740993}""", debug.RawBody);

        var get = CurlParser.Parse("curl -G 'https://example.com/search?q=a%20b' --data-urlencode 'x=c d'", includeRequest: true);
        Assert.Equal("https://example.com/search?q=a%20b&x=c%20d", get.Url);
        Assert.Null(get.RawBody);

        var legacy = CurlParser.Parse(command);
        Assert.Equal("/orders/open", legacy.Path);
        Assert.Null(legacy.Url);
        Assert.Null(legacy.RawBody);
    }

    [Fact]
    public void Form_MultipartWithFile()
    {
        var r = CurlParser.Parse("curl https://example.com/upload -F 'name=test' -F 'file=@C:\\tmp\\a.png;type=image/png'");

        Assert.True(r.Ok);
        Assert.Equal("POST", r.Method);
        Assert.Equal("multipart", r.Request.Body.Type);
        Assert.Equal(2, r.Request.Body.Fields!.Count);
        Assert.Equal("name", r.Request.Body.Fields[0].Name);
        Assert.Equal("test", r.Request.Body.Fields[0].Example);
        Assert.Equal("string", r.Request.Body.Fields[0].Type);
        Assert.Equal("file", r.Request.Body.Fields[1].Name);
        Assert.Equal("file", r.Request.Body.Fields[1].Type);
        Assert.Equal("C:\\tmp\\a.png", r.Request.Body.Fields[1].Example);
    }

    [Fact]
    public void DefaultData_UrlEncoded()
    {
        var r = CurlParser.Parse("curl https://example.com/login -d 'user=admin&pass=p%401'");

        Assert.True(r.Ok);
        Assert.Equal("POST", r.Method);
        Assert.Equal("urlencoded", r.Request.Body.Type);
        Assert.Equal(2, r.Request.Body.Fields!.Count);
        Assert.Equal("user", r.Request.Body.Fields[0].Name);
        Assert.Equal("admin", r.Request.Body.Fields[0].Example);
        Assert.Equal("pass", r.Request.Body.Fields[1].Name);
        Assert.Equal("p@1", r.Request.Body.Fields[1].Example);
    }

    [Fact]
    public void BasicAuth_And_Cookie()
    {
        var r = CurlParser.Parse("curl -u alice:secret -b 'sid=123; theme=dark' https://example.com/me");

        Assert.True(r.Ok);
        Assert.Equal("GET", r.Method);
        Assert.Equal("basic", r.Request.Auth.Type);
        Assert.Equal("alice", r.Request.Auth.Username);
        Assert.Equal("secret", r.Request.Auth.Password);
        var cookie = Assert.Single(r.Request.Headers, h => h.Name == "Cookie");
        Assert.Equal("sid=123; theme=dark", cookie.Example);
    }

    [Fact]
    public void WindowsCmd_CaretContinuation()
    {
        var curl = "curl ^\"https://example.com/api/test^\" ^\r\n  -H ^\"Content-Type: application/json^\" ^\r\n  -d ^\"{\\\"x\\\":1}^\"";

        var r = CurlParser.Parse(curl);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("POST", r.Method);
        Assert.Equal("/api/test", r.Path);
        Assert.Equal("Content-Type", r.Request.Headers[0].Name);
        Assert.Equal("json", r.Request.Body.Type);
        Assert.Single(((JsonObject)r.Request.Body.Schema!["properties"]!).ToArray());
    }

    [Fact]
    public void AnsiCQuoting()
    {
        var r = CurlParser.Parse(@"curl https://example.com/x -H $'X-Title: it\'s ok\\done'");

        Assert.True(r.Ok, r.Error);
        var header = Assert.Single(r.Request.Headers);
        Assert.Equal("X-Title", header.Name);
        Assert.Equal("it's ok\\done", header.Example);
    }

    [Fact]
    public void InvalidCommand_ReturnsError()
    {
        var r = CurlParser.Parse("wget https://example.com");
        Assert.False(r.Ok);
        Assert.Contains("cURL", r.Error);

        var empty = CurlParser.Parse("   ");
        Assert.False(empty.Ok);
    }

    [Fact]
    public void HeadFlag_NoData_HeadMethod()
    {
        var r = CurlParser.Parse("curl -I https://example.com");
        Assert.True(r.Ok);
        Assert.Equal("HEAD", r.Method);
    }

    [Fact]
    public void JsonLikeBodyWithoutContentType_DecodedAsJsonWithWarning()
    {
        var r = CurlParser.Parse("curl https://example.com/x -d '{\"a\":1}'");
        Assert.True(r.Ok);
        Assert.Equal("json", r.Request.Body.Type);
        Assert.Contains(r.Warnings, w => w.Contains("Content-Type"));
    }

    [Fact]
    public void PathTemplate_ExtractsPathParams()
    {
        var r = CurlParser.Parse("curl -X GET 'https://example.com/users/{id}/posts?limit=10'");
        Assert.True(r.Ok, r.Error);
        Assert.Equal("/users/{id}/posts", r.Path);
        var pp = Assert.Single(r.Request.PathParams);
        Assert.Equal("id", pp.Name);
        Assert.True(pp.Required);
        Assert.Single(r.Request.QueryParams);
    }

    [Fact]
    public void DataUrlencode_EncodesValue()
    {
        var r = CurlParser.Parse("curl https://example.com/x -d 'msg=hello world' --data-urlencode 'note=a&b'");
        Assert.True(r.Ok);
        Assert.Equal("urlencoded", r.Request.Body.Type);
        Assert.Equal(2, r.Request.Body.Fields!.Count);
        Assert.Equal("hello world", r.Request.Body.Fields[0].Example);
        Assert.Equal("a&b", r.Request.Body.Fields[1].Example);
    }

    [Fact]
    public void AttachedShortOptions_And_UnknownIgnored()
    {
        var r = CurlParser.Parse("curl -XPOST https://example.com/x -H'Accept: */*' --foo bar");
        Assert.True(r.Ok);
        Assert.Equal("POST", r.Method);
        Assert.Equal("Accept", r.Request.Headers[0].Name);
        Assert.Contains(r.Warnings, w => w.Contains("--foo"));
    }

    [Fact]
    public void QuotedPathWithSpaces_AndUrlFlag()
    {
        var r = CurlParser.Parse("curl --url \"https://example.com/search\" --request DELETE --data-raw 'raw text' -H 'Content-Type: text/plain'");
        Assert.True(r.Ok);
        Assert.Equal("DELETE", r.Method);
        Assert.Equal("raw", r.Request.Body.Type);
        Assert.Equal("raw text", r.Request.Body.RawText);
    }
}

public class SchemaTests
{
    [Fact]
    public void Infer_ProducesNestedSchema()
    {
        var node = JsonNode.Parse("""{"id":1,"score":9.5,"ok":true,"createdAt":"2026-01-02T03:04:05Z","day":"2026-01-02","tags":["a","b"],"items":[{"sku":"x","qty":2}],"nullable":null}""");
        var schema = SchemaInferer.Infer(node);
        var props = (JsonObject)schema["properties"]!;

        Assert.Equal("integer", props["id"]!["type"]!.GetValue<string>());
        Assert.Equal("number", props["score"]!["type"]!.GetValue<string>());
        Assert.Equal("boolean", props["ok"]!["type"]!.GetValue<string>());
        Assert.Equal("date-time", props["createdAt"]!["format"]!.GetValue<string>());
        Assert.Equal("date", props["day"]!["format"]!.GetValue<string>());
        Assert.Equal("string", props["tags"]!["items"]!["type"]!.GetValue<string>());
        Assert.Equal("object", props["items"]!["items"]!["type"]!.GetValue<string>());
        Assert.Equal("string", props["items"]!["items"]!["properties"]!["sku"]!["type"]!.GetValue<string>());
        Assert.Equal("null", props["nullable"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void Infer_ArrayOfObjects_MergesProperties()
    {
        var node = JsonNode.Parse("""[{"a":1},{"b":"x"}]""");
        var schema = SchemaInferer.Infer(node);
        var props = (JsonObject)schema["items"]!["properties"]!;
        Assert.True(props.ContainsKey("a"));
        Assert.True(props.ContainsKey("b"));
    }

    [Fact]
    public void Flatten_ProducesExpectedRows()
    {
        var schema = JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "user": { "type": "object", "properties": { "id": { "type": "integer", "description": "用户ID" } } },
            "items": { "type": "array", "items": { "type": "object", "properties": { "sku": { "type": "string" } } } },
            "note": { "type": ["string", "null"] },
            "status": { "type": "string", "enum": ["a", "b"] }
          },
          "required": ["user"]
        }
        """);

        var fields = SchemaFlattener.Flatten(schema);
        Assert.Equal(["user", "user.id", "items", "items[].sku", "note", "status"], fields.Select(f => f.Name).ToArray());
        Assert.True(fields[0].Required);
        Assert.False(fields[1].Required);
        Assert.Equal("integer", fields[1].Type);
        Assert.Equal("用户ID", fields[1].Description);
        Assert.Equal("array<object>", fields[2].Type);
        Assert.Equal("string", fields[3].Type);
        Assert.Equal("string?", fields[4].Type);
        Assert.Equal("a / b", fields[5].Enum);
    }
}

public class MarkdownTests
{
    private static EndpointDetail SampleEndpoint() => JsonDefaults.Deserialize<EndpointDetail>("""
    {
      "name": "用户登录",
      "method": "POST",
      "path": "/api/v1/login",
      "tag": "用户管理",
      "summary": "账号密码登录",
      "status": "active",
      "request": {
        "headers": [
          { "name": "Content-Type", "example": "application/json" },
          { "name": "Authorization", "example": "Bearer secret-token" }
        ],
        "queryParams": [ { "name": "debug", "type": "boolean", "required": false, "example": "true", "description": "调试模式" } ],
        "body": {
          "type": "json",
          "contentType": "application/json",
          "schema": { "type": "object", "properties": { "username": { "type": "string", "description": "用户名" } }, "required": ["username"] },
          "example": { "username": "demo" }
        },
        "auth": { "type": "none" }
      },
      "responses": [
        { "status": 200, "description": "成功", "schema": { "type": "object", "properties": { "token": { "type": "string" } } }, "example": { "token": "abc" } },
        { "status": 401, "description": "账号或密码错误" }
      ]
    }
    """)!;

    [Fact]
    public void EndpointMarkdown_ContainsKeySections()
    {
        var project = new Project { Key = "demo", Name = "示例项目", BaseUrl = "https://api.example.com" };
        var md = MarkdownExporter.Endpoint(project, SampleEndpoint());

        Assert.Contains("## 用户登录", md);
        Assert.Contains("`POST` `/api/v1/login`", md);
        Assert.Contains("> 分组：用户管理", md);
        Assert.Contains("### 请求头", md);
        Assert.Contains("| Authorization | 否 | Bearer secret-token | — |", md);
        Assert.Contains("### Query 参数", md);
        Assert.Contains("| debug | boolean | 否 | true | 调试模式 |", md);
        Assert.Contains("### 请求体", md);
        Assert.Contains("| username | string | 是 | 用户名 |", md);
        Assert.Contains("\"username\": \"demo\"", md);
        Assert.Contains("### 响应", md);
        Assert.Contains("#### 200 成功", md);
        Assert.Contains("#### 401 账号或密码错误", md);
        Assert.Contains("### cURL 示例", md);
        Assert.Contains("curl -X POST 'https://api.example.com/api/v1/login?debug=true'", md);
        Assert.Contains("-H 'Authorization: Bearer secret-token'", md);
    }

    [Fact]
    public void EndpointMarkdown_GeneratesResponseFieldsFromSchema()
    {
        var endpoint = new EndpointDetail
        {
            Name = "发票查询", Method = "GET", Path = "/invoices",
            Responses = [new ResponseDef
            {
                Status = 200, Description = "成功",
                Schema = JsonNode.Parse("""{"type":"object","properties":{"code":{"type":"integer","description":"业务响应码"},"data":{"type":"object","properties":{"invoiceId":{"type":"integer","description":"发票主表 ID"}}}},"required":["code"]}"""),
                Example = JsonNode.Parse("""{"code":200,"data":{"invoiceId":2001}}""")
            }]
        };
        var markdown = MarkdownExporter.Endpoint(null, endpoint);
        Assert.Contains("| code | integer | 是 | 业务响应码 |", markdown);
        Assert.Contains("| data | object | 否 | — |", markdown);
        Assert.Contains("| data.invoiceId | integer | 否 | 发票主表 ID |", markdown);
        Assert.Contains("\n{\n  \"code\": 200", markdown);
    }

    [Fact]
    public void SchemaJson_NormalizesLegacySchemaStringsAndRejectsInvalidJson()
    {
        var legacy = JsonValue.Create("{\"type\":\"object\",\"properties\":{\"code\":{\"type\":\"integer\"}}}");
        Assert.True(SchemaJson.TryNormalizeSchema(legacy, out var normalized, out var error), error);
        Assert.IsType<JsonObject>(normalized);
        Assert.False(SchemaJson.TryNormalizeSchema(JsonValue.Create("{bad"), out _, out var invalid));
        Assert.Contains("合法 JSON", invalid);
    }

    [Fact]
    public void EndpointMarkdown_MaskSecrets()
    {
        var md = MarkdownExporter.Endpoint(null, SampleEndpoint(), 2, new MarkdownOptions { MaskSecrets = true });
        Assert.Contains("| Authorization | 否 | <redacted> | — |", md);
        Assert.Contains("-H 'Authorization: <redacted>'", md);
        Assert.DoesNotContain("secret-token", md);
    }

    [Fact]
    public void ProjectMarkdown_GroupsAndToc()
    {
        var project = new Project { Key = "demo", Name = "示例项目", BaseUrl = "https://api.example.com", Description = "项目说明" };
        var ep2 = SampleEndpoint();
        ep2.Id = "2";
        ep2.Name = "获取用户";
        ep2.Method = "GET";
        ep2.Path = "/api/v1/users/{id}";
        ep2.Tag = null;
        ep2.Request.Body = new RequestBodyDef();

        var md = MarkdownExporter.Project(project, new[] { SampleEndpoint(), ep2 });

        Assert.Contains("# 示例项目 接口文档", md);
        Assert.Contains("## 目录", md);
        Assert.Contains("- **用户管理**", md);
        Assert.Contains("  - [用户登录](#用户登录)", md);
        Assert.Contains("- **默认分组**", md);
        Assert.Contains("## 用户管理", md);
        Assert.Contains("### 用户登录", md);
        Assert.Contains("### 获取用户", md);
        Assert.Contains("### 请求体\n\n无", md);
    }

    [Fact]
    public void CurlGenerator_BuildsUrlAndBody()
    {
        var ep = SampleEndpoint();
        ep.Request.Headers.RemoveAll(h => h.Name == "Authorization");
        ep.Request.Auth = new AuthDef { Type = "bearer", Token = "tkn" };
        ep.Request.PathParams = new List<ParamDef> { new() { Name = "id", Example = "42" } };
        ep.Path = "/api/v1/users/{id}/login";
        ep.Request.QueryParams = new List<ParamDef> { new() { Name = "q", Example = "a b" } };

        var curl = CurlGenerator.Generate(ep, "https://api.example.com/");

        Assert.Contains("curl -X POST 'https://api.example.com/api/v1/users/42/login?q=a%20b'", curl);
        Assert.Contains("-H 'Content-Type: application/json'", curl);
        Assert.Contains("-H 'Authorization: Bearer tkn'", curl);
        Assert.Contains("-d '{\"username\":\"demo\"}'", curl);
        Assert.Contains("\\\n  ", curl);

        // 已有 Authorization 头时不再附加 Bearer，避免重复
        var withHeader = SampleEndpoint();
        withHeader.Request.Auth = new AuthDef { Type = "bearer", Token = "tkn" };
        var curl2 = CurlGenerator.Generate(withHeader, "https://api.example.com");
        Assert.Equal(1, curl2.Split("Authorization").Length - 1);
    }

    [Fact]
    public void CurlGenerator_EscapesSingleQuotes()
    {
        var ep = SampleEndpoint();
        ep.Request.Body = new RequestBodyDef { Type = "none" };
        ep.Request.QueryParams = new List<ParamDef>();
        ep.Request.Headers = new List<ParamDef> { new() { Name = "X-Note", Example = "it's" } };

        var curl = CurlGenerator.Generate(ep, null);
        Assert.Contains("-H 'X-Note: it'\\''s'", curl);
    }
}
