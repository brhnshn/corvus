using System.Diagnostics;
using Corvus.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

[Collection("Docker deployment lab")]
public class ComposeDockerLabTests
{
    [Theory]
    [InlineData("/tmp/corvus.sock", "unix:///tmp/corvus.sock")]
    [InlineData("unix:///tmp/corvus.sock", "unix:///tmp/corvus.sock")]
    [InlineData(null, "unix:///var/run/docker.sock")]
    [InlineData("npipe:////./pipe/docker_engine", "npipe:////./pipe/docker_engine")]
    [InlineData("tcp://proxy", "tcp://proxy:2375")]
    [InlineData("tcp://[::1]:2376", "tcp://[::1]:2376")]
    public void CliUsesDiscoveryEndpointEvenWithActiveContext(string? endpoint, string expected)
    {
        var start = new ProcessStartInfo("docker");
        start.Environment["DOCKER_CONTEXT"] = "other";
        start.Environment["DOCKER_HOST"] = "unix:///tmp/inherited.sock";
        if (OperatingSystem.IsWindows() && endpoint == null)
        {
            Assert.Throws<InvalidOperationException>(() => ComposeFileService.ConfigureDockerTarget(start, endpoint));
            return;
        }
        if (OperatingSystem.IsWindows() ? expected.StartsWith("unix://") : expected.StartsWith("npipe://"))
        {
            Assert.Throws<NotSupportedException>(() => ComposeFileService.ConfigureDockerTarget(start, endpoint));
            return;
        }
        ComposeFileService.ConfigureDockerTarget(start, endpoint);
        Assert.False(start.Environment.ContainsKey("DOCKER_CONTEXT"));
        Assert.Equal(expected, start.Environment["DOCKER_HOST"]);
    }

    [LabTheory]
    [InlineData("localhost:5000/lab/app:latest")]
    public async Task ApplyUsesDiscoverySocketAndAllFiles(string image)
    {
        var socket = await DockerLab.VerifyAsync();

        var path = Directory.CreateTempSubdirectory("lab-compose-").FullName;
        var name = "lab-" + Guid.NewGuid().ToString("N");
        var main = Path.Combine(path, "base.yaml");
        var extra = Path.Combine(path, "extra.yaml");
        await File.WriteAllTextAsync(main, $"services:\n  test:\n    image: {image}\n    network_mode: none\n    pull_policy: never\n    stop_grace_period: 1s\n    command: [/bin/sleep, '600']\n");
        Task SaveOverride(string value) => File.WriteAllTextAsync(extra,
            $"services:\n  test:\n    labels:\n      corvus.lab: {value}\n");
        await SaveOverride("before");

        async Task<string> Docker(params string[] args)
        {
            var start = new ProcessStartInfo("docker")
            {
                WorkingDirectory = path, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.Environment["DOCKER_HOST"] = "unix://" + socket;
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(40)); }
            catch (TimeoutException) { process.Kill(true); throw; }
            Assert.True(process.ExitCode == 0, await errors);
            return (await output).Trim();
        }
        Task<string> Compose(params string[] args) =>
            Docker(["compose", "-p", name, "-f", main, "-f", extra, .. args]);
        Task<string> Applied() => Docker("ps", "--filter", $"label=com.docker.compose.project={name}",
                                         "--format", "{{.Label \"corvus.lab\"}}");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Docker:SocketPath"] = socket }).Build();
        using var client = new DockerHttpClient(NullLogger<DockerHttpClient>.Instance, config);
        var service = new ComposeFileService(new DockerService(client, NullLogger<DockerService>.Instance),
            NullLogger<ComposeFileService>.Instance, config);
        try
        {
            await Compose("up", "-d");
            Assert.Equal("before", await Applied());
            var original = await service.GetComposeFileAsync(name);
            Assert.False(string.IsNullOrEmpty(original.Revision));
            await SaveOverride("after");
            var stale = await service.DeployComposeAsync(name, expectedRevision: original.Revision);
            Assert.False(stale.Success);
            Assert.Equal("before", await Applied());
            var current = await service.GetComposeFileAsync(name);
            Assert.NotEqual(original.Revision, current.Revision);
            var result = await service.DeployComposeAsync(name, expectedRevision: current.Revision);
            Assert.True(result.Success, result.Error);
            Assert.Equal("after", await Applied());
        }
        finally
        {
            await Compose("down", "-t", "1");
            Directory.Delete(path, recursive: true);
        }
    }
}
