using System.Text.Json;
using System.Text.Json.Nodes;

namespace Corvus.Api.Mcp.Catalog;

public sealed record McpInvocation(string Path, string QueryString, string? Body, string? SystemId,
    string? ResourceId = null, string? IfMatch = null);

internal enum Scope { Hub, System, Local, Remote }

public sealed class McpOperation
{
    public string Id { get; }
    public string Method { get; }
    public string Route { get; }
    public bool ResourceScoped => resource != null || Id.StartsWith("automation_", StringComparison.Ordinal);
    public bool Targeted { get; }
    public bool HighRisk { get; }
    public bool ReadOnly { get; }
    public bool Terminal { get; }
    public bool LongRunning { get; }
    public bool RemoteOnly { get; }
    public bool LocalOnly { get; }
    public bool Stream { get; }
    public string Description { get; }
    public JsonObject InputSchema => (JsonObject)schema.DeepClone();

    private readonly JsonObject schema;
    private readonly Dictionary<string, string> segments = new();
    private readonly Dictionary<string, string> fixedBody = new();
    private readonly string[] queryNames;
    private readonly string? resource;

    internal McpOperation(string id, string method, string route, Scope scope = Scope.Hub,
        string query = "", string body = "", string? resource = null,
        bool sensitive = false, bool job = false, bool terminal = false, bool stream = false,
        bool? read = null, string? description = null, string? selector = null)
    {
        Id = id;
        Method = method;
        Route = route;
        Targeted = scope != Scope.Hub;
        RemoteOnly = scope == Scope.Remote;
        LocalOnly = scope == Scope.Local;
        Terminal = terminal;
        LongRunning = job;
        Stream = stream;
        ReadOnly = read ?? (method == "GET" && !terminal);
        HighRisk = sensitive || !ReadOnly;
        Description = (description ?? id.Replace('_', ' ')) + " (" +
            (LocalOnly ? "local-host" : RemoteOnly ? "remote system" : Targeted ? "selected system" : "Hub") + ").";
        this.resource = resource;

        var fields = new List<string>();
        if (Targeted) fields.Add("systemId");
        if (id == "compose_deploy") fields.Add("revision");
        foreach (var segment in route.Split('/').Where(s => s.StartsWith('{')))
        {
            string key = segment[1..^1];
            if (key == "id" && route.StartsWith("/api/v1/systems/{id}", StringComparison.Ordinal))
                segments.Add(key, "systemId");
            else if (key is "action" or "operation" or "kind")
                segments.Add(key, "=" + (selector ?? throw new ArgumentException(nameof(selector))));
            else
            {
                fields.Add(key);
                segments.Add(key, key);
            }
        }
        string[] queryFields = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        fields.AddRange(queryFields);
        queryNames = queryFields.Select(McpFields.Name).ToArray();
        schema = McpFields.Schema(fields);
        var props = schema["properties"]!.AsObject();
        if (RemoteOnly) props["systemId"]!["not"] = new JsonObject { ["const"] = "local-host" };
        if (Targeted) props["systemId"]!["pattern"] = "^[A-Za-z0-9_-]{1,128}$";
        if (LocalOnly) props["systemId"]!["const"] = "local-host";
        if (resource != null) props[resource]!["pattern"] = "^[0-9a-f]{64}$";

        var bodyFields = new List<string>();
        foreach (var token in body.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = token.Split('=', 2);
            if (pair.Length == 2) fixedBody.Add(pair[0], pair[1]);
            else bodyFields.Add(token);
        }
        if (bodyFields.Count > 0)
        {
            props.Add("body", body == "*" ? McpFields.Settings() : McpFields.Schema(bodyFields));
            schema["required"]!.AsArray().Add((JsonNode)"body");
            if (id.StartsWith("automation_create_", StringComparison.Ordinal))
                props["body"]!["properties"]!["containerId"]!["pattern"] = "^[0-9a-f]{64}$";
            if (props["body"]!["properties"]?["confirmation"] is JsonNode confirmation)
                confirmation["description"] = id switch
                {
                    "backups_restore" => "RESTORE followed by a space and the backup id",
                    "process_terminate" => "TERM followed by a space and the process id",
                    "timer_start" or "timer_stop" => fixedBody["action"] + " followed by a space and the timer name",
                    _ when selector is "enable" or "disable" or "run" or "delete" => selector + " followed by a space and taskId",
                    _ => "Repeat the exact target identifier"
                };
        }
    }

    public McpInvocation Bind(JsonElement arguments)
    {
        McpFields.Validate(schema, arguments);
        string Value(string key) => arguments.GetProperty(key).GetString()!;
        string? system = Targeted ? Value("systemId") : null;
        if (system != null && (system.Length is < 1 or > 128 || (RemoteOnly && system == "local-host") ||
            system.Equals("local", StringComparison.OrdinalIgnoreCase) || system.Equals("all", StringComparison.OrdinalIgnoreCase) ||
            !system.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw new ArgumentException("Invalid systemId.");
        string? container = resource == null ? null : Value(resource);
        if (Id.StartsWith("automation_create_", StringComparison.Ordinal))
            container = arguments.GetProperty("body").GetProperty("containerId").GetString();
        if (container != null && (container.Length != 64 || !container.All(char.IsAsciiHexDigitLower)))
            throw new ArgumentException("A full Docker container ID is required.");
        if (ResourceScoped && container == null) container = Value("taskId");
        string path = Route;
        foreach (var (key, source) in segments)
        {
            string part = source.StartsWith('=') ? source[1..] : Value(source);
            if (part.Length is < 1 or > 255 || part is "." or ".." ||
                !part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '@' or ':'))
                throw new ArgumentException("Invalid path segment.");
            path = path.Replace("{" + key + "}", part, StringComparison.Ordinal);
        }
        var query = Id is "activity_all" or "services_all" ? QueryString.Create("systemId", "all") : QueryString.Empty;
        if (Id == "dashboard_summary") query = query.Add("mcpScoped", "true");
        foreach (var key in queryNames)
            if (arguments.TryGetProperty(key, out var value))
                query = query.Add(key, value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText());
        string? revision = Id == "compose_deploy" ? Value("revision") : null;
        if (revision != null)
        {
            string prefix = system == "local-host" ? "" : system + ":";
            if (!revision.StartsWith(prefix, StringComparison.Ordinal) || revision.Length != prefix.Length + 64 ||
                !revision[prefix.Length..].All(char.IsAsciiHexDigit))
                throw new ArgumentException("Invalid revision.");
        }
        JsonObject? body = arguments.TryGetProperty("body", out var input)
            ? JsonNode.Parse(input.GetRawText())!.AsObject() : null;
        foreach (var (key, value) in fixedBody)
            (body ??= new()).Add(key, value == "true" ? (JsonNode)true : (JsonNode)value);
        return new(path, query.ToString(), body?.ToJsonString(), system, container, revision);
    }

    public JsonElement Project(JsonElement response)
    {
        if (Id != "memory_read") return response.Clone();
        if (response.ValueKind != JsonValueKind.Object ||
            !response.TryGetProperty("ramUsedMb", out var used) || used.ValueKind != JsonValueKind.Number ||
            !response.TryGetProperty("ramTotalMb", out var total) || total.ValueKind != JsonValueKind.Number ||
            !response.TryGetProperty("recordedAt", out var at) || at.ValueKind != JsonValueKind.String ||
            !at.TryGetDateTimeOffset(out var timestamp))
            throw new ArgumentException("Memory sample unavailable.");
        var age = DateTimeOffset.UtcNow - timestamp;
        var projected = new JsonObject
        {
            ["recordedAt"] = timestamp, ["ramUsedMb"] = used.GetInt64(), ["ramTotalMb"] = total.GetInt64(),
            ["stale"] = age.TotalSeconds is > 120 or < -30
        };
        using var document = JsonDocument.Parse(projected.ToJsonString());
        return document.RootElement.Clone();
    }
}
