using Corvus.Api.Services;
using Corvus.Api.Endpoints;
using Xunit;

namespace Corvus.Api.Tests;

public class ReadinessTests
{
    [Theory]
    [InlineData(true, true, 10, true)]
    [InlineData(false, true, 10, false)]
    [InlineData(true, false, 10, false)]
    [InlineData(true, true, 120, false)]
    [InlineData(true, true, null, false)]
    [InlineData(true, true, -1, false)]
    public void ReadinessRequiresRecentDiscoveryAndBothDependencies(bool db, bool docker, int? seconds, bool expected)
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(expected, ReadinessEndpoints.Ready(db, docker,
            seconds.HasValue ? now.AddSeconds(-seconds.Value) : null, now));
    }

    [Theory]
    [InlineData(true, true, "Plugin", 1)]
    [InlineData(false, true, "Standalone", 2)]
    [InlineData(false, false, "None", 2)]
    public async Task ComposeSelectionIsCachedAndUsesOnlyVersionProbes(bool plugin, bool legacy, string expected, int count)
    {
        var calls = new List<string>();
        var tools = new HostTools((name, args) =>
        {
            calls.Add(name + " " + string.Join(" ", args));
            return Task.FromResult(name == "docker" ? plugin : legacy);
        }, linux: true);
        var results = await Task.WhenAll(tools.Compose, tools.Compose, tools.Compose);
        Assert.All(results, mode => Assert.Equal(expected, mode.ToString()));
        Assert.Equal(count, calls.Count);
        Assert.Equal("docker compose version", calls[0]);
        if (!plugin) Assert.Equal("docker-compose version", calls[1]);
    }

    [Fact]
    public void StandaloneUsesOneExecutableWithNoPluginPrefix()
    {
        var cmd = ComposeFileService.PrepareCommand("api", "/tmp/app", ["compose file.yml"], ComposeCommand.Standalone);
        Assert.Equal("docker-compose", cmd.FileName);
        Assert.Equal(new[] { "-p", "api", "--project-directory", "/tmp/app",
            "-f", "compose file.yml", "up", "-d" }, cmd.ArgumentList);
    }

    [Fact]
    public async Task JournalAccessDoesNotRequireSystemdBus()
    {
        int calls = 0;
        var tools = new HostTools((name, _) =>
        {
            calls++;
            return Task.FromResult(name == "journalctl");
        }, linux: true);
        Assert.False(await tools.Systemd);
        Assert.True(await tools.Journal);
        Assert.True(await tools.Journal);
        Assert.Equal(2, calls);
        var other = new HostTools((_, _) => throw new InvalidOperationException(), linux: false);
        Assert.False(await other.Systemd);
        Assert.False(await other.Journal);
    }
}
