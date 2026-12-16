using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PostClient.Core.Schema;

/// <summary>根据 JSON 示例推断 JSON Schema（对象/数组嵌套、标量类型、常见字符串格式）。</summary>
public static class SchemaInferer
{
    private static readonly Regex DateTimeRx = new(@"^\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}(:\d{2})?(\.\d+)?(Z|[+-]\d{2}:?\d{2})?$", RegexOptions.Compiled);
    private static readonly Regex DateRx = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);

    public static JsonObject Infer(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return new JsonObject { ["type"] = "null" };
            case JsonObject obj:
            {
                var props = new JsonObject();
                foreach (var kv in obj) props[kv.Key] = Infer(kv.Value);
                return new JsonObject { ["type"] = "object", ["properties"] = props };
            }
            case JsonArray arr:
            {
                if (arr.Count == 0) return new JsonObject { ["type"] = "array", ["items"] = new JsonObject() };
                var inferred = arr.Select(Infer).ToList();
                return new JsonObject { ["type"] = "array", ["items"] = MergeArrayItems(inferred) };
            }
            case JsonValue val:
                return InferValue(val);
            default:
                return new JsonObject();
        }
    }

    private static JsonObject MergeArrayItems(List<JsonObject> items)
    {
        var first = items[0];
        if (items.All(i => Str(i["type"]) == "object" && i["properties"] is JsonObject))
        {
            // 合并所有元素的字段，同名冲突保留先出现的类型
            var props = new JsonObject();
            foreach (var it in items)
            {
                foreach (var kv in (JsonObject)it["properties"]!)
                {
                    if (!props.ContainsKey(kv.Key)) props[kv.Key] = kv.Value?.DeepClone();
                }
            }
            return new JsonObject { ["type"] = "object", ["properties"] = props };
        }
        var types = items.Select(i => Str(i["type"]) ?? "string").Distinct().ToList();
        if (types.Count == 1) return (JsonObject)first.DeepClone();
        var nonNull = items.FirstOrDefault(i => Str(i["type"]) != "null");
        return (JsonObject)(nonNull ?? first).DeepClone();
    }

    private static JsonObject InferValue(JsonValue val)
    {
        if (val.TryGetValue<JsonElement>(out var el))
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.String:
                {
                    var s = el.GetString() ?? "";
                    var so = new JsonObject { ["type"] = "string" };
                    if (DateTimeRx.IsMatch(s)) so["format"] = "date-time";
                    else if (DateRx.IsMatch(s)) so["format"] = "date";
                    return so;
                }
                case JsonValueKind.Number:
                    return el.TryGetInt64(out _)
                        ? new JsonObject { ["type"] = "integer" }
                        : new JsonObject { ["type"] = "number" };
                case JsonValueKind.True:
                case JsonValueKind.False:
                    return new JsonObject { ["type"] = "boolean" };
                case JsonValueKind.Null:
                    return new JsonObject { ["type"] = "null" };
            }
        }
        // 程序构造（非 JsonElement 包装）的 JsonValue
        if (val.TryGetValue<bool>(out _)) return new JsonObject { ["type"] = "boolean" };
        if (val.TryGetValue<long>(out _) || val.TryGetValue<int>(out _)) return new JsonObject { ["type"] = "integer" };
        if (val.TryGetValue<double>(out _) || val.TryGetValue<decimal>(out _)) return new JsonObject { ["type"] = "number" };
        return new JsonObject { ["type"] = "string" };
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}