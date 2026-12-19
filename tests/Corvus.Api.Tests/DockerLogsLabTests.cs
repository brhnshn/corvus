using System.Diagnostics;
using System.Text.Json;
using Corvus.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

[Collection("Docker deployment lab")]
public sealed class DockerLogsLabTests
{
    [LabTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FollowPreservesRepeatedTurkishLinesAndStderr(bool tty)
    {
        var socket = await DockerLab.VerifyAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Docker:SocketPath"] = socket
        }).Build();
        using var docker = new DockerHttpClient(NullLogger<DockerHttpClient>.Instance, config);
        const string repeated = "Çığ düştü, ölçüm sürüyor.";
        const string error = "Uyarı, bağlantı kesildi.";
        var name = $"lab-logs-{Guid.NewGuid():N}";
        var created = await docker.CreateContainerAsync(name, new()
        {
            Image = "localhost:5000/lab/app:latest",
            HostConfig = new() { NetworkMode = "none" },
            Tty = JsonElement.Parse(tty ? "true" : "false"),
            Cmd = ["/bin/sh", "-c", $"""
                echo hazır
                until test -f /tmp/send; do sleep 1; done
                echo '{repeated}'
                echo '{repeated}'
                echo '{error}' >&2
                exec /bin/sleep 60
                """.ReplaceLineEndings("\n")]
        });
        Assert.NotNull(created);
        try
        {
            var started = await docker.StartContainerAsync(created.Id);
            Assert.True(started.Success, started.Message);
            var info = await docker.InspectContainerAsync(created.Id);
            Assert.Equal(tty, info!.Config!.Tty!.Value.GetBoolean());

            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            var lines = new List<string>();
            var ready = false;
            async Task Emit(string line)
            {
                Assert.True(ready);
                lines.Add(line);
                if (lines.Count == 1)
                {
                    Assert.Equal("hazır", line);
                    // Release the writer only after the follower has read an actual log line.
                    using var signal = Process.Start(new ProcessStartInfo("docker")
                    {
                        UseShellExecute = false,
                        ArgumentList = { "--host", $"unix://{socket}", "exec", created.Id, "/bin/touch", "/tmp/send" }
                    })!;
                    try { await signal.WaitForExitAsync(deadline.Token); }
                    catch (OperationCanceledException) { signal.Kill(true); throw; }
                    Assert.Equal(0, signal.ExitCode);
                }
                if (lines.Count == 4) stop.CancelAfter(TimeSpan.FromMilliseconds(300));
            }

            var follow = docker.FollowLogsAsync(name, 10, () =>
            {
                ready = true;
                return Task.CompletedTask;
            }, Emit, stop.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follow.WaitAsync(TimeSpan.FromSeconds(25)));
            Assert.False(deadline.IsCancellationRequested);
            Assert.True(stop.IsCancellationRequested);
            Assert.Equal(4, lines.Count);
            Assert.Equal(2, lines.Count(line => line == repeated));
            Assert.Contains(error, lines);
            // Docker may interleave the two independent streams differently.
            if (tty) Assert.Equal(new[] { "hazır", repeated, repeated, error }, lines);
        }
        finally
        {
            var deleted = await docker.DeleteContainerAsync(created.Id, force: true);
            Assert.True(deleted.Success, deleted.Message);
        }
    }
}
