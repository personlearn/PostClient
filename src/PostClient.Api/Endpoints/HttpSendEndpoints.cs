using System.Diagnostics;
using System.Net;
using System.Text;
using PostClient.Core;

namespace PostClient.Api.Endpoints;

public sealed class HttpSendHeader
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class HttpSendRequest
{
    public string? Method { get; set; }
    public string? Url { get; set; }
    public List<HttpSendHeader>? Headers { get; set; }
    public string? Body { get; set; }
    public int? TimeoutMs { get; set; }
}

public sealed class HttpSendResponse
{
    public bool Ok { get; set; }
    public int Status { get; set; }
    public string StatusText { get; set; } = "";
    public List<HttpSendHeader> Headers { get; set; } = new();
    public string Body { get; set; } = "";
    public long DurationMs { get; set; }
    public long SizeBytes { get; set; }
    public bool Truncated { get; set; }
    public string? Error { get; set; }
}

/// <summary>在线调试：由后端代为发送 HTTP 请求，绕过浏览器跨域限制并回传状态、响应头、响应体与耗时。</summary>
public static class HttpSendEndpoints
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    public static void MapHttpApi(this WebApplication app)
    {
        app.MapPost("/api/http/send", async (HttpSendRequest input, IHttpClientFactory factory, CancellationToken ct) =>
        {
            var method = (input.Method ?? "GET").Trim().ToUpperInvariant();
            if (!EndpointRules.IsValidMethod(method))
                return ApiResults.Error($"不支持的请求方法：{method}", 400);
            if (string.IsNullOrWhiteSpace(input.Url) ||
                !Uri.TryCreate(input.Url.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return ApiResults.Error("请求地址需为 http:// 或 https:// 开头的完整 URL", 400);

            var timeout = Math.Clamp(input.TimeoutMs ?? 30000, 1000, 120000);
            var client = factory.CreateClient("proxy");

            using var req = new HttpRequestMessage(new HttpMethod(method), uri);

            bool hasBody = input.Body is not null && input.Body.Length > 0 && method != "HEAD";
            if (hasBody)
            {
                req.Content = new StringContent(input.Body!, Encoding.UTF8);
                req.Content.Headers.ContentType = null; // 去掉默认的 text/plain; charset=utf-8，由请求头/默认逻辑决定
            }

            foreach (var h in input.Headers ?? new List<HttpSendHeader>())
            {
                if (string.IsNullOrWhiteSpace(h.Name)) continue;
                var name = h.Name.Trim();
                var value = h.Value ?? "";
                if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;

                if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    if (req.Content is not null)
                    {
                        req.Content.Headers.Remove("Content-Type");
                        req.Content.Headers.TryAddWithoutValidation("Content-Type", value);
                    }
                    continue;
                }
                if (!req.Headers.TryAddWithoutValidation(name, value) && req.Content is not null)
                    req.Content.Headers.TryAddWithoutValidation(name, value);
            }

            var sw = Stopwatch.StartNew();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);

            try
            {
                using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);

                var headers = new List<HttpSendHeader>();
                foreach (var h in resp.Headers)
                    headers.Add(new HttpSendHeader { Name = h.Key, Value = string.Join(", ", h.Value) });
                foreach (var h in resp.Content.Headers)
                    headers.Add(new HttpSendHeader { Name = h.Key, Value = string.Join(", ", h.Value) });

                await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                using var ms = new MemoryStream();
                var buffer = new byte[16384];
                bool truncated = false;
                int read;
                while ((read = await stream.ReadAsync(buffer, cts.Token)) > 0)
                {
                    if (ms.Length + read > MaxResponseBytes)
                    {
                        ms.Write(buffer, 0, (int)(MaxResponseBytes - ms.Length));
                        truncated = true;
                        break;
                    }
                    ms.Write(buffer, 0, read);
                }
                sw.Stop();

                var bytes = ms.ToArray();
                var charset = resp.Content.Headers.ContentType?.CharSet?.Trim('"', ' ');
                var enc = Encoding.UTF8;
                if (!string.IsNullOrEmpty(charset))
                {
                    try { enc = Encoding.GetEncoding(charset); } catch { /* 不支持的编码回退 UTF-8 */ }
                }

                return Results.Ok(new HttpSendResponse
                {
                    Ok = true,
                    Status = (int)resp.StatusCode,
                    StatusText = resp.ReasonPhrase ?? ((HttpStatusCode)resp.StatusCode).ToString(),
                    Headers = headers,
                    Body = enc.GetString(bytes),
                    DurationMs = sw.ElapsedMilliseconds,
                    SizeBytes = bytes.LongLength,
                    Truncated = truncated,
                });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Ok(new HttpSendResponse { Ok = false, Error = $"请求超时（{timeout / 1000.0:0.#} 秒）", DurationMs = sw.ElapsedMilliseconds });
            }
            catch (HttpRequestException ex)
            {
                return Results.Ok(new HttpSendResponse
                {
                    Ok = false,
                    Error = "请求失败：" + (ex.InnerException?.Message ?? ex.Message),
                    DurationMs = sw.ElapsedMilliseconds,
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Ok(new HttpSendResponse { Ok = false, Error = "请求失败：" + ex.Message, DurationMs = sw.ElapsedMilliseconds });
            }
        });
    }
}