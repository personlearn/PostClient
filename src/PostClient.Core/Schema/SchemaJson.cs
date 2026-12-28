using System.Text.Json.Nodes;

namespace PostClient.Core.Schema;

/// <summary>兼容历史字符串格式并校验 JSON Schema / JSON 示例。</summary>
public static class SchemaJson
{
    public static bool TryNormalizeSchema(JsonNode? value, out JsonNode? normalized, out string? error)
    {
        normalized = value; error = null;
        if (value is null) return true;
        if (value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
        {
            if (string.IsNullOrWhiteSpace(text)) { normalized = null; return true; }
            try { normalized = JsonNode.Parse(text); }
            catch (Exception ex) { error = $"JSON Schema 不是合法 JSON：{ex.Message}"; return false; }
        }
        if (normalized is not JsonObject and not JsonArray) { error = "JSON Schema 必须是 JSON 对象或数组"; return false; }
        return true;
    }

    public static JsonNode? NormalizeForRead(JsonNode? value)
    {
        if (value is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text)) return value;
        try { var parsed = JsonNode.Parse(text); return parsed is JsonObject or JsonArray ? parsed : value; }
        catch { return value; }
    }

    public static JsonNode? NormalizeExample(JsonNode? value)
    {
        if (value is not JsonValue jsonValue || !jsonValue.TryGetValue<string>(out var text)) return value;
        var trimmed = text.TrimStart();
        if (!trimmed.StartsWith('{') && !trimmed.StartsWith('[')) return value;
        try { return JsonNode.Parse(text) ?? value; } catch { return value; }
    }
}
