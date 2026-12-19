using System.Diagnostics;
using Corvus.Api.Data;
using Corvus.Api.Services;
using Corvus.Api.Services.Deployments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

[Collection("Docker deployment lab")]
public class DockerDeploymentLabTests
{
    private const string Repo = "localhost:5000/lab/app";

    [LabTheory]
    [InlineData("success", false)]
    [InlineData("success", true)]
    [InlineData("rolled_back", false)]
    [InlineData("failed", false)]
    public async Task DeployByName(string expected, bool explicitMount)
    {
        var socket = await DockerLab.VerifyAsync();

        var name = $"lab-{Guid.NewGuid():N}";
        var dir = Directory.CreateTempSubdirectory(name);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Docker:SocketPath"] = socket,
            ["Database:DataDir"] = dir.FullName
        }).Build();
        using var docker = new DockerHttpClient(NullLogger<DockerHttpClient>.Instance, config);

        async Task<string> Cli(params string[] args)
        {
            var start = new ProcessStartInfo("docker")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                ArgumentList = { "--host", $"unix://{socket}", "--config", dir.FullName }
            };
            start.Environment.Remove("DOCKER_CONTEXT");
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
            catch (TimeoutException) { process.Kill(true); throw; }
            Assert.True(process.ExitCode == 0, await error);
            return (await output).Trim();
        }

        async Task Healthy(string id)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while ((await docker.InspectContainerAsync(id, limit.Token))?.State?.Health?.Status != "healthy")
                await Task.Delay(250, limit.Token);
        }

        string? anonymous = null;
        var volume = name + "-readonly";
        try
        {
            var db = new DbConnectionFactory(config);
            DatabaseMigrator.Migrate(db, NullLogger.Instance);
            var repo = new DeploymentRepository(db);
            if (expected == "failed")
            {
                using var connection = db.CreateConnection();
                using var setup = connection.CreateCommand();
                setup.CommandText = """
                    CREATE TRIGGER reject_success BEFORE UPDATE OF status ON deployments
                    WHEN NEW.status = 'success' BEGIN SELECT RAISE(ABORT,'lab-commit-error'); END;
                    """;
                setup.ExecuteNonQuery();
            }

            await Cli("tag", Repo + ":old", Repo + ":latest");
            var original = await Cli("run", "--detach", "--pull=never", "--name", name,
                "--label", $"lab-owner={name}", "--network", "none", "--stop-timeout", "1",
                "-v", $"{volume}:/readonly:ro", explicitMount ? "--mount" : "-v", explicitMount ? "type=volume,dst=/data" : "/data",
                "--health-cmd", expected == "rolled_back" ? "test -f /original" : "test -f /data/marker",
                "--health-interval", "1s", "--health-retries", "1",
                Repo + ":latest", "sh", "-c", "trap 'exit 0' TERM; while :; do sleep 1; done");
            await Cli("exec", original, "sh", "-c", $"touch /original && echo {name} > /data/marker");
            await Healthy(original);
            var before = await docker.InspectContainerAsync(original);
            Assert.NotNull(before);
            anonymous = Assert.Single(before.Mounts!, m => m.Destination == "/data").Name;
            Assert.False(string.IsNullOrWhiteSpace(anonymous));

            var engine = new DeploymentEngine(docker, repo, new DeploymentLockManager(),
                new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
            var job = await engine.StartDeploymentAsync(name, "manual_ui", "lab");
            await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromMinutes(3));
            var row = await repo.GetByIdAsync(job.Id);
            Assert.NotNull(row);
            Assert.True(row.Status == expected, row.LogOutput);
            Assert.Equal(original, row.TargetId);
            Assert.Equal(before.Image, row.OldDigest);
            Assert.NotEqual(before.Image, row.NewDigest);
            Assert.Equal((await docker.InspectImageAsync(Repo + ":latest"))!.Id, row.NewDigest);

            using var read = db.CreateConnection();
            using var checkpoint = read.CreateCommand();
            checkpoint.CommandText = "SELECT replacement_id FROM deployments WHERE id=@Id";
            var idParameter = checkpoint.CreateParameter();
            idParameter.ParameterName = "@Id";
            idParameter.Value = job.Id;
            checkpoint.Parameters.Add(idParameter);
            var replacement = checkpoint.ExecuteScalar() as string;
            Assert.False(string.IsNullOrWhiteSpace(replacement));
            Assert.NotEqual(original, replacement);
            var active = await docker.InspectContainerAsync(name);
            Assert.NotNull(active);
            Assert.Equal(expected == "rolled_back" ? original : replacement, active.Id);
            Assert.Equal(expected == "rolled_back" ? before.Image : row.NewDigest, active.Image);
            Assert.Equal(Repo + ":latest", active.Config?.Image);
            await Healthy(active.Id);
            Assert.Contains(active.Mounts!, m => m.Name == volume && m.Destination == "/readonly" && !m.RW);
            Assert.Contains(active.Mounts!, m => m.Name == anonymous && m.Destination == "/data" && m.RW);
            Assert.Equal(name, await Cli("exec", active.Id, "cat", "/data/marker"));
            await Cli("exec", active.Id, "sh", "-c", "! touch /readonly/probe");
            var ids = (await Cli("ps", "-aq", "--no-trunc", "--filter", $"label=lab-owner={name}")).Split('\n');
            if (expected == "failed")
            {
                Assert.Contains("lab-commit-error", row.ErrorMessage);
                Assert.Equal(2, ids.Length);
                var backup = await docker.InspectContainerAsync(original);
                Assert.Equal($"/{name}_corvus_backup_{job.Id}", backup?.Name);
                Assert.False(backup?.State?.Running);
            }
            else
            {
                Assert.Equal(active.Id, Assert.Single(ids));
                if (expected == "rolled_back") Assert.Contains("unhealthy", row.ErrorMessage);
            }
        }
        finally
        {
            var ids = await Cli("ps", "-aq", "--no-trunc", "--filter", $"label=lab-owner={name}");
            foreach (var id in ids.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                await Cli("rm", "-f", "-v", id);
            foreach (var item in new[] { volume, anonymous })
                if (item != null && await Cli("volume", "ls", "-q", "--filter", $"name=^{item}$") == item)
                    await Cli("volume", "rm", item);
            dir.Delete(true);
        }
    }
}
