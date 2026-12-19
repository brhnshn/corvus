using System.Diagnostics;
using Corvus.Api.Data;
using Corvus.Api.Models.Deployments;
using Corvus.Api.Services;
using Corvus.Api.Services.Deployments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

// Reconstruct the persisted state at each interruption, then run hosted startup twice.
// No simulated Docker responses, process signals or writes to an application data directory.
[Collection("Docker deployment lab")]
public sealed class DockerRecoveryLabTests
{
    private const string Image = "localhost:5000/lab/app:latest";

    [LabTheory]
    [InlineData("stopped", "rolled_back")]
    [InlineData("renamed", "rolled_back")]
    [InlineData("rollback-deleted", "rolled_back")]
    [InlineData("docker-unavailable", "rolled_back")]
    [InlineData("marked-created", "rolled_back")]
    [InlineData("recorded-created", "rolled_back")]
    [InlineData("unmarked-created", "failed")]
    [InlineData("different-owner", "failed")]
    [InlineData("unhealthy", "failed")]
    [InlineData("healthy", "success")]
    public async Task StartupReconcilesInterruptedSwap(string stage, string outcome)
    {
        var socket = await DockerLab.VerifyAsync();
        var name = $"lab-recovery-{Guid.NewGuid():N}";
        var volume = name + "-data";
        var job = Guid.NewGuid().ToString("N");
        var backup = $"{name}_corvus_backup_{job}";
        var dir = Directory.CreateTempSubdirectory(name);
        var path = Path.Combine(dir.FullName, "corvus.db");
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Docker:SocketPath"] = socket }).Build();

        async Task<string> Cli(params string[] args)
        {
            var start = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                ArgumentList = { "--host", $"unix://{socket}", "--config", dir.FullName }
            };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(35)); }
            catch (TimeoutException) { process.Kill(true); throw; }
            Assert.True(process.ExitCode == 0, await error);
            return (await output).Trim();
        }

        Task<string> Create(string image, string marker, bool unhealthy = false) =>
            Cli("create", "--pull=never", "--name", name, "--network", "none", "--stop-timeout", "1",
                "--label", $"lab-owner={name}", "--label", marker,
                "-v", $"{volume}:/data", "--health-cmd", unhealthy ? "false" : "test -f /data/marker",
                "--health-interval", "1s", "--health-retries", "1", image, "/bin/sleep", "600");

        async Task WaitHealth(string id, string status)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (await Cli("inspect", "-f", "{{.State.Health.Status}}", id) != status)
                await Task.Delay(250, timeout.Token);
        }

        async Task<string> State(string id) => await Cli("inspect", "-f",
            "{{.Id}} {{.Name}} {{.State.Status}} {{.State.StartedAt}} {{.RestartCount}}", id);

        try
        {
            // The original keeps Config.Image=:latest even after the tag moves.
            await Cli("tag", "localhost:5000/lab/app:old", Image);
            var original = await Create(Image, "role=original");
            await Cli("pull", Image);
            var digest = await Cli("image", "inspect", "-f", "{{.Id}}", Image);
            await Cli("start", original);
            await Cli("exec", original, "sh", "-c", $"echo {job} > /data/marker");
            await WaitHealth(original, "healthy");
            var oldDigest = await Cli("inspect", "-f", "{{.Image}}", original);
            Assert.NotEqual(digest, oldDigest);

            var db = new TemporaryDatabase(path);
            DatabaseMigrator.Migrate(db, NullLogger.Instance);
            var repo = new DeploymentRepository(db);
            await repo.CreateAsync(new DeploymentRecord
            {
                Id = job, TargetId = original, TargetName = name, ImageName = Image, OldDigest = oldDigest
            });
            await repo.UpdateStepAsync(job, "recreating");
            await repo.CheckpointAsync(job, true, null, digest);
            await Cli("stop", original);
            if (stage != "stopped") await Cli("rename", original, backup);
            string? candidate = null;
            string? displaced = null;
            bool unhealthy = stage is "unhealthy" or "rollback-deleted" or "docker-unavailable";
            bool running = unhealthy || stage is "healthy" or "different-owner";
            if (stage is not ("stopped" or "renamed"))
            {
                var marker = $"io.corvus.deployment={job}:{original}";
                candidate = await Create(Image, stage == "unmarked-created" ? "role=other" : marker, unhealthy);
                if (stage is not ("marked-created" or "unmarked-created"))
                {
                    await repo.CheckpointAsync(job, true, candidate, digest);
                    await repo.UpdateStepAsync(job, "healthcheck");
                }
                if (stage == "different-owner")
                {
                    displaced = candidate;
                    await Cli("rename", displaced, name + "-displaced");
                    candidate = await Create(Image, "role=other");
                }
                if (running)
                {
                    await Cli("start", candidate);
                    await WaitHealth(candidate, unhealthy ? "unhealthy" : "healthy");
                    if (stage is "rollback-deleted" or "docker-unavailable")
                    {
                        // Normal rollback removes the failed candidate before restoring the original name.
                        Assert.Equal(candidate, await Cli("rm", "-f", candidate));
                        Assert.Equal(candidate, Assert.Single(await repo.InterruptedAsync()).ReplacementId);
                        candidate = null;
                    }
                }
            }

            var oldState = await State(original);
            var newState = candidate == null ? null : await State(candidate);
            var displacedState = displaced == null ? null : await State(displaced);
            if (stage == "docker-unavailable")
            {
                // A missing socket is a transport failure, never proof that the candidate is absent.
                var offline = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Docker:SocketPath"] = Path.Combine(dir.FullName, "missing.sock")
                }).Build();
                var pending = new DeploymentRepository(new TemporaryDatabase(path));
                using var unavailable = new DockerHttpClient(NullLogger<DockerHttpClient>.Instance, offline);
                var cold = new DeploymentEngine(unavailable, pending, new DeploymentLockManager(),
                    new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
                await cold.StartAsync(CancellationToken.None);
                await cold.StopAsync(CancellationToken.None);
                var incomplete = await pending.GetByIdAsync(job);
                Assert.NotNull(incomplete);
                Assert.Equal("in_progress", incomplete.Status);
                Assert.Null(incomplete.CompletedAt);
                var checkpoint = Assert.Single(await pending.InterruptedAsync());
                Assert.Equal(job, checkpoint.Id);
                Assert.Equal(digest, checkpoint.NewDigest);
                Assert.NotNull(checkpoint.ReplacementId);
                Assert.Equal(oldState, await State(original));
            }

            string? afterFirstStartup = null;
            for (var pass = 0; pass < 2; pass++)
            {
                var reopened = new TemporaryDatabase(path);
                DatabaseMigrator.Migrate(reopened, NullLogger.Instance);
                var records = new DeploymentRepository(reopened);
                if (pass == 0) Assert.Equal(job, Assert.Single(await records.InterruptedAsync()).Id);
                else Assert.Empty(await records.InterruptedAsync());

                using var client = new DockerHttpClient(NullLogger<DockerHttpClient>.Instance, config);
                var engine = new DeploymentEngine(client, records, new DeploymentLockManager(),
                    new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
                await engine.StartAsync(CancellationToken.None);
                await engine.StopAsync(CancellationToken.None);

                var row = await records.GetByIdAsync(job);
                Assert.NotNull(row);
                Assert.True(row.Status == outcome, row.LogOutput);
                Assert.Equal(original, row.TargetId);
                Assert.Empty(await records.InterruptedAsync());
                var active = await client.InspectContainerAsync(name);
                Assert.NotNull(active);
                Assert.Equal(outcome == "rolled_back" ? original : candidate, active.Id);
                Assert.Contains(active.Mounts!, m => m.Name == volume && m.Destination == "/data" && m.RW);

                if (outcome == "rolled_back")
                {
                    if (candidate != null)
                    {
                        var parked = await client.InspectContainerAsync(candidate);
                        Assert.NotNull(parked);
                        Assert.Equal("created", parked.State?.Status);
                        Assert.Equal($"/{name}_interrupted_{job}", parked.Name);
                    }
                }
                else
                {
                    Assert.Equal(oldState, await State(original));
                    Assert.Equal(newState, await State(candidate!));
                    if (displaced != null) Assert.Equal(displacedState, await State(displaced));
                }

                if (stage == "unmarked-created")
                {
                    Assert.Equal("created", active.State?.Status);
                    Assert.Equal(job, await Cli("run", "--rm", "--pull=never", "--network", "none",
                        "--label", $"lab-owner={name}", "-v", $"{volume}:/data:ro", Image, "cat", "/data/marker"));
                }
                else
                {
                    Assert.True(active.State?.Running);
                    Assert.Equal(stage == "unhealthy" ? "unhealthy" : "healthy", active.State?.Health?.Status);
                    Assert.Equal(job, await Cli("exec", active.Id, "cat", "/data/marker"));
                }
                var snapshot = await State(active.Id);
                if (pass == 0) afterFirstStartup = snapshot;
                else Assert.Equal(afterFirstStartup, snapshot);

                using var connection = reopened.CreateConnection();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT action_type FROM activity_logs WHERE category='deployment' ORDER BY rowid";
                using var reader = cmd.ExecuteReader();
                var actions = new List<string>();
                while (reader.Read()) actions.Add(reader.GetString(0));
                Assert.Equal(new[] { "deployment_started", "deployment_" + outcome }, actions);
            }
        }
        finally
        {
            var ids = await Cli("ps", "-aq", "--no-trunc", "--filter", $"label=lab-owner={name}");
            foreach (var id in ids.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                await Cli("rm", "-f", id);
            if (await Cli("volume", "ls", "-q", "--filter", $"name=^{volume}$") == volume)
                await Cli("volume", "rm", volume);
            dir.Delete(true);
        }
    }
}
