using Corvus.Api.Data;
using Corvus.Api.Models.Deployments;
using Corvus.Api.Services.Deployments;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class DeploymentRepositoryTests : IDisposable
{
    private readonly string _tempDbDir;
    private readonly IDbConnectionFactory _dbFactory;
    private readonly IDeploymentRepository _repo;

    public DeploymentRepositoryTests()
    {
        _tempDbDir = Path.Combine(Path.GetTempPath(), "corvus_deploy_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDbDir);

        _dbFactory = new TemporaryDatabase(Path.Combine(_tempDbDir, "corvus.db"));
        DatabaseMigrator.Migrate(_dbFactory, NullLogger.Instance);
        _repo = new DeploymentRepository(_dbFactory);
    }

    [Fact]
    public async Task Create_GetById_And_GetRecent_WorksCorrectly()
    {
        var record = new DeploymentRecord
        {
            Id = "dep_test_1",
            TargetType = "container",
            TargetId = "c_123",
            TargetName = "web-app",
            TriggerType = "manual_ui",
            TriggeredBy = "admin",
            Status = "pending",
            CurrentStep = "queued",
            ImageName = "nginx:latest",
            OldDigest = "sha256:old123",
            DurationMs = 0,
            CreatedAt = DateTime.UtcNow.ToString("o")
        };

        await _repo.CreateAsync(record);

        var fetched = await _repo.GetByIdAsync("dep_test_1");
        Assert.NotNull(fetched);
        Assert.Equal("dep_test_1", fetched.Id);
        Assert.Equal("web-app", fetched.TargetName);
        Assert.Equal("pending", fetched.Status);
        Assert.Equal("queued", fetched.CurrentStep);

        // Update step
        await _repo.UpdateStepAsync("dep_test_1", "pulling");
        var updated = await _repo.GetByIdAsync("dep_test_1");
        Assert.NotNull(updated);
        Assert.Equal("pulling", updated.CurrentStep);
        Assert.Equal("in_progress", updated.Status);

        // Complete
        await _repo.CompleteAsync("dep_test_1", "success", "sha256:new456", 12500, null, "Pull complete\nRestarted OK");
        var completed = await _repo.GetByIdAsync("dep_test_1");
        Assert.NotNull(completed);
        Assert.Equal("success", completed.Status);
        Assert.Equal("live", completed.CurrentStep);
        Assert.Equal("sha256:new456", completed.NewDigest);
        Assert.Equal(12500, completed.DurationMs);
        Assert.Contains("Restarted OK", completed.LogOutput);
        Assert.NotNull(completed.CompletedAt);

        // Get Recent with target filter
        var recent = await _repo.GetRecentDeploymentsAsync("c_123", 10);
        Assert.Single(recent);
        Assert.Equal("dep_test_1", recent[0].Id);

        // Get Recent without filter
        var allRecent = await _repo.GetRecentDeploymentsAsync(null, 10);
        Assert.Single(allRecent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupRestoresOnlyUnambiguousBackups(bool replacementRunning)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web", Status = "in_progress" });
        await repo.CheckpointAsync("op", true, "new-id");
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        await docker.CreateContainerAsync("web", new());
        if (replacementRunning) await docker.StartContainerAsync("new-id");
        await DeploymentHandoffTests.Engine(docker, repo).StartAsync(default);
        Assert.Empty(docker.Deleted);
        Assert.Equal(replacementRunning ? "failed" : "rolled_back", (await repo.GetByIdAsync("op"))!.Status);
        var active = await docker.InspectContainerAsync("web");
        Assert.Equal(replacementRunning ? "new-id" : "old-id", active!.Id);
        Assert.True(active.State!.Running);
    }

    [Theory]
    [InlineData("healthy", "healthcheck", "success")]
    [InlineData("healthy", "live", "success")]
    [InlineData("unhealthy", "healthcheck", "failed")]
    [InlineData("healthy", "recreating", "failed")]
    [InlineData("wrong-image", "live", "failed")]
    [InlineData("missing-mount", "live", "failed")]
    [InlineData("wrong-id", "live", "failed")]
    [InlineData("paused", "live", "failed")]
    public async Task StartupRequiresValidatedRunningReplacement(string scenario, string step, string expected)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = step });
        await repo.CheckpointAsync("op", true, scenario == "wrong-id" ? "other" : "new-id", docker.Image);
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        docker.LoseMount = scenario == "missing-mount";
        if (scenario == "wrong-image") docker.CreatedImage = "different";
        if (scenario == "unhealthy") docker.Health = "unhealthy";
        await docker.CreateContainerAsync("web", new());
        await docker.StartContainerAsync("new-id");
        docker.Containers["new-id"].State!.Status = "running";
        docker.Containers["new-id"].State!.Paused = scenario == "paused";

        await DeploymentHandoffTests.Engine(docker, repo).StartAsync(default);
        var result = await repo.GetByIdAsync("op");
        Assert.Equal(expected, result!.Status);
        Assert.Equal(docker.Image, result.NewDigest);
        if (expected == "success") Assert.Null(result.ErrorMessage);
        else Assert.Contains("Elle doğrulama", result.ErrorMessage);
        Assert.Empty(docker.Deleted);
        Assert.Equal(1, docker.Stops);
        Assert.Equal("/web_corvus_backup_op", docker.Containers["old-id"].Name);
        Assert.False(docker.Containers["old-id"].State!.Running);
        Assert.Equal("/web", docker.Containers["new-id"].Name);
        Assert.True(docker.Containers["new-id"].State!.Running);
    }

    [Theory]
    [InlineData("correct", "rolled_back")]
    [InlineData("missing", "failed")]
    [InlineData("wrong", "failed")]
    [InlineData("wrong-image", "failed")]
    [InlineData("running", "failed")]
    public async Task UncheckpointedCreateRequiresMatchingOperationAndImage(string scenario, string expected)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = "recreating" });
        await repo.CheckpointAsync("op", true, null, docker.Image);
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        if (scenario == "wrong-image") docker.CreatedImage = "different";
        await docker.CreateContainerAsync("web", new());
        if (scenario != "missing")
            docker.Containers["new-id"].Config = new() { Labels = new()
                { [ContainerReplacement.OperationLabel] = scenario == "wrong" ? "op:other" : "op:old-id" } };
        if (scenario == "running") await docker.StartContainerAsync("new-id");

        await DeploymentHandoffTests.Engine(docker, repo).StartAsync(default);
        Assert.Equal(expected, (await repo.GetByIdAsync("op"))!.Status);
        Assert.Empty(docker.Deleted);
        Assert.Equal(1, docker.Stops);
        Assert.Equal(expected == "rolled_back", docker.Containers["old-id"].State!.Running);
        Assert.Equal(expected == "rolled_back" ? "/web_interrupted_op" : "/web", docker.Containers["new-id"].Name);
    }

    [Fact]
    public async Task StartupResumesAfterCandidateWasParkedAndRequiresOriginalHealth()
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = "healthcheck" });
        await repo.CheckpointAsync("op", true, "new-id", docker.Image);
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        await docker.CreateContainerAsync("web_interrupted_op", new());
        docker.RestoreHealth.Enqueue("starting");
        docker.RestoreHealth.Enqueue("unhealthy");
        await DeploymentHandoffTests.Engine(docker, repo).StartAsync(default);
        Assert.Equal("failed", (await repo.GetByIdAsync("op"))!.Status);
        Assert.Empty(docker.Deleted);
        Assert.Equal("/web", docker.Containers["old-id"].Name);
        Assert.True(docker.Containers["old-id"].State!.Running);
        Assert.Equal("/web_interrupted_op", docker.Containers["new-id"].Name);
    }

    [Fact]
    public async Task ReplacementLabelsAreCopiedAndPreviousOperationIsReplaced()
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var old = docker.Containers["old-id"];
        old.Config!.Labels = new() { [ContainerReplacement.OperationLabel] = "prior:previous", ["owner"] = "lab" };
        var swap = new ContainerReplacement(docker, old);
        await swap.ReplaceAsync("app:latest", docker.Image!, () => Task.CompletedTask, "op");
        Assert.Equal("op:old-id", docker.Request!.Labels![ContainerReplacement.OperationLabel]);
        Assert.Equal("lab", docker.Request.Labels["owner"]);
        Assert.Equal("prior:previous", old.Config.Labels[ContainerReplacement.OperationLabel]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletedCandidateRestoresOnlyVerifiedOriginal(bool renamed)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = "healthcheck" });
        await repo.CheckpointAsync("op", true, "removed", docker.Image);
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        await docker.StopContainerAsync("old-id");
        if (renamed) await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");

        await DeploymentHandoffTests.Engine(docker, repo).StartAsync(default);
        Assert.Equal("rolled_back", (await repo.GetByIdAsync("op"))!.Status);
        Assert.Empty(docker.Deleted);
        Assert.Equal("/web", docker.Containers["old-id"].Name);
        Assert.True(docker.Containers["old-id"].State!.Running);
    }

    [Theory]
    [InlineData("old-id", false)]
    [InlineData("web", false)]
    [InlineData("new-id", true)]
    public async Task UnavailableDockerDefersRecoveryAndKeepsTargetLocked(string unavailable, bool reconnect)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker { UnavailableId = unavailable };
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = "healthcheck" });
        await repo.CheckpointAsync("op", true, "new-id", docker.Image);
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        var locks = new DeploymentLockManager();
        var engine = new DeploymentEngine(docker, repo, locks, new DeploymentEngineTests.MockBroadcaster(),
            NullLogger<DeploymentEngine>.Instance);
        try
        {
            await engine.StartAsync(default);
            Assert.Equal("op", Assert.Single(await repo.InterruptedAsync()).Id);
            Assert.True(locks.IsLocked("old-id"));
            Assert.True(locks.IsLocked("new-id"));
            Assert.True(locks.IsLocked("name:web"));
            Assert.Equal("/web_corvus_backup_op", docker.Containers["old-id"].Name);
            Assert.False(docker.Containers["old-id"].State!.Running);
            if (reconnect)
            {
                docker.UnavailableId = null;
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                while (locks.IsLocked("name:web")) await Task.Delay(50, deadline.Token);
                Assert.Equal("rolled_back", (await repo.GetByIdAsync("op"))!.Status);
                Assert.Equal("/web", docker.Containers["old-id"].Name);
                Assert.True(docker.Containers["old-id"].State!.Running);
            }
        }
        finally { await engine.StopAsync(default); }
        Assert.False(locks.IsLocked("old-id"));
        Assert.False(locks.IsLocked("name:web"));
        Assert.False(locks.IsLocked("new-id"));
        Assert.Empty(docker.Deleted);
        if (!reconnect) Assert.Equal("op", Assert.Single(await repo.InterruptedAsync()).Id);
    }

    [Theory]
    [InlineData(401, false, false)]
    [InlineData(403, true, false)]
    [InlineData(400, false, false)]
    [InlineData(408, false, true)]
    [InlineData(429, false, true)]
    [InlineData(429, true, true)]
    [InlineData(503, true, true)]
    public async Task RecoveryRetriesOnlyTransientDockerErrors(int code, bool onRename, bool retry)
    {
        var docker = new DeploymentHandoffTests.StatefulDocker();
        var repo = new DeploymentRepository(_dbFactory);
        await repo.CreateAsync(new DeploymentRecord { Id = "op", TargetId = "old-id", TargetName = "web",
            Status = "in_progress", CurrentStep = "recreating" });
        await repo.CheckpointAsync("op", true, null, docker.Image);
        await docker.StopContainerAsync("old-id");
        await docker.RenameContainerAsync("old-id", "web_corvus_backup_op");
        if (onRename) docker.RenameError = code;
        else
        {
            docker.UnavailableId = "old-id";
            docker.InspectError = (System.Net.HttpStatusCode)code;
        }
        var locks = new DeploymentLockManager();
        var engine = new DeploymentEngine(docker, repo, locks, new DeploymentEngineTests.MockBroadcaster(),
            NullLogger<DeploymentEngine>.Instance);
        try
        {
            await engine.StartAsync(default);
            var row = await repo.GetByIdAsync("op");
            Assert.NotNull(row);
            Assert.Equal(retry ? "in_progress" : "failed", row.Status);
            Assert.Equal(retry, locks.IsLocked("old-id"));
            Assert.Equal(retry, locks.IsLocked("name:web"));
            if (!retry) Assert.Contains($"Elle doğrulama gerekli. Docker HTTP {code}", row.ErrorMessage);
            Assert.Empty(docker.Deleted);
            Assert.Equal("/web_corvus_backup_op", docker.Containers["old-id"].Name);
        }
        finally { await engine.StopAsync(default); }
        Assert.False(locks.IsLocked("name:web"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDbDir))
            {
                Directory.Delete(_tempDbDir, recursive: true);
            }
        }
        catch { }
    }
}
