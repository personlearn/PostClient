using System.Text.Json.Nodes;

namespace PostClient.Core.Schema;

/// <summary>字段表的一行（由 JSON Schema 拍平得到，供文档表格和前端字段表共用）。</summary>
public sealed class SchemaField
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Required { get; set; }
    public string? Description { get; set; }
    public string? Format { get; set; }
    public string? Enum { get; set; }
    public string? Example { get; set; }
}

/// <summary>把嵌套 JSON Schema 拍平为“字段路径 + 类型 + 必填 + 说明”的表格行。</summary>
public static class SchemaFlattener
{
    public static List<SchemaField> Flatten(JsonNode? schema)
    {
        var list = new List<SchemaField>();
        if (schema is not JsonObject root) return list;

        if (PrimaryType(root) == "array" && root["items"] is JsonObject items)
        {
            if (PrimaryType(items) == "object" || items["properties"] is JsonObject)
                WalkObjectProps(items, "[].", list);
            else
                list.Add(MakeField("[]", items, false));
            return list;
        }
        if (PrimaryType(root) == "object" || root["properties"] is JsonObject)
            WalkObjectProps(root, "", list);
        return list;
    }

    private static void WalkObjectProps(JsonObject objSchema, string prefix, List<SchemaField> list)
    {
        if (objSchema["properties"] is not JsonObject props) return;
        var requiredNames = GetRequired(objSchema);
        foreach (var kv in props)
        {
            if (kv.Value is not JsonObject propSchema)
            {
                list.Add(new SchemaField { Name = prefix + kv.Key, Type = "any", Required = requiredNames.Contains(kv.Key) });
                continue;
            }
            list.Add(MakeField(prefix + kv.Key, propSchema, requiredNames.Contains(kv.Key)));
            ExpandChildren(propSchema, prefix + kv.Key, list);
        }
    }

    private static void ExpandChildren(JsonObject schema, string path, List<SchemaField> list)
    {
        var type = PrimaryType(schema);
        if (type == "object" || schema["properties"] is JsonObject)
        {
            WalkObjectProps(schema, path + ".", list);
            return;
        }
        if ((type == "array" || schema["items"] is JsonObject) && schema["items"] is JsonObject items)
        {
            if (PrimaryType(items) == "object" || items["properties"] is JsonObject)
            {
                // 数组元素的字段没有“必填”语义，统一标为非必填
                WalkObjectPropsNoRequired(items, path + "[].", list);
            }
        }
    }

    private static void WalkObjectPropsNoRequired(JsonObject objSchema, string prefix, List<SchemaField> list)
    {
        if (objSchema["properties"] is not JsonObject props) return;
        foreach (var kv in props)
        {
            if (kv.Value is not JsonObject propSchema)
            {
                list.Add(new SchemaField { Name = prefix + kv.Key, Type = "any" });
                continue;
            }
            list.Add(MakeField(prefix + kv.Key, propSchema, false));
            ExpandChildren(propSchema, prefix + kv.Key, list);
        }
    }

    private static SchemaField MakeField(string name, JsonObject schema, bool required) => new()
    {
        Name = name,
        Type = TypeName(schema),
        Required = required,
        Description = Str(schema["description"]),
        Format = Str(schema["format"]),
        Enum = schema["enum"] is JsonArray en ? string.Join(" / ", en.Select(e => e?.ToString() ?? "null")) : null,
        Example = schema["example"] is { } ex ? ex.ToString() : null,
    };

    public static string TypeName(JsonObject schema)
    {
        bool nullable = schema["type"] is JsonArray ta && ta.Any(x => Str(x) == "null");
        var type = PrimaryType(schema);
        if (type == "array" && schema["items"] is JsonObject items)
            return $"array<{TypeName(items)}>" + (nullable ? "?" : "");
        return type + (nullable ? "?" : "");
    }

    public static string PrimaryType(JsonObject schema)
    {
        if (schema["type"] is JsonValue tv && tv.TryGetValue<string>(out var s)) return s;
        if (schema["type"] is JsonArray ta)
            return ta.Select(Str).FirstOrDefault(x => x is not null and not "null") ?? "any";
        if (schema["properties"] is JsonObject) return "object";
        if (schema["items"] is JsonObject) return "array";
        if (schema["enum"] is JsonArray) return "string";
        return "any";
    }

    private static HashSet<string> GetRequired(JsonObject schema)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (schema["required"] is JsonArray arr)
            foreach (var r in arr)
            {
                var s = Str(r);
                if (s is not null) set.Add(s);
            }
        return set;
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}