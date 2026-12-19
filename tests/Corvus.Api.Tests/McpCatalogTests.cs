using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Corvus.Api.Endpoints;
using Corvus.Api.Mcp.Catalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Corvus.Api.Tests;

public sealed class McpCatalogTests
{
    // Only browser session lifecycle and authenticated inbound machine protocols are non-tools.
    // MCP credential issuance/approval belongs to the panel's control plane and is never delegated.
    private static readonly string[] NonTools =
    [
        "GET /api/setup/status", "POST /api/setup/claim", "GET /api/setup/checks",
        "PUT /api/setup/policy", "POST /api/setup/complete",
        "GET /api/auth/status", "POST /api/auth/login", "POST /api/auth/logout", "POST /api/auth/register",
        "* /api/v1/agent/tunnel", "POST /api/hooks/deploy/{token}", "POST /api/push/{token}", "GET /api/push/{token}"
    ];

    private static IEnumerable<string> Aliases()
    {
        // Versioned, shortened and compatibility routes with equivalent canonical actions.
        foreach (string route in new[] { "GET /projects/inventory", "GET /{projectName}/file", "PUT /{projectName}/file",
            "GET /{projectName}", "PUT /{projectName}", "POST /{projectName}/deploy" })
            yield return route.Replace(" /", " /api/compose/");
        yield return "GET /api/v1/compose/{projectName}";
        yield return "PUT /api/v1/compose/{projectName}";
        yield return "GET /api/push/monitors";
        yield return "POST /api/push/monitors";
        yield return "PUT /api/push/monitors/{id}";
        yield return "DELETE /api/push/monitors/{id}";
        yield return "POST /api/containers/{id}/resources";
        yield return "POST /api/containers/{id}/update-config";
        yield return "POST /api/v1/containers/{id}/recreate";
        yield return "GET /api/v1/systems/{id}/containers/{cid}/logs";
        yield return "POST /api/v1/systems/{id}/containers/{cid}/{action}";
        yield return "GET /api/v1/systems/systemd";
        yield return "GET /api/v1/systems/systemd/{unitName}/logs";
        yield return "POST /api/v1/systems/systemd/{unitName}/action";
    }

    [Fact]
    public async Task Every_panel_route_has_an_operation_or_explicit_explanation()
    {
        // Invoke the real endpoint modules. No listener, background services, Docker or database.
        var builder = WebApplication.CreateSlimBuilder();
        var types = typeof(MetricsEndpoints).Assembly.GetTypes();
        foreach (var type in types.Where(t => !t.ContainsGenericParameters && t.Name is not ("BackupPolicy" or "RestoreRequest") &&
            (t.Namespace?.StartsWith("Corvus.Api.Services") == true || t.Namespace == "Corvus.Api.Data" || t == typeof(DiscoveryClock))))
            builder.Services.AddTransient(type, _ => throw new InvalidOperationException("Unexpected service activation"));
        await using var app = builder.Build();
        foreach (var module in types.Where(t => t.Namespace == "Corvus.Api.Endpoints"))
            foreach (var method in module.GetMethods(BindingFlags.Static | BindingFlags.Public))
                if (method.Name.StartsWith("Map") && method.GetParameters() is [{ ParameterType: var t }] &&
                    (t == typeof(IEndpointRouteBuilder) || t == typeof(WebApplication)))
                    method.Invoke(null, [app]);

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToArray();
        var actual = routes
            .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(m => $"{m} {e.RoutePattern.RawText!.TrimEnd('/')}")).ToHashSet();
        var expected = McpCatalog.All.Select(op => $"{op.Method} {op.Route}").Concat(NonTools).Concat(Aliases()).ToHashSet();
        Assert.Empty(actual.Except(expected));
        Assert.Empty(expected.Except(actual));

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        foreach (var op in McpCatalog.All)
        {
            var endpoint = routes.Single(e => e.RoutePattern.RawText!.TrimEnd('/') == op.Route &&
                e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Contains(op.Method));
            var dto = endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType;
            if (op.Id.StartsWith("files_")) dto = typeof(Corvus.Api.Models.Systems.FileCommand);
            var body = op.Bind(JsonElement.Parse(Example(op.InputSchema).ToJsonString())).Body;
            if (dto == null)
            {
                Assert.True(body == null, op.Id);
                continue;
            }
            Assert.NotNull(body);
            Assert.NotNull(JsonSerializer.Deserialize(body, dto, options));
        }
    }

    [Fact]
    public void Shared_routes_keep_separate_permissions_for_each_verb()
    {
        var cases = new Dictionary<string, string[]>
        {
            ["files_"] = ["list", "read", "upload", "mkdir", "rename", "save", "delete"],
            ["systemd_"] = ["list", "logs", "start", "stop", "restart", "enable", "disable"],
            ["docker_images_"] = ["list", "pull", "delete"],
            ["docker_networks_"] = ["list", "create", "delete", "connect", "disconnect"],
            ["docker_volumes_"] = ["list", "create", "delete"],
            ["automation_"] = ["create_start", "create_restart", "enable", "disable", "run", "delete"],
            ["compose_"] = ["read", "list", "save", "save_restart", "deploy"]
        };
        foreach (var (prefix, verbs) in cases)
            foreach (string verb in verbs)
            {
                var op = McpCatalog.Find(prefix + verb);
                Assert.NotNull(op);
                Assert.Equal(verb is "list" or "logs" or "read", op.ReadOnly);
                var invocation = op.Bind(JsonElement.Parse(Example(op.InputSchema).ToJsonString()));
                if (prefix == "files_")
                    Assert.Equal(verb, JsonElement.Parse(invocation.Body!).GetProperty("operation").GetString());
                if (prefix == "systemd_" && !op.ReadOnly)
                    Assert.Equal(verb, JsonElement.Parse(invocation.Body!).GetProperty("action").GetString());
                if (prefix == "automation_" && !verb.StartsWith("create"))
                    Assert.EndsWith("/" + verb, invocation.Path);
                if (prefix.StartsWith("docker_") && !op.ReadOnly)
                {
                    var body = JsonElement.Parse(invocation.Body!);
                    Assert.Equal(verb, body.GetProperty("operation").GetString());
                    Assert.Equal(prefix.Split('_')[1], body.GetProperty("kind").GetString());
                }
            }
    }

    [Fact]
    public void Every_tool_binds_its_documented_inputs_and_rejects_an_injected_url()
    {
        foreach (var op in McpCatalog.All)
        {
            Assert.Same(op, McpCatalog.Find(op.Id));
            var args = Example(op.InputSchema).AsObject();
            var call = op.Bind(JsonElement.Parse(args.ToJsonString()));
            Assert.StartsWith("/api/", call.Path);
            Assert.DoesNotContain("{", call.Path);
            Assert.Equal(op.Targeted, call.SystemId != null);
            Assert.Equal(op.ResourceScoped, call.ResourceId != null);
            Assert.True(!op.Terminal || (op.HighRisk && !op.ReadOnly));
            args["url"] = "http://example.invalid/";
            Assert.Throws<ArgumentException>(() => op.Bind(JsonElement.Parse(args.ToJsonString())));
            if (op.Targeted)
            {
                args.Remove("url");
                args.Remove("systemId");
                Assert.Throws<ArgumentException>(() => op.Bind(JsonElement.Parse(args.ToJsonString())));
            }
        }
    }

    private static JsonNode Example(JsonNode schema)
    {
        if (schema["const"] is JsonNode literal) return literal.DeepClone();
        if (schema["pattern"]?.GetValue<string>() == "^[0-9a-f]{64}$") return new string('a', 64);
        switch (schema["type"]!.GetValue<string>())
        {
            case "object":
                var value = new JsonObject();
                if (schema["properties"] is JsonObject props)
                    foreach (var field in props) value.Add(field.Key, Example(field.Value!));
                if (value.ContainsKey("revision") && value.ContainsKey("projectName"))
                    value["revision"] = "abcd:" + new string('a', 64);
                return value;
            case "boolean": return false;
            case "array": return new JsonArray();
            case "number": case "integer": return 1;
            default: return "abcd";
        }
    }

    [Theory]
    [InlineData("system_delete", """{"systemId":"local-host"}""")]
    [InlineData("memory_read", """{"systemId":"ALL"}""")]
    [InlineData("processes_list", """{"systemId":"local"}""")]
    [InlineData("files_read", """{"systemId":"B","body":{"directory":"","revision":"a","name":"x","Operation":"delete"}}""")]
    [InlineData("compose_read", """{"systemId":"B","projectName":"../other"}""")]
    [InlineData("docker_disk_usage", """{"systemId":"remote"}""")]
    [InlineData("systemd_start", """{"systemId":"B","unitName":"foo","body":{"action":"stop"}}""")]
    [InlineData("service_create", """{"systemId":"A","body":{"name":"test","SystemId":"B"}}""")]
    [InlineData("container_restart", """{"systemId":"A","id":"web"}""")]
    public void Reject_scope_or_action_substitution(string id, string json) =>
        Assert.Throws<ArgumentException>(() => McpCatalog.Find(id)!.Bind(JsonElement.Parse(json)));

    [Fact]
    public void Memory_projects_only_the_selected_metrics()
    {
        var op = McpCatalog.Find("memory_read")!;
        var result = op.Project(JsonElement.Parse("""
            {"ramUsedMb":3,"ramTotalMb":8,"recordedAt":"2020-01-01T00:00:00Z","cpuPercent":22,"secret":"redacted"}
            """));
        Assert.Equal(4, result.EnumerateObject().Count());
        Assert.Equal(3, result.GetProperty("ramUsedMb").GetInt64());
        Assert.Equal(8, result.GetProperty("ramTotalMb").GetInt64());
        Assert.True(result.GetProperty("stale").GetBoolean());
        Assert.True(result.TryGetProperty("recordedAt", out _));
    }
}
