extern alias Hub;
using System.Text.Json;
using Corvus.Agent.Services;
using Corvus.Api.Endpoints;
using Microsoft.AspNetCore.Http;
using Transaction = Hub::Corvus.Shared.ComposeTransaction;

namespace Corvus.Api.Tests;

public sealed class RemoteComposeTests
{
    [Fact]
    public void ConflictingAndBlankTargetsDoNotResolveToLocal()
    {
        var request = new DefaultHttpContext().Request;
        Assert.Equal("local-host", ComposeEndpoints.Target(request));
        request.Headers["X-System-Id"] = "node-a";
        Assert.Equal("node-a", ComposeEndpoints.Target(request));
        request.QueryString = new QueryString("?systemId=node-b");
        Assert.Null(ComposeEndpoints.Target(request));
        request.QueryString = new QueryString("?systemId=node-a");
        Assert.Equal("node-a", ComposeEndpoints.Target(request));
        request.Headers["X-System-Id"] = " ";
        Assert.Null(ComposeEndpoints.Target(request));
    }

    [Fact]
    public async Task RevisionsMustBelongToTargetBeforeDispatch()
    {
        var result = await ComposeEndpoints.RemoteAsync(null!, "node-a", "lab", "managed.up",
            "node-b:" + new string('A', 64), null);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var missing = await ComposeEndpoints.RemoteAsync(null!, "node-a", "lab", "managed.save",
            null, new() { Content = "services: {}" });
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);
    }

    [Fact]
    public void EveryContainerOfTheProjectMustUseTheSameManagedFile()
    {
        var dir = OperatingSystem.IsWindows() ? @"C:\app\stacks\lab" : "/app/stacks/lab";
        Dictionary<string, object> Entry(string path) => new()
        {
            ["Labels"] = new Dictionary<string, string>
            {
                ["com.docker.compose.project"] = "lab", ["com.docker.compose.service"] = "web",
                ["com.docker.compose.project.working_dir"] = dir, ["com.docker.compose.project.config_files"] = path
            }
        };
        var file = Path.Combine(dir, "compose.yaml");
        var valid = Entry(file);
        if (!OperatingSystem.IsLinux())
            Assert.Equal("unsupported", Assert.Single(AgentDockerClient.DescribeProjects(
                JsonSerializer.SerializeToElement(new[] { valid }), "/app")).Status);
        Assert.True(AgentDockerClient.MatchesProject(JsonSerializer.SerializeToElement(new[] { valid }), "lab", dir));
        foreach (var wrong in new[] { "/other/compose.yaml", file + ",/tmp/override.yaml" })
            Assert.False(AgentDockerClient.MatchesProject(JsonSerializer.SerializeToElement(new[] { valid, Entry(wrong) }), "lab", dir));
        Assert.False(AgentDockerClient.MatchesProject(JsonElement.Parse("[]"), "lab", dir));
    }

    [Fact]
    public async Task OwnershipCheckPrecedesRecovery()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(temp.FullName, "compose.yaml");
            var marker = Path.Combine(temp.FullName, ".corvus-pending");
            await File.WriteAllTextAsync(path, "keep");
            await File.WriteAllTextAsync(marker, Transaction.MarkerOwner(path) + "|0-");
            await Assert.ThrowsAsync<IOException>(async () =>
            {
                using var lease = await Transaction.EnterAsync(path, Path.Combine(temp.FullName, ".env"),
                    default, _ => throw new IOException("unmanaged"));
            });
            Assert.Equal("keep", await File.ReadAllTextAsync(path));
            Assert.True(File.Exists(marker));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void StackAndBackupLinksAreRejected()
    {
        if (!OperatingSystem.IsLinux()) return;
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(temp.FullName, "lab")).FullName;
            var yaml = Path.Combine(dir, "compose.yaml");
            File.WriteAllText(yaml, "services: {}");
            AgentDockerClient.CheckStack(dir);
            var link = Path.Combine(temp.FullName, "link");
            Directory.CreateSymbolicLink(link, dir);
            Assert.Throws<IOException>(() => AgentDockerClient.CheckStack(link));
            foreach (var name in new[] { ".env", ".env.bak", ".corvus-pending", "compose.yaml.bak" })
            {
                var path = Path.Combine(dir, name);
                File.CreateSymbolicLink(path, yaml);
                Assert.Throws<IOException>(() => AgentDockerClient.CheckStack(dir));
                File.Delete(path);
            }
        }
        finally { temp.Delete(true); }
    }
}
