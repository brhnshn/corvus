using System.Text.Json;
using System.Text.Json.Nodes;

namespace Corvus.Api.Mcp.Catalog;

// Compact declarations: name[:type][?]. Unmarked fields are required strings.
// The same closed schema drives both discovery and pre-dispatch validation.
internal static class McpFields
{
    internal static string Name(string token) => token.TrimEnd('?').Split(':')[0];

    internal static JsonObject Settings() => new()
    {
        ["type"] = "object", ["additionalProperties"] = new JsonObject { ["type"] = "string" }
    };

    internal static JsonObject Schema(IEnumerable<string> declarations)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (string token in declarations)
        {
            string name = Name(token);
            string type = token.TrimEnd('?').Split(':').ElementAtOrDefault(1) ?? "string";
            JsonObject field = type switch
            {
                "strings" => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                "policy" => Schema(["Name", "MaximumRetryCount:integer?"]),
                "bytes" => new() { ["type"] = "string", ["contentEncoding"] = "base64" },
                "boolean" or "integer" or "number" or "string" => new() { ["type"] = type },
                _ => throw new ArgumentException(type)
            };
            properties.Add(name, field);
            if (!token.EndsWith('?')) required.Add((JsonNode)name);
        }
        return new()
        {
            ["type"] = "object", ["properties"] = properties, ["required"] = required,
            ["additionalProperties"] = false
        };
    }

    internal static void Validate(JsonObject schema, JsonElement input)
    {
        bool valid = schema["type"]!.GetValue<string>() switch
        {
            "string" => input.ValueKind == JsonValueKind.String &&
                (schema["const"] is null || input.GetString() == schema["const"]!.GetValue<string>()),
            "integer" => input.ValueKind == JsonValueKind.Number && input.TryGetInt64(out _),
            "number" => input.ValueKind == JsonValueKind.Number && double.IsFinite(input.GetDouble()),
            "boolean" => input.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "array" => input.ValueKind == JsonValueKind.Array && input.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String),
            "object" => input.ValueKind == JsonValueKind.Object && ValidObject(schema, input),
            _ => false
        };
        if (!valid) throw new ArgumentException("Arguments do not match the operation schema.");
    }

    private static bool ValidObject(JsonObject schema, JsonElement input)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in input.EnumerateObject())
        {
            if (!keys.Add(field.Name)) return false;
            var definition = schema["properties"]?[field.Name] as JsonObject ?? schema["additionalProperties"] as JsonObject;
            if (definition == null) return false;
            Validate(definition, field.Value);
        }
        return schema["required"] is not JsonArray required ||
            required.All(field => input.TryGetProperty(field!.GetValue<string>(), out _));
    }
}
