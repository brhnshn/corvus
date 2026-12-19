extern alias Hub;

using System.Net.WebSockets;
using System.Text.Json;
using Corvus.Agent.Services;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Summary = Hub::Corvus.Shared.ComposeProjectSummary;

namespace Corvus.Api.Tests;

public sealed class ComposeInventoryTests
{
    private static DockerContainerInfo Item(string name, string directory, string files) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Labels = new()
        {
            ["com.docker.compose.project"] = name,
            ["com.docker.compose.service"] = "web",
            ["com.docker.compose.project.working_dir"] = directory,
            ["com.docker.compose.project.config_files"] = files,
            ["other"] = "private-label"
        }
    };

    private static DefaultHttpContext Context(string? id)
    {
        var context = new DefaultHttpContext();
        if (id != null) context.Request.QueryString = new QueryString("?systemId=" + id);
        return context;
    }

    private static ComposeInventoryDto Response(IResult result) =>
        Assert.IsType<ComposeInventoryDto>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);

    [Fact]
    public async Task HubListsRecognizedAndMissingProjectsWithoutOpeningOrRecoveringFiles()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "compose.yaml");
            var second = Path.Combine(temp.FullName, "override.yml");
            var marker = Path.Combine(temp.FullName, ".corvus-pending");
            File.WriteAllText(path, "secret-yaml");
            File.WriteAllText(second, "secret-override");
            File.WriteAllText(Path.Combine(temp.FullName, ".env"), "secret-env");
            File.WriteAllText(marker, "keep");
            var local = Item("local", temp.FullName, path + "," + second);
            var docker = new FakeDockerHttpClientWithContainers([
                local, local, Item("missing", temp.FullName, "missing.yml"),
                Item("conflict", temp.FullName, path), Item("conflict", temp.FullName, second),
                Item("../invalid", temp.FullName, path), Item("blank", "", ""), new()]);
            var context = Context("local-host");
            var data = Response(await ComposeEndpoints.InventoryAsync(context, docker, null!, default));
            Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
            Assert.Equal("local-host", data.SystemId);
            Assert.Equal(new Summary[] {
                new("blank", 1, "missing_metadata"), new("conflict", 2, "inconsistent"),
                new("local", 2, "recognized"), new("missing", 1, "unavailable")
            }, data.Projects);
            var json = JsonSerializer.Serialize(data, CorvusJsonSerializerContext.Default.ComposeInventoryDto);
            Assert.DoesNotContain("private-label", json);
            Assert.DoesNotContain("secret", json);
            Assert.DoesNotContain(temp.Name, json);
            Assert.Equal("keep", File.ReadAllText(marker));
            Assert.Equal("secret-yaml", File.ReadAllText(path));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task HubDoesNotSubstituteDefaultEnvironmentForCustomOrConflictingLabels()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "compose.yaml");
            var env = Path.Combine(temp.FullName, ".env");
            File.WriteAllText(path, "services: {}");
            File.WriteAllText(env, "keep");
            var standard = Item("app", temp.FullName, path);
            var custom = Item("app", temp.FullName, path);
            custom.Labels!["com.docker.compose.project.environment_file"] = Path.Combine(temp.FullName, "prod.env");
            var missing = Item("incomplete", temp.FullName, path);
            missing.Labels!.Remove("com.docker.compose.service");
            Assert.Equal("missing_metadata", Assert.Single(ComposeFileService.DescribeProjects([missing])).Status);
            Assert.Equal("unsupported", Assert.Single(ComposeFileService.DescribeProjects([custom])).Status);
            Assert.Equal("inconsistent", Assert.Single(ComposeFileService.DescribeProjects([custom, standard])).Status);
            var docker = new DockerService(new FakeDockerHttpClientWithContainers([custom]), NullLogger<DockerService>.Instance);
            var service = new ComposeFileService(docker, NullLogger<ComposeFileService>.Instance);
            Assert.False((await service.GetComposeFileAsync("app")).Exists);
            Assert.False((await service.SaveComposeFileAsync("app", new() { Content = "invalid" })).Success);
            Assert.Equal("keep", File.ReadAllText(env));
            Assert.Equal("services: {}", File.ReadAllText(path));
            standard.Labels!["com.docker.compose.project.environment_file"] = env;
            Assert.Equal("recognized", Assert.Single(ComposeFileService.DescribeProjects([standard])).Status);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void AgentOnlyRecognizesExistingOwnedStacksAndNeverExposesExternalPaths()
    {
        if (!OperatingSystem.IsLinux()) return;
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(temp.FullName, "stacks", "owned")).FullName;
            var path = Path.Combine(dir, "compose.yaml");
            File.WriteAllText(path, "secret-yaml");
            var outside = Item("outside", "/sensitive", "/sensitive/compose.yaml");
            var next = Path.Combine(temp.FullName, "stacks", "next");
            var data = JsonSerializer.SerializeToElement(new[] {
                Item("owned", dir, path), outside, outside,
                Item("next", next, Path.Combine(next, "compose.yaml")),
                Item("multi", dir, path + ",override.yaml"),
                Item("mix", dir, path), Item("mix", "/elsewhere", path),
                Item("bad/name", "/other", "compose.yaml")
            });
            var rows = AgentDockerClient.DescribeProjects(data, temp.FullName);
            Assert.Equal(new[] { "mix", "multi", "next", "outside", "owned" }, rows.Select(r => r.Name));
            Assert.Equal(new[] { "inconsistent", "multiple_files", "unavailable", "external", "recognized" },
                rows.Select(r => r.Status));
            Assert.Equal(2, rows.Single(r => r.Name == "outside").Containers);
            var rpc = new Corvus.Agent.Models.DockerRpcResponse(true, Projects: rows);
            var wire = JsonSerializer.Serialize(rpc, Corvus.Agent.Models.AgentJsonSerializerContext.Default.DockerRpcResponse);
            Assert.DoesNotContain("sensitive", wire);
            Assert.DoesNotContain("secret", wire);
            Assert.DoesNotContain(temp.Name, wire);
            var received = JsonSerializer.Deserialize(wire, CorvusJsonSerializerContext.Default.DockerRpcResponse);
            Assert.Equal(5, received!.Projects!.Length);
            Assert.Equal(new Summary("owned", 1, "recognized"), received.Projects[^1]);
            Assert.False(Directory.Exists(next));
            Assert.Equal("secret-yaml", File.ReadAllText(path));
        }
        finally { temp.Delete(true); }
    }

    private sealed class Tunnel(DockerRpcResponse response) : ISystemTunnelManager
    {
        public bool IsConnected(string id) => id == "node-a";
        public Task<DockerRpcResponse> SendDockerRequestAsync(string systemId, DockerRpcRequest request, TimeSpan? timeout = null)
        {
            Assert.Equal("node-a", systemId);
            Assert.Equal(new DockerRpcRequest("managed.inventory"), request);
            return Task.FromResult(response);
        }
        public void RegisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public void UnregisterTunnel(string id, WebSocket socket) => throw new NotSupportedException();
        public WebSocket? GetActiveSocket(string id) => throw new NotSupportedException();
        public Task SendRawBinaryAsync(string id, ReadOnlyMemory<byte> binary) => throw new NotSupportedException();
        public void HandleRpcResponse(string id, WebSocket socket, string correlationId, DockerRpcResponse result) => throw new NotSupportedException();
    }

    [Fact]
    public async Task RemoteReplyIsBoundToSelectedTargetAndWhitelisted()
    {
        var tunnel = new Tunnel(new(true, Message: "private", EnvContent: "password", Projects: [new("app", 3, "external")]));
        var data = Response(await ComposeEndpoints.InventoryAsync(Context("node-a"), null!, tunnel, default));
        Assert.Equal("node-a", data.SystemId);
        Assert.Equal(new Summary("app", 3, "external"), Assert.Single(data.Projects));
        var json = JsonSerializer.Serialize(data, CorvusJsonSerializerContext.Default.ComposeInventoryDto);
        Assert.DoesNotContain("password", json);
        Assert.DoesNotContain("private", json);
        var conflict = Context("node-a");
        conflict.Request.Headers["X-System-Id"] = "local-host";
        foreach (var (context, status) in new[] { (Context(null), 400), (conflict, 400), (Context("node-b"), 503) })
        {
            var result = await ComposeEndpoints.InventoryAsync(context, null!, tunnel, default);
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
    }

    [Fact]
    public async Task OldAgentAndInvalidInventoryAreNotSuccessfulEmptyResults()
    {
        foreach (var (reply, status) in new (DockerRpcResponse, int)[] {
            (new(false, "unsupported"), 501), (new(false, "unavailable"), 502), (new(true), 502),
            (new(true, Projects: [new("app", 1, "/secret")]), 502),
            (new(true, Projects: [new("../secret", 1, "external")]), 502),
            (new(true, Projects: [new("app", 0, "external")]), 502),
            (new(true, Projects: [new("app", 1, "external"), new("app", 1, "recognized")]), 502)
        })
        {
            var result = await ComposeEndpoints.InventoryAsync(Context("node-a"), null!, new Tunnel(reply), default);
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        Assert.Empty(Response(await ComposeEndpoints.InventoryAsync(Context("node-a"), null!,
            new Tunnel(new(true, Projects: [])), default)).Projects);
    }
}
