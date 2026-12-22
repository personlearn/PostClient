using PostClient.Core.Curl;

namespace PostClient.Api.Endpoints;

public sealed class CurlParseRequest
{
    public string? Curl { get; set; }
}

public static class CurlEndpoints
{
    public static void MapCurlApi(this WebApplication app)
    {
        // 无状态解析 cURL 为接口草稿，不落库
        app.MapPost("/api/curl/parse", (CurlParseRequest input, bool? debug) =>
        {
            if (input.Curl is { Length: > 256 * 1024 })
                return ApiResults.Error("cURL 内容过大（上限 256KB）", 413);
            return Results.Ok(CurlParser.Parse(input.Curl, includeRequest: debug == true));
        });
    }
}