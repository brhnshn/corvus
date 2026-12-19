using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Models.Deployments;
using Corvus.Api.Services;
using Corvus.Api.Services.Deployments;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class DeploymentAuditTests
{
    private class MockDeploymentHttpClient : DockerServiceTests.FakeDockerHttpClient
    {
        public bool WithMount;
        private string _oldName = "/my-service";
        private bool _oldRunning = true;
        public DockerContainerCreateRequest? Sent;
        public List<string> DeleteTargets = new();
        public bool ShouldPullFail { get; set; }
        public bool ShouldStartCrash { get; set; }
        public bool ShouldStartFail { get; set; }
        public int PullCount { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public int RenameCount { get; private set; }
        public int DeleteCount { get; private set; }

        public override Task<DockerContainerInspectInfo?> InspectContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            if (containerId.Contains("invalid") || containerId.Contains("new_web") || containerId.Contains("mcp_everything")) return Task.FromResult<DockerContainerInspectInfo?>(null);

            if (containerId.Contains("dead_container"))
            {
                return Task.FromResult<DockerContainerInspectInfo?>(new DockerContainerInspectInfo
                {
                    Id = "dead_container_id",
                    Name = "/dead_container",
                    State = new DockerContainerState { Running = false, Status = "created" }
                });
            }

            if (containerId.Contains("corvus"))
            {
                return Task.FromResult<DockerContainerInspectInfo?>(new DockerContainerInspectInfo
                {
                    Id = containerId == "my-service" ? "old-real-id" : containerId,
                    Name = "/corvus-api",
                    Image = "ghcr.io/corvus/corvus:latest",
                    Config = new DockerContainerConfig
                    {
                        Image = "ghcr.io/corvus/corvus:latest",
                        Env = new List<string> { "CORVUS_PORT=8090" }
                    },
                    State = new DockerContainerState { Running = true }
                });
            }

            var info = new DockerContainerInspectInfo
            {
                Id = containerId == "my-service" ? "old-real-id" : containerId,
                Name = containerId == "old-real-id" ? _oldName : "/my-service",
                Image = containerId == "new_created_container_id" ? "sha256:new789" : "sha256:current123",
                HostConfig = new DockerHostConfig(),
                Mounts = WithMount ? [new DockerMountInfo { Type = "volume", Name = "auditvolume", Destination = "/data", RW = true }] : null,
                Config = new DockerContainerConfig
                {
                    Image = "redis:7-alpine"
                },
                State = new DockerContainerState
                {
                    Running = containerId == "old-real-id" ? _oldRunning : !(ShouldStartCrash && containerId == "new_created_container_id"),
                    ExitCode = ShouldStartCrash && containerId == "new_created_container_id" ? 1 : 0
                }
            };
            return Task.FromResult<DockerContainerInspectInfo?>(info);
        }

        public override Task<bool> PullImageProgressAsync(string imageName, Func<string, Task>? onLogChunk = null, CancellationToken cancellationToken = default)
        {
            PullCount++;
            if (ShouldPullFail) return Task.FromResult(false);

            onLogChunk?.Invoke("Layer 1: Downloaded\n");
            onLogChunk?.Invoke("Digest: sha256:new789\n");
            return Task.FromResult(true);
        }

        public override Task<DockerActionResult> StopContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            StopCount++;
            if (containerId == "old-real-id") _oldRunning = false;
            return Task.FromResult(new DockerActionResult(true, "Stopped"));
        }

        public override Task<DockerActionResult> RenameContainerAsync(string containerId, string newName, CancellationToken cancellationToken = default)
        {
            RenameCount++;
            if (containerId == "old-real-id") _oldName = "/" + newName;
            return Task.FromResult(new DockerActionResult(true, "Renamed"));
        }

        public override Task<DockerContainerCreateResponse?> CreateContainerAsync(string? name, DockerContainerCreateRequest request, CancellationToken cancellationToken = default)
        {
            Sent = request;
            return Task.FromResult<DockerContainerCreateResponse?>(new DockerContainerCreateResponse { Id = "new_created_container_id" });
        }

        public override Task<DockerActionResult> StartContainerAsync(string containerId, CancellationToken cancellationToken = default)
        {
            StartCount++;
            if (containerId == "old-real-id") _oldRunning = true;
            if (ShouldStartFail)
            {
                return Task.FromResult(new DockerActionResult(false, "Bind for 0.0.0.0:3001 failed: port is already allocated"));
            }
            return Task.FromResult(new DockerActionResult(true, "Started"));
        }

        public override Task<DockerActionResult> DeleteContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken cancellationToken = default)
        {
            DeleteCount++; DeleteTargets.Add(containerId);
            return Task.FromResult(new DockerActionResult(true, "Deleted"));
        }

        public override Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<DockerImageInspectInfo?>(new DockerImageInspectInfo { Id = "sha256:new789" });
        }
    }

    private class MockDeploymentRepo : IDeploymentRepository
    {
        public bool FailLive, FailCreate;
        public readonly Dictionary<string, DeploymentRecord> Records = new();

        public Task CreateAsync(DeploymentRecord record)
        {
            if (FailCreate) throw new IOException("simulated DB create failure");
            Records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task UpdateStepAsync(string id, string step)
        {
            if (FailLive && step=="live") throw new IOException("simulated DB live failure");
            if (Records.TryGetValue(id, out var r))
            {
                r.CurrentStep = step;
                if (r.Status == "pending") r.Status = "in_progress";
            }
            return Task.CompletedTask;
        }

        public Task CompleteAsync(string id, string status, string? newDigest, long durationMs, string? error, string? logOutput)
        {
            if (Records.TryGetValue(id, out var r))
            {
                r.Status = status;
                r.NewDigest = newDigest;
                r.DurationMs = durationMs;
                r.ErrorMessage = error;
                r.LogOutput = logOutput;
            }
            return Task.CompletedTask;
        }

        public Task<DeploymentRecord?> GetByIdAsync(string id)
        {
            Records.TryGetValue(id, out var r);
            return Task.FromResult(r);
        }

        public Task<List<DeploymentRecord>> GetRecentDeploymentsAsync(string? targetId = null, int limit = 50)
        {
            return Task.FromResult(Records.Values.ToList());
        }

        public Task CleanupStaleDeploymentsAsync()
        {
            foreach (var r in Records.Values)
            {
                if (r.Status == "pending" || r.Status == "in_progress")
                {
                    r.Status = "failed";
                    r.CurrentStep = "failed";
                }
            }
            return Task.CompletedTask;
        }
    }

    private class MockBroadcaster : IEventBroadcaster
    {
        public readonly List<(string Type, string Json)> Broadcasts = new();

        public void Broadcast(string eventType, string payloadJson)
        {
            Broadcasts.Add((eventType, payloadJson));
        }

        public async IAsyncEnumerable<ServerEventDto> SubscribeAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            yield break;
        }
    }


    [Fact]
    public async Task Audit_DeployByName_CleanupMustUseInspectedId()
    {
        var client = new MockDeploymentHttpClient();
        var engine = new DeploymentEngine(client, new MockDeploymentRepo(), new DeploymentLockManager(), new MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        var run = await engine.StartDeploymentAsync("my-service", "manual_ui", "test");
        await engine.WaitForCompletionAsync(run.Id, TimeSpan.FromSeconds(15));
        Assert.Equal("success", run.Status);
        Assert.Equal("old-real-id", Assert.Single(client.DeleteTargets));
    }

    [Fact]
    public async Task Audit_LiveWriteFailure_MustNotDeleteBoth()
    {
        var client = new MockDeploymentHttpClient();
        var repo = new MockDeploymentRepo {FailLive = true};
        var engine = new DeploymentEngine(client, repo, new DeploymentLockManager(), new MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        var run = await engine.StartDeploymentAsync("old-real-id", "manual_ui", "test");
        await engine.WaitForCompletionAsync(run.Id, TimeSpan.FromSeconds(15));
        Assert.Empty(client.DeleteTargets);
        Assert.False(client.DeleteTargets.Contains("old-real-id") && client.DeleteTargets.Contains("new_created_container_id"), string.Join(" -> ",client.DeleteTargets));
    }

    [Fact]
    public async Task Audit_FirstWriteFailure_MustReleaseLock()
    {
        var locks = new DeploymentLockManager();
        var engine = new DeploymentEngine(new MockDeploymentHttpClient(), new MockDeploymentRepo {FailCreate=true}, locks, new MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        await Assert.ThrowsAsync<IOException>(()=>engine.StartDeploymentAsync("old-real-id","manual_ui","test"));
        Assert.False(locks.IsLocked("old-real-id"));
        Assert.False(locks.IsLocked("name:my-service"));
    }

    [Fact]
    public async Task Audit_MountOnly_MustPreserveOrRefuseBeforeStop()
    {
        var client = new MockDeploymentHttpClient { WithMount = true };
        var engine = new DeploymentEngine(client, new MockDeploymentRepo(), new DeploymentLockManager(), new MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        var run = await engine.StartDeploymentAsync("old-real-id", "manual_ui", "test");
        await engine.WaitForCompletionAsync(run.Id, TimeSpan.FromSeconds(15));
        if (client.StopCount == 0 && run.Status != "success") return;
        var body = System.Text.Json.JsonSerializer.Serialize(client.Sent);
        Assert.True(body.Contains("auditvolume") && body.Contains("/data"),
            $"status={run.Status}, stops={client.StopCount}, create={client.Sent != null}, volume={body.Contains("auditvolume")}, target={body.Contains("/data")}");
    }
}
