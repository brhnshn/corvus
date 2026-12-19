using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Services.Deployments;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class DeploymentHandoffTests
{
    internal sealed class StatefulDocker : DockerServiceTests.FakeDockerHttpClient, IDockerHttpClient
    {
        public readonly Dictionary<string, DockerContainerInspectInfo> Containers = new();
        public readonly List<string> Deleted = [];
        public string? Image = "sha256:" + new string('a', 64);
        public string? CreatedImage;
        public string Health = "healthy";
        public bool FailRenameAfterEffect;
        public bool LoseMount;
        public int Stops;
        public string? AddedTarget;
        public bool ReplacementStarted;
        public readonly Queue<string> RestoreHealth = new();
        public bool Restoring;
        public DockerContainerCreateRequest? Request;
        public StatefulDocker()
        {
            Containers["old-id"] = new()
            {
                Name = "/web", Id = "old-id", Config = new() { Image = "app:latest" },
                State = new() { Running = true },
                HostConfig = new(),
                Mounts = [new() { Type = "volume", Name = "archive", Destination = "/data", RW = false }]
            };
        }
        public override Task<DockerContainerInspectInfo?> InspectContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            if (containerId == "new-id" && ReplacementStarted && RenameDuringHealth)
            {
                RenameDuringHealth = false;
                Containers["new-id"].Name = "/moved";
                Containers["foreign"] = new() { Id = "foreign", Name = "/web", State = new() { Running = true } };
            }
            if (containerId == "old-id" && Restoring && RestoreHealth.TryDequeue(out var health))
                Containers[containerId].State!.Health = new() { Status = health };
            return Task.FromResult(Containers.GetValueOrDefault(containerId) ?? Containers.Values.SingleOrDefault(c => c.Name == "/" + containerId));
        }

        public bool RenameDuringHealth;
        public int? RenameError;
        public System.Net.HttpStatusCode? InspectError;
        public string? UnavailableId;
        public Task<DockerContainerInspectInfo?> InspectForRecoveryAsync(string id, CancellationToken ct) =>
            id == UnavailableId ? throw new HttpRequestException("Docker unavailable", null, InspectError) : InspectContainerAsync(id, ct);

        public override Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default) =>
            Task.FromResult(Image == null ? null : new DockerImageInspectInfo { Id = Image });

        public override Task<DockerActionResult> RenameContainerAsync(string containerId, string newName, CancellationToken cancellationToken = default)
        {
            if (RenameError is int code) return Task.FromResult(new DockerActionResult(false, "Rejected", code));
            Containers[containerId].Name = "/" + newName;
            return Task.FromResult(new DockerActionResult(!FailRenameAfterEffect || newName == "web"));
        }
        public override Task<DockerContainerCreateResponse?> CreateContainerAsync(string? name, DockerContainerCreateRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            Containers["new-id"] = new()
            {
                Name = "/" + name, Id = "new-id", Image = CreatedImage ?? Image,
                Mounts = LoseMount ? [] : Containers["old-id"].Mounts!.ToList(),
                State = new() { Status = "created", Health = new() { Status = Health } }
            };
            if (AddedTarget != null)
                Containers["new-id"].Mounts!.Add(new() { Type = "volume", Name = "extra", Destination = AddedTarget });
            return Task.FromResult<DockerContainerCreateResponse?>(new() { Id = "new-id" });
        }
        public override Task<DockerActionResult> StopContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            Stops++;
            Containers[containerId].State!.Running = false;
            return Task.FromResult(new DockerActionResult(true));
        }
        public override Task<DockerActionResult> StartContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            if (containerId == "new-id") ReplacementStarted = true;
            if (containerId == "old-id") Restoring = true;
            Containers[containerId].State!.Running = true;
            return Task.FromResult(new DockerActionResult(true));
        }
        public override Task<DockerActionResult> DeleteContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken cancellationToken = default)
        {
            Assert.False(removeVolumes);
            Deleted.Add(containerId);
            return Task.FromResult(new DockerActionResult(Containers.Remove(containerId)));
        }
    }
    internal static DeploymentEngine Engine(StatefulDocker docker, IDeploymentRepository? repo = null) =>
        new(docker, repo ?? new DeploymentEngineTests.MockDeploymentRepo(), new DeploymentLockManager(),
            new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);

    [Fact]
    public async Task ChangedOwnerDuringHealthCannotCommitSuccessOrDeleteAnyInstance()
    {
        var docker = new StatefulDocker { RenameDuringHealth = true };
        var engine = Engine(docker);
        var job = await engine.StartDeploymentAsync("web", "manual_ui", "test");
        await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(10));
        Assert.Equal("failed", job.Status);
        Assert.Empty(docker.Deleted);
        Assert.Equal("/web", docker.Containers["foreign"].Name);
        Assert.True(docker.Containers["foreign"].State!.Running);
        Assert.Equal("/moved", docker.Containers["new-id"].Name);
        Assert.Equal("/web_corvus_backup_" + job.Id, docker.Containers["old-id"].Name);
    }

    [Theory]
    [InlineData("unhealthy")]
    [InlineData("mount")]
    [InlineData("changedImage")]
    [InlineData("rename")]
    [InlineData("unknownImage")]
    [InlineData("unsupported")]
    public async Task FaultRetainsOriginal(string fault)
    {
        var docker = new StatefulDocker();
        if (fault == "unhealthy") docker.Health = "unhealthy";
        if (fault == "mount") docker.LoseMount = true;
        if (fault == "changedImage") docker.CreatedImage = "sha256:" + new string('b', 64);
        if (fault == "rename") docker.FailRenameAfterEffect = true;
        if (fault == "unknownImage") docker.Image = null;
        if (fault == "unsupported") docker.Containers["old-id"].Mounts![0].Type = "tmpfs";
        var engine = Engine(docker);
        var job = await engine.StartDeploymentAsync("web", "manual_ui", "test");
        await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(10));
        Assert.Equal(fault is "unknownImage" or "unsupported" ? "failed" : "rolled_back", job.Status);
        if (job.Status == "failed") Assert.Equal(0, docker.Stops);
        Assert.Equal("old-id", Assert.Single(docker.Containers).Key);
        Assert.True(docker.Containers["old-id"].State!.Running);
        Assert.Equal("/web", docker.Containers["old-id"].Name);
    }

    [Theory]
    [InlineData("/data/alt", false)]
    [InlineData("/data/alt/deep", false)]
    [InlineData("/database", true)]
    [InlineData(null, true)]
    public async Task NewMountCannotHideExistingData(string? addedTarget, bool allowed)
    {
        var docker = new StatefulDocker { AddedTarget = addedTarget };
        docker.Containers["old-id"].Mounts!.Add(new() { Type = "volume", Name = "nested", Destination = "/data/existing" });
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        var engine = Engine(docker);
        var job = await engine.StartDeploymentAsync("web", "manual_ui", "test");
        await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(10));
        Assert.Equal(allowed ? "success" : "rolled_back", job.Status);
        Assert.Equal(allowed, docker.ReplacementStarted);
        Assert.Equal(allowed ? "new-id" : "old-id", Assert.Single(docker.Containers).Key);
    }

    [Theory]
    [InlineData("healthy", "rolled_back")]
    [InlineData("unhealthy", "failed")]
    public async Task RollbackWaitsForOriginalHealth(string status, string expected)
    {
        var docker = new StatefulDocker { LoseMount = true };
        docker.Containers["old-id"].State!.Health = new() { Status = "healthy" };
        docker.RestoreHealth.Enqueue("starting");
        docker.RestoreHealth.Enqueue("starting");
        docker.RestoreHealth.Enqueue(status);
        var engine = Engine(docker);
        var job = await engine.StartDeploymentAsync("web", "manual_ui", "test");
        await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(10));
        Assert.Empty(docker.RestoreHealth);
        Assert.Equal(expected, job.Status);
        Assert.Equal("old-id", Assert.Single(docker.Containers).Key);
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("renamed")]
    [InlineData("stopped")]
    [InlineData("backup")]
    [InlineData("restarted")]
    [InlineData("started-at")]
    [InlineData("oom")]
    [InlineData("health-lost")]
    public async Task CleanupPreservesBackupIfStateChangesAfterHandoff(string change)
    {
        var docker = new StatefulDocker();
        var swap = new ContainerReplacement(docker, docker.Containers["old-id"]);
        await swap.ReplaceAsync("app:latest", docker.Image!, () => Task.CompletedTask, "test");
        if (change == "restarted") docker.Containers["new-id"].RestartCount = 1;
        if (change == "started-at") docker.Containers["new-id"].State!.StartedAt = "changed";
        if (change == "oom") docker.Containers["new-id"].State!.OOMKilled = true;
        if (change == "health-lost") docker.Containers["new-id"].State!.Health = null;
        if (change == "lost") docker.Containers.Remove("new-id");
        if (change == "renamed") docker.Containers["new-id"].Name = "/other";
        if (change == "stopped") docker.Containers["new-id"].State!.Running = false;
        if (change == "backup") docker.Containers["old-id"].Name = "/other";
        await Assert.ThrowsAsync<InvalidOperationException>(swap.RetireBackupAsync);
        Assert.Empty(docker.Deleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-volume")]
    public async Task ExplicitMountResolvesAnonymousSourceOnly(string? source)
    {
        var docker = new StatefulDocker();
        docker.Containers["old-id"].HostConfig!.Mounts =
        [
            JsonSerializer.SerializeToElement(new
            {
                Type = "volume", Target = "/data", Source = source, ReadOnly = true,
                VolumeOptions = new { NoCopy = true }
            })
        ];
        var engine = Engine(docker);
        var job = await engine.StartDeploymentAsync("web", "manual_ui", "test");
        await engine.WaitForCompletionAsync(job.Id, TimeSpan.FromSeconds(10));
        if (!string.IsNullOrEmpty(source))
        {
            Assert.Equal("failed", job.Status);
            Assert.Equal(0, docker.Stops);
            return;
        }
        Assert.Equal("success", job.Status);
        var spec = Assert.Single(docker.Request!.HostConfig!.Mounts!);
        Assert.Equal("archive", spec.GetProperty("Source").GetString());
        Assert.True(spec.GetProperty("ReadOnly").GetBoolean());
        Assert.True(spec.GetProperty("VolumeOptions").GetProperty("NoCopy").GetBoolean());
        Assert.Empty(docker.Request.HostConfig.Binds!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyRouteCarriesReadonlyMountAndState(bool running)
    {
        var docker = new StatefulDocker();
        docker.Containers["old-id"].State!.Running = running;
        var svc = new DockerService(docker, NullLogger<DockerService>.Instance, null, deploymentEngine: Engine(docker));
        var result = await svc.RecreateContainerAsync("web");
        Assert.True(result.Success);
        Assert.Equal("old-id", Assert.Single(docker.Deleted));
        Assert.Equal(running, docker.Containers["new-id"].State!.Running);
        Assert.Contains("archive:/data:ro", JsonSerializer.Serialize(docker.Request, CorvusJsonSerializerContext.Default.DockerContainerCreateRequest));
    }
}
