using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PostClient.Core.Schema;

namespace PostClient.Core.Curl;

/// <summary>cURL 解析结果：解析成功时给出接口草稿（方法、路径、请求定义、默认响应）与提示信息。</summary>
public sealed class CurlParseResult
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string Method { get; set; } = "GET";
    public string Path { get; set; } = "/";
    public string? Url { get; set; }
    public string? RawBody { get; set; }
    public RequestDef Request { get; set; } = new();
    public List<ResponseDef> Responses { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>把浏览器 / 终端复制出来的 curl 命令解析成结构化的接口定义草稿。</summary>
public static class CurlParser
{
    private static readonly Regex PathParamRx = new(@"\{([^{}/]+)\}", RegexOptions.Compiled);

    public static CurlParseResult Parse(string? curl, bool includeRequest = false)
    {
        if (string.IsNullOrWhiteSpace(curl)) return Fail("请输入 cURL 命令");

        var tokens = ShellTokenizer.Tokenize(curl.Trim());
        if (tokens.Count == 0) return Fail("请输入 cURL 命令");
        if (!IsCurlExecutable(tokens[0])) return Fail("不是有效的 cURL 命令：需要以 curl 开头（或 curl.exe）");

        string? url = null;
        string? method = null;
        var headers = new List<ParamDef>();
        var dataParts = new List<string>();
        var formFields = new List<ParamDef>();
        bool getMode = false, headFlag = false, jsonFlag = false;
        string? authUser = null, authPass = null;
        var cookies = new List<string>();
        var warnings = new List<string>();
        string? contentTypeHeader = null;

        void AddHeader(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            int colon = raw.IndexOf(':');
            if (colon < 0)
            {
                // curl 的 "Header;" 语法表示空值请求头
                var nm = raw.TrimEnd(';').Trim();
                if (nm.Length > 0 && raw.TrimEnd().EndsWith(';')) headers.Add(new ParamDef { Name = nm, Example = "" });
                else warnings.Add($"忽略无法识别的请求头：{raw}");
                return;
            }
            var name = raw[..colon].Trim();
            var value = raw[(colon + 1)..].Trim();
            if (name.Length == 0) { warnings.Add($"忽略无法识别的请求头：{raw}"); return; }
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) contentTypeHeader = value;
            headers.Add(new ParamDef { Name = name, Example = value });
        }

        void AddData(string value, bool rawLiteral)
        {
            if (!rawLiteral && value.StartsWith('@'))
                warnings.Add($"请求体引用了本地文件 {value}，已保留为占位文本，请手动替换为文件内容");
            dataParts.Add(value);
        }

        void AddUrlEncoded(string value)
        {
            if (value.StartsWith('@')) { warnings.Add($"--data-urlencode 引用了本地文件 {value}，已跳过"); return; }
            if (value.StartsWith('=')) { dataParts.Add(Uri.EscapeDataString(value[1..])); return; }
            int eq = value.IndexOf('=');
            if (eq > 0) { dataParts.Add(value[..eq] + "=" + Uri.EscapeDataString(value[(eq + 1)..])); return; }
            int at = value.IndexOf('@');
            if (at > 0) { warnings.Add($"--data-urlencode 引用了本地文件 {value}，已跳过"); return; }
            dataParts.Add(Uri.EscapeDataString(value));
        }

        void AddForm(string value, bool stringOnly)
        {
            int eq = value.IndexOf('=');
            var name = eq >= 0 ? value[..eq] : value;
            var val = eq >= 0 ? value[(eq + 1)..] : "";
            bool isFile = !stringOnly && (val.StartsWith('@') || val.StartsWith('<'));
            string example;
            if (isFile)
            {
                var semi = val.IndexOf(';');
                var filePart = semi >= 0 ? val[..semi] : val;
                example = filePart[1..].Trim();
            }
            else example = val;
            formFields.Add(new ParamDef { Name = name.Trim(), Type = isFile ? "file" : "string", Example = example });
        }

        void SetBasicAuth(string v)
        {
            int ci = v.IndexOf(':');
            authUser = ci >= 0 ? v[..ci] : v;
            authPass = ci >= 0 ? v[(ci + 1)..] : "";
        }

        for (int i = 1; i < tokens.Count; i++)
        {
            var t = tokens[i];

            if (t == "--")
            {
                if (i + 1 < tokens.Count && url is null) url = tokens[++i];
                continue;
            }

            if (t.StartsWith("--"))
            {
                var name = t;
                string? inline = null;
                int eqPos = t.IndexOf('=');
                if (eqPos > 0) { name = t[..eqPos]; inline = t[(eqPos + 1)..]; }

                string? TakeValue()
                {
                    if (inline is not null) { var v = inline; inline = null; return v; }
                    if (i + 1 < tokens.Count) return tokens[++i];
                    warnings.Add($"参数 {name} 缺少取值");
                    return null;
                }

                switch (name)
                {
                    case "--request": method = TakeValue()?.Trim().ToUpperInvariant(); break;
                    case "--url": url = TakeValue(); break;
                    case "--header": { var v = TakeValue(); if (v is not null) AddHeader(v); break; }
                    case "--data":
                    case "--data-ascii":
                    case "--data-binary": { var v = TakeValue(); if (v is not null) AddData(v, false); break; }
                    case "--data-raw": { var v = TakeValue(); if (v is not null) AddData(v, true); break; }
                    case "--data-urlencode": { var v = TakeValue(); if (v is not null) AddUrlEncoded(v); break; }
                    case "--json": { var v = TakeValue(); if (v is not null) { AddData(v, true); jsonFlag = true; } break; }
                    case "--form": { var v = TakeValue(); if (v is not null) AddForm(v, false); break; }
                    case "--form-string": { var v = TakeValue(); if (v is not null) AddForm(v, true); break; }
                    case "--get": getMode = true; break;
                    case "--head": headFlag = true; break;
                    case "--user": { var v = TakeValue(); if (v is not null) SetBasicAuth(v); break; }
                    case "--cookie": { var v = TakeValue(); if (v is not null) cookies.Add(v); break; }
                    case "--user-agent": { var v = TakeValue(); if (v is not null) headers.Add(new ParamDef { Name = "User-Agent", Example = v }); break; }
                    case "--referer": { var v = TakeValue(); if (v is not null) headers.Add(new ParamDef { Name = "Referer", Example = v }); break; }

                    // 需要取值但不影响接口定义的选项：消费掉取值即可
                    case "--output": case "--output-dir": case "--max-time": case "--connect-timeout": case "--retry":
                    case "--retry-delay": case "--retry-max-time": case "--write-out": case "--proxy": case "--proxy-user":
                    case "--cacert": case "--capath": case "--cert": case "--key": case "--pass": case "--resolve": case "--connect-to":
                    case "--interface": case "--limit-rate": case "--dump-header": case "--max-redirs": case "--cookie-jar":
                    case "--speed-limit": case "--speed-time": case "--time-cond": case "--upload-file": case "--config":
                    case "--trace": case "--trace-ascii": case "--stderr": case "--unix-socket": case "--aws-sigv4":
                    case "--oauth2-bearer": case "--cert-type": case "--key-type": case "--ciphers":
                        TakeValue();
                        break;

                    // 不影响接口定义的开关选项
                    case "--location": case "--location-trusted": case "--compressed": case "--insecure": case "--silent":
                    case "--show-error": case "--verbose": case "--include": case "--fail": case "--fail-with-body": case "--globoff":
                    case "--http1.0": case "--http1.1": case "--http2": case "--http2-prior-knowledge": case "--http3": case "--http3-only":
                    case "--ipv4": case "--ipv6": case "--tlsv1.2": case "--tlsv1.3": case "--keepalive": case "--no-keepalive":
                    case "--path-as-is": case "--no-progress-meter": case "--progress-bar": case "--raw": case "--tr-encoding":
                    case "--no-buffer": case "--remote-name": case "--remote-header-name": case "--remote-name-all": case "--no-check-certificate":
                    case "--ssl-no-revoke": case "--ssl-revoke-best-effort": case "--basic": case "--digest": case "--negotiate":
                    case "--ntlm": case "--anyauth":
                        break;

                    default:
                        warnings.Add($"已忽略不支持的参数 {name}");
                        break;
                }
                continue;
            }

            if (t.StartsWith('-') && t.Length > 1)
            {
                for (int k = 1; k < t.Length; k++)
                {
                    char c = t[k];

                    string? TakeRestOrNext()
                    {
                        if (k + 1 < t.Length)
                        {
                            var v = t[(k + 1)..];
                            k = t.Length - 1;
                            return v;
                        }
                        if (i + 1 < tokens.Count) return tokens[++i];
                        warnings.Add($"参数 -{c} 缺少取值");
                        return null;
                    }

                    switch (c)
                    {
                        case 'X': method = TakeRestOrNext()?.Trim().ToUpperInvariant(); break;
                        case 'H': { var v = TakeRestOrNext(); if (v is not null) AddHeader(v); break; }
                        case 'd': { var v = TakeRestOrNext(); if (v is not null) AddData(v, false); break; }
                        case 'F': { var v = TakeRestOrNext(); if (v is not null) AddForm(v, false); break; }
                        case 'G': getMode = true; break;
                        case 'I': headFlag = true; break;
                        case 'u': { var v = TakeRestOrNext(); if (v is not null) SetBasicAuth(v); break; }
                        case 'b': { var v = TakeRestOrNext(); if (v is not null) cookies.Add(v); break; }
                        case 'A': { var v = TakeRestOrNext(); if (v is not null) headers.Add(new ParamDef { Name = "User-Agent", Example = v }); break; }
                        case 'e': { var v = TakeRestOrNext(); if (v is not null) headers.Add(new ParamDef { Name = "Referer", Example = v }); break; }

                        // 带值但忽略
                        case 'o': case 'm': case 'w': case 'x': case 'E': case 'K': case 'T': case 'c': case 'r':
                        case 'y': case 'Y': case 'z': case 'D': case 'C': case 'U': case 'P': case 'Q':
                            TakeRestOrNext();
                            break;

                        // 纯开关
                        case 's': case 'S': case 'L': case 'k': case 'i': case 'v': case 'f': case 'g': case 'N': case 'O':
                        case 'J': case '4': case '6': case '0': case '1': case '2': case '3': case '#': case 'n': case 'q':
                        case 'a': case 'B': case 'R':
                            break;

                        default:
                            warnings.Add($"已忽略不支持的参数 -{c}");
                            break;
                    }
                }
                continue;
            }

            if (url is null) url = t;
            else warnings.Add($"已忽略多余的位置参数：{t}");
        }

        // ---- URL → path + query ----
        var path = "/";
        string? requestUrl = null;
        var queryParams = new List<ParamDef>();
        if (!string.IsNullOrWhiteSpace(url))
        {
            var rawUrl = url.Trim();
            if (!rawUrl.Contains("://")) rawUrl = "http://" + rawUrl;
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : Uri.UnescapeDataString(uri.AbsolutePath);
                var q = uri.Query.StartsWith('?') ? uri.Query[1..] : uri.Query;
                queryParams.AddRange(ParseQueryPairs(q));
                if (includeRequest) requestUrl = rawUrl.Split('#', 2)[0];
            }
            else warnings.Add($"无法解析 URL：{url}");
        }
        else warnings.Add("未在命令中找到请求地址");

        // -G：把请求体数据挪到查询串
        if (getMode && dataParts.Count > 0)
        {
            var extraQuery = string.Join("&", dataParts);
            queryParams.AddRange(ParseQueryPairs(extraQuery));
            if (requestUrl is not null && extraQuery.Length > 0)
            {
                var separator = requestUrl.Contains('?') ? "&" : "?";
                if (requestUrl.EndsWith('?') || (separator == "&" && requestUrl.EndsWith('&'))) separator = "";
                requestUrl += separator + extraQuery;
            }
            dataParts.Clear();
        }

        // cookie
        if (cookies.Any(c => !c.Contains('=')))
            warnings.Add("已忽略 cookie 文件参数（仅支持 cookie 字符串）");
        var cookieValues = cookies.Where(c => c.Contains('=')).ToList();
        if (cookieValues.Count > 0 && !headers.Any(h => h.Name.Equals("Cookie", StringComparison.OrdinalIgnoreCase)))
            headers.Add(new ParamDef { Name = "Cookie", Example = string.Join("; ", cookieValues) });

        // ---- method ----
        var finalMethod = (method ?? (headFlag ? "HEAD" : (formFields.Count > 0 || dataParts.Count > 0) ? "POST" : "GET")).ToUpperInvariant();
        if (!EndpointRules.IsValidMethod(finalMethod))
        {
            warnings.Add($"不支持的请求方法 {finalMethod}，已回退为 GET");
            finalMethod = "GET";
        }

        // ---- body ----
        var body = new RequestBodyDef();
        if (formFields.Count > 0)
        {
            body.Type = "multipart";
            body.ContentType = contentTypeHeader ?? "multipart/form-data";
            body.Fields = formFields;
        }
        else if (dataParts.Count > 0)
        {
            var joined = string.Join("&", dataParts);
            var baseCt = contentTypeHeader?.Split(';', 2)[0].Trim().ToLowerInvariant();
            bool wantJson = jsonFlag || baseCt == "application/json" || (baseCt?.EndsWith("+json") ?? false);
            if (!wantJson && string.IsNullOrEmpty(baseCt) && LooksLikeJson(joined))
            {
                wantJson = true;
                warnings.Add("请求体看起来是 JSON 但未指定 Content-Type，已按 JSON 解析");
            }

            if (wantJson)
            {
                try
                {
                    var node = JsonNode.Parse(joined);
                    body.Type = "json";
                    body.ContentType = contentTypeHeader ?? "application/json";
                    body.Example = node;
                    body.Schema = SchemaInferer.Infer(node);
                }
                catch (JsonException)
                {
                    body.Type = "raw";
                    body.ContentType = contentTypeHeader ?? "application/json";
                    body.RawText = joined;
                    warnings.Add("请求体声明为 JSON 但解析失败，已按原始文本保存");
                }
            }
            else if (string.IsNullOrEmpty(baseCt) || baseCt == "application/x-www-form-urlencoded")
            {
                if (joined.Contains('='))
                {
                    body.Type = "urlencoded";
                    body.ContentType = contentTypeHeader ?? "application/x-www-form-urlencoded";
                    body.Fields = ParseFormFields(joined);
                }
                else
                {
                    body.Type = "raw";
                    body.ContentType = contentTypeHeader ?? "application/x-www-form-urlencoded";
                    body.RawText = joined;
                }
            }
            else
            {
                body.Type = "raw";
                body.ContentType = contentTypeHeader!;
                body.RawText = joined;
            }
        }

        // ---- path 参数（路径模板里的 {name}） ----
        var pathParams = new List<ParamDef>();
        foreach (Match m in PathParamRx.Matches(path))
        {
            var n = m.Groups[1].Value.Trim();
            if (n.Length > 0 && pathParams.All(p => p.Name != n))
                pathParams.Add(new ParamDef { Name = n, Required = true, Example = "" });
        }

        return new CurlParseResult
        {
            Ok = true,
            Method = finalMethod,
            Path = path,
            Url = requestUrl,
            RawBody = includeRequest && dataParts.Count > 0 ? string.Join("&", dataParts) : null,
            Request = new RequestDef
            {
                Headers = headers,
                PathParams = pathParams,
                QueryParams = queryParams,
                Body = body,
                Auth = authUser is not null
                    ? new AuthDef { Type = "basic", Username = authUser, Password = authPass ?? "" }
                    : new AuthDef(),
            },
            Responses = new List<ResponseDef> { new() { Status = 200, Description = "成功" } },
            Warnings = warnings,
        };
    }

    private static bool IsCurlExecutable(string token)
    {
        var t = token.Trim().ToLowerInvariant();
        if (t is "curl" or "curl.exe") return true;
        var seg = t.Split('/', '\\')[^1];
        return seg is "curl" or "curl.exe";
    }

    private static bool LooksLikeJson(string s)
    {
        var t = s.TrimStart();
        return t.StartsWith('{') || t.StartsWith('[');
    }

    private static List<ParamDef> ParseQueryPairs(string query)
    {
        var list = new List<ParamDef>();
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            var name = eq >= 0 ? part[..eq] : part;
            var val = eq >= 0 ? part[(eq + 1)..] : "";
            if (name.Length == 0 && val.Length == 0) continue;
            var decodedName = DecodeQuery(name);
            if (decodedName.Length == 0) continue;
            list.Add(new ParamDef { Name = decodedName, Example = DecodeQuery(val) });
        }
        return list;
    }

    private static List<ParamDef> ParseFormFields(string form)
    {
        var list = new List<ParamDef>();
        foreach (var part in form.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            var name = eq >= 0 ? part[..eq] : part;
            var val = eq >= 0 ? part[(eq + 1)..] : "";
            var decodedName = DecodeQuery(name);
            if (decodedName.Length == 0) continue;
            list.Add(new ParamDef { Name = decodedName, Example = DecodeQuery(val) });
        }
        return list;
    }

    private static string DecodeQuery(string s)
    {
        try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
        catch { return s; }
    }

    private static CurlParseResult Fail(string error) => new() { Ok = false, Error = error };
}