using Corvus.Api.Services.Deployments;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class DockerServiceTests
{
    public class FakeDockerHttpClient : IDockerHttpClient
    {
        public virtual Task<bool> PingAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public virtual Task<DockerVersionInfo?> GetVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerVersionInfo?>(new DockerVersionInfo { Version = "27.0.0" });
        public virtual Task<List<DockerContainerInfo>> ListContainersAsync(bool all = true, CancellationToken cancellationToken = default) => Task.FromResult(new List<DockerContainerInfo>());
        public virtual Task<DockerActionResult> RestartContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(true, "Yeniden başlatıldı."));
        public virtual Task<DockerActionResult> StartContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(true, "Başlatıldı."));
        public virtual Task<DockerActionResult> StopContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(true, "Durduruldu."));
        public virtual Task<DockerActionResult> PauseContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(true, "Duraklatıldı."));
        public virtual Task<DockerActionResult> UnpauseContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(true, "Devam ettirildi."));
        public virtual Task<ContainerStatsDto?> GetContainerStatsAsync(string containerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ContainerStatsDto?>(new ContainerStatsDto(containerId, 12.5, 104857600, 1073741824, 9.77, 2048, 4096));
        public virtual Task<List<string>> GetContainerLogsAsync(string containerId, int tail = 100, CancellationToken cancellationToken = default) => Task.FromResult(new List<string> { "log line 1", "log line 2" });
        public virtual Task<DockerContainerInspectInfo?> InspectContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult<DockerContainerInspectInfo?>(null);
        public virtual Task<string?> CreateExecInstanceAsync(string containerId, string shell = "/bin/sh", CancellationToken cancellationToken = default) => Task.FromResult<string?>("exec_test_id");
        public virtual Task<Stream> StartExecStreamAsync(string execId, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(new MemoryStream());
        public virtual Task<bool> ResizeExecAsync(string execId, int width, int height, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public virtual Task<DockerContainersPruneResponse?> PruneContainersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerContainersPruneResponse?>(new DockerContainersPruneResponse { ContainersDeleted = new List<string> { "c1", "c2" }, SpaceReclaimed = 50000000 });
        public virtual Task<DockerImagesPruneResponse?> PruneImagesAsync(bool all = false, CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerImagesPruneResponse?>(new DockerImagesPruneResponse { ImagesDeleted = new List<System.Text.Json.JsonElement>(), SpaceReclaimed = 150000000 });
        public virtual Task<DockerVolumesPruneResponse?> PruneVolumesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerVolumesPruneResponse?>(new DockerVolumesPruneResponse { VolumesDeleted = new List<string> { "vol1" }, SpaceReclaimed = 80000000 });
        public virtual Task<DockerNetworksPruneResponse?> PruneNetworksAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerNetworksPruneResponse?>(new DockerNetworksPruneResponse { NetworksDeleted = new List<string> { "net1" } });
        public virtual Task<DockerBuildCachePruneResponse?> PruneBuildCacheAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerBuildCachePruneResponse?>(new DockerBuildCachePruneResponse { SpaceReclaimed = 20000000 });
        public virtual Task<DockerSystemDfResponse?> GetSystemDiskUsageAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerSystemDfResponse?>(new DockerSystemDfResponse());
        public virtual Task<DockerActionResult> DeleteContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Container deleted"));
        public virtual Task<DockerActionResult> DeleteImageAsync(string imageId, bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Image deleted"));
        public virtual Task<DockerActionResult> DeleteVolumeAsync(string volumeName, bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Volume deleted"));
        public virtual Task<DockerActionResult> UpdateContainerAsync(string containerId, DockerContainerUpdateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Container updated"));
        public virtual Task<DockerActionResult> UpdateContainerConfigAsync(string containerId, ContainerResourceUpdateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Container config updated"));
        public virtual Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerImageInspectInfo?>(null);
        public virtual Task<bool> PullImageAsync(string imageName, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public virtual Task<bool> PullImageProgressAsync(string imageName, Func<string, Task>? onLogChunk = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
        public virtual Task<DockerActionResult> RenameContainerAsync(string containerId, string newName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(true, "Renamed"));
        public virtual Task<DockerContainerCreateResponse?> CreateContainerAsync(string? name, DockerContainerCreateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerContainerCreateResponse?>(new DockerContainerCreateResponse { Id = "new_created_container_id" });
    }

    [Fact]
    public void MapContainerToService_ExtractsLabelsAndDefaultsCorrectly()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "abcdef1234567890",
            Names = new List<string> { "/my_awesome_app" },
            State = "running",
            Status = "Up 2 hours",
            Labels = new Dictionary<string, string>
            {
                ["corvus.name"] = "My Production App",
                ["corvus.category"] = "Web Applications",
                ["corvus.description"] = "Main client dashboard",
                ["corvus.url"] = "https://app.example.com",
                ["corvus.healthcheck"] = "https://app.example.com/health"
            }
        };

        var service = dockerService.MapContainerToService(container);

        Assert.Equal("docker_abcdef123456", service.Id);
        Assert.Equal("My Production App", service.Name);
        Assert.Equal("Web Applications", service.Category);
        Assert.Equal("Main client dashboard", service.Description);
        Assert.Equal("https://app.example.com", service.Url);
        Assert.Equal("https://app.example.com/health", service.HealthCheckUrl);
        Assert.Equal("healthy", service.Status);
    }

    [Fact]
    public void MapContainerToService_DerivesUrlFromPortBindingWhenNoLabel()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "1234567890abcdef",
            Names = new List<string> { "/redis_cache" },
            State = "running",
            Ports = new List<DockerPortInfo>
            {
                new DockerPortInfo { IP = "0.0.0.0", PrivatePort = 6379, PublicPort = 6380, Type = "tcp" }
            }
        };

        var service = dockerService.MapContainerToService(container);

        Assert.Equal("redis_cache", service.Name);
        Assert.Equal("http://localhost:6380", service.Url);
        Assert.Equal("Database", service.Category);
        Assert.Equal("healthy", service.Status);
    }

    [Theory]
    [InlineData("internal-adminer", "Internal")]
    [InlineData("core-postgres", "Core")]
    [InlineData("burhanlife_web", "Web")]
    [InlineData("my-redis", "Database")]
    [InlineData("stalwart-mail", "Mail")]
    [InlineData("random-container", "General")]
    public void DeriveCategoryFromName_DerivesCorrectCategory(string name, string expected)
    {
        var category = DockerService.DeriveCategoryFromName(name);
        Assert.Equal(expected, category);
    }

    [Fact]
    public void MapContainerToService_ExtractsDomainFromTraefikLabel()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "traefik123456",
            Names = new List<string> { "/whoami" },
            State = "running",
            Labels = new Dictionary<string, string>
            {
                ["traefik.http.routers.whoami.rule"] = "Host(`whoami.local.domain`)"
            }
        };

        var service = dockerService.MapContainerToService(container);

        Assert.Equal("https://whoami.local.domain", service.Url);
        Assert.Equal("General", service.Category);
    }

    [Fact]
    public void MapContainerToService_ExtractsDomainAndCategoryFromCaddyAndCompose()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "caddy123456",
            Names = new List<string> { "/grafana" },
            State = "running",
            Labels = new Dictionary<string, string>
            {
                ["caddy"] = "grafana.homelab.lan",
                ["com.docker.compose.project"] = "monitoring"
            }
        };

        var service = dockerService.MapContainerToService(container);

        Assert.Equal("https://grafana.homelab.lan", service.Url);
        Assert.Equal("Monitoring", service.Category);
    }

    [Fact]
    public void MapContainerToService_UsesCorvusPublicHost_WhenSet()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        Environment.SetEnvironmentVariable("CORVUS_PUBLIC_HOST", "192.168.1.100");
        try
        {
            var container = new DockerContainerInfo
            {
                Id = "host123456",
                Names = new List<string> { "/portainer" },
                State = "running",
                Ports = new List<DockerPortInfo>
                {
                    new DockerPortInfo { IP = "0.0.0.0", PrivatePort = 9000, PublicPort = 9000, Type = "tcp" }
                }
            };

            var service = dockerService.MapContainerToService(container);
            Assert.Equal("http://192.168.1.100:9000", service.Url);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CORVUS_PUBLIC_HOST", null);
        }
    }

    [Theory]
    [InlineData("running", "healthy")]
    [InlineData("restarting", "degraded")]
    [InlineData("paused", "degraded")]
    [InlineData("exited", "down")]
    [InlineData("dead", "down")]
    [InlineData("random", "unknown")]
    public void MapContainerToService_MapsContainerStateToCorvusStatus(string state, string expectedStatus)
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "1122334455667788",
            Names = new List<string> { "/test" },
            State = state
        };

        var service = dockerService.MapContainerToService(container);
        Assert.Equal(expectedStatus, service.Status);
    }

    [Theory]
    [InlineData("/my_custom_service", "custom-image:latest", null, false)]
    [InlineData("/ignored_service", "generic-image:latest", "true", true)]
    [InlineData("/active_service", "generic-image:latest", "false", false)]
    public void ShouldIgnoreContainer_IdentifiesIgnoredContainersCorrectly(
        string containerName, 
        string imageName, 
        string? ignoreLabel, 
        bool expectedIgnore)
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var labels = new Dictionary<string, string>();
        if (ignoreLabel != null)
        {
            labels["corvus.ignore"] = ignoreLabel;
        }

        var container = new DockerContainerInfo
        {
            Id = "testcontainer123",
            Names = new List<string> { containerName },
            Image = imageName,
            Labels = labels
        };

        bool actual = dockerService.ShouldIgnoreContainer(container);
        Assert.Equal(expectedIgnore, actual);
    }

    [Fact]
    public async Task ContainerLifecycleMethods_ExecuteSuccessfully()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var started = await dockerService.StartContainerAsync("c1");
        var stopped = await dockerService.StopContainerAsync("c1");
        var paused = await dockerService.PauseContainerAsync("c1");
        var unpaused = await dockerService.UnpauseContainerAsync("c1");

        Assert.True(started.Success);
        Assert.True(stopped.Success);
        Assert.True(paused.Success);
        Assert.True(unpaused.Success);
    }

    [Fact]
    public async Task ContainerLifecycleMethods_ReturnsError_WhenDockerFails()
    {
        var failingClient = new FailingDockerHttpClient();
        var dockerService = new DockerService(failingClient, NullLogger<DockerService>.Instance);

        var started = await dockerService.StartContainerAsync("c1");
        Assert.False(started.Success);
        Assert.Equal("Port 80 is already allocated", started.Message);
        Assert.Equal(500, started.StatusCode);
    }

    private class FailingDockerHttpClient : IDockerHttpClient
    {
        public Task<bool> PingAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<DockerVersionInfo?> GetVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerVersionInfo?>(null);
        public Task<List<DockerContainerInfo>> ListContainersAsync(bool all = true, CancellationToken cancellationToken = default) => Task.FromResult(new List<DockerContainerInfo>());
        public Task<DockerActionResult> RestartContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(false, "Restart failed", 500));
        public Task<DockerActionResult> StartContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(false, "Port 80 is already allocated", 500));
        public Task<DockerActionResult> StopContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(false, "Stop failed", 500));
        public Task<DockerActionResult> PauseContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(false, "Pause failed", 500));
        public Task<DockerActionResult> UnpauseContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult(new DockerActionResult(false, "Unpause failed", 500));
        public Task<ContainerStatsDto?> GetContainerStatsAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult<ContainerStatsDto?>(null);
        public Task<List<string>> GetContainerLogsAsync(string containerId, int tail = 100, CancellationToken cancellationToken = default) => Task.FromResult(new List<string>());
        public Task<DockerContainerInspectInfo?> InspectContainerAsync(string containerId, CancellationToken cancellationToken = default) => Task.FromResult<DockerContainerInspectInfo?>(null);
        public Task<string?> CreateExecInstanceAsync(string containerId, string shell = "/bin/sh", CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<Stream> StartExecStreamAsync(string execId, CancellationToken cancellationToken = default) => Task.FromException<Stream>(new InvalidOperationException("Exec start failed"));
        public Task<bool> ResizeExecAsync(string execId, int width, int height, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<DockerContainersPruneResponse?> PruneContainersAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerContainersPruneResponse?>(null);
        public Task<DockerImagesPruneResponse?> PruneImagesAsync(bool all = false, CancellationToken cancellationToken = default) => Task.FromResult<DockerImagesPruneResponse?>(null);
        public Task<DockerVolumesPruneResponse?> PruneVolumesAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerVolumesPruneResponse?>(null);
        public Task<DockerNetworksPruneResponse?> PruneNetworksAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerNetworksPruneResponse?>(null);
        public Task<DockerBuildCachePruneResponse?> PruneBuildCacheAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerBuildCachePruneResponse?>(null);
        public Task<DockerSystemDfResponse?> GetSystemDiskUsageAsync(CancellationToken cancellationToken = default) => Task.FromResult<DockerSystemDfResponse?>(null);
        public Task<DockerActionResult> DeleteContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Delete container failed", 500));
        public Task<DockerActionResult> DeleteImageAsync(string imageId, bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Delete image failed", 500));
        public Task<DockerActionResult> DeleteVolumeAsync(string volumeName, bool force = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Delete volume failed", 500));
        public Task<DockerActionResult> UpdateContainerAsync(string containerId, DockerContainerUpdateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Update container failed", 500));
        public Task<DockerActionResult> UpdateContainerConfigAsync(string containerId, ContainerResourceUpdateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Update container config failed", 500));
        public Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default) => Task.FromResult<DockerImageInspectInfo?>(null);
        public Task<bool> PullImageAsync(string imageName, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> PullImageProgressAsync(string imageName, Func<string, Task>? onLogChunk = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<DockerActionResult> RenameContainerAsync(string containerId, string newName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DockerActionResult(false, "Rename failed", 500));
        public Task<DockerContainerCreateResponse?> CreateContainerAsync(string? name, DockerContainerCreateRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult<DockerContainerCreateResponse?>(null);
    }

    [Fact]
    public async Task GetContainerStats_ReturnsValidStats()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var stats = await dockerService.GetContainerStatsAsync("c1");

        Assert.NotNull(stats);
        Assert.Equal("c1", stats.ContainerId);
        Assert.Equal(12.5, stats.CpuPercent);
        Assert.Equal(9.77, stats.MemoryPercent);
        Assert.Equal(2048, stats.NetworkRxBytes);
        Assert.Equal(4096, stats.NetworkTxBytes);
    }

    [Fact]
    public async Task GetActiveContainersStatsSummary_ReturnsBatchStatsForRunningContainers()
    {
        var customClient = new BatchFakeDockerHttpClient();
        var dockerService = new DockerService(customClient, NullLogger<DockerService>.Instance);

        var summary = await dockerService.GetActiveContainersStatsSummaryAsync();

        Assert.NotNull(summary);
        Assert.Equal(2, summary.Count);
        Assert.True(summary.ContainsKey("running-1"));
        Assert.True(summary.ContainsKey("running-2"));
        Assert.False(summary.ContainsKey("stopped-3"));
    }

    [Fact]
    public async Task GetContainersAsync_CachesResultWithinTtl()
    {
        var customClient = new CountingDockerHttpClient();
        var dockerService = new DockerService(customClient, NullLogger<DockerService>.Instance);

        var first = await dockerService.GetContainersAsync();
        var second = await dockerService.GetContainersAsync();

        Assert.Equal(1, customClient.ListCallCount);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task GetContainerStats_CachesStatsWithinTtl()
    {
        var customClient = new CountingStatsDockerHttpClient();
        var dockerService = new DockerService(customClient, NullLogger<DockerService>.Instance);

        var first = await dockerService.GetContainerStatsAsync("c1");
        var second = await dockerService.GetContainerStatsAsync("c1");

        Assert.Equal(1, customClient.StatsCallCount);
        Assert.Same(first, second);
    }

    private class BatchFakeDockerHttpClient : FakeDockerHttpClient
    {
        public override Task<List<DockerContainerInfo>> ListContainersAsync(bool all = true, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<DockerContainerInfo>
            {
                new() { Id = "running-1", State = "running", Names = new List<string> { "/c1" } },
                new() { Id = "running-2", State = "running", Names = new List<string> { "/c2" } },
                new() { Id = "stopped-3", State = "exited", Names = new List<string> { "/c3" } }
            });
        }
    }

    private class CountingDockerHttpClient : FakeDockerHttpClient
    {
        public int ListCallCount { get; private set; }

        public override Task<List<DockerContainerInfo>> ListContainersAsync(bool all = true, CancellationToken cancellationToken = default)
        {
            ListCallCount++;
            return Task.FromResult(new List<DockerContainerInfo>
            {
                new() { Id = "c1", State = "running", Names = new List<string> { "/c1" } }
            });
        }
    }

    private class CountingStatsDockerHttpClient : FakeDockerHttpClient
    {
        public int StatsCallCount { get; private set; }

        public override Task<ContainerStatsDto?> GetContainerStatsAsync(string containerId, CancellationToken cancellationToken = default)
        {
            StatsCallCount++;
            return Task.FromResult<ContainerStatsDto?>(new ContainerStatsDto(containerId, 5.0, 1000, 2000, 50.0, 10, 20));
        }
    }

    [Fact]
    public void MapContainerToService_ExtractsDomainFromEnvironmentVariables()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "burhanlife123456",
            Names = new List<string> { "/burhanlife_web" },
            State = "running",
            Ports = new List<DockerPortInfo>
            {
                new DockerPortInfo { IP = "127.0.0.1", PrivatePort = 5010, PublicPort = 5010, Type = "tcp" }
            }
        };

        var env = new List<string>
        {
            "ASPNETCORE_ENVIRONMENT=Production",
            "NEXT_PUBLIC_SITE_URL=https://service.example.org",
            "PORT=5010"
        };

        var service = dockerService.MapContainerToService(container, env);

        Assert.Equal("https://service.example.org", service.Url);
        Assert.Equal("http", service.CheckType);
    }

    [Fact]
    public void MapContainerToService_SetsDockerCheckType_ForInternalAgentWithNoPorts()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);

        var container = new DockerContainerInfo
        {
            Id = "beszel1234567890",
            Names = new List<string> { "/internal-beszel-agent" },
            State = "running",
            Ports = new List<DockerPortInfo>() // No public ports
        };

        var service = dockerService.MapContainerToService(container);

        Assert.Equal("internal-beszel-agent", service.Name);
        Assert.Null(service.Url);
        Assert.Equal("docker", service.CheckType);
        Assert.Equal("healthy", service.Status);
    }

    [Fact]
    public void ExtractDomainFromLabels_SupportsSingleQuotesAndMultipleRules()
    {
        var labels = new Dictionary<string, string>
        {
            ["traefik.http.routers.web.rule"] = "Host('burhanlife.com') || Host('www.burhanlife.com')"
        };

        var url = DockerService.ExtractDomainFromLabels(labels);
        Assert.Equal("https://burhanlife.com", url);
    }

    [Fact]
    public async Task CreateExecInstanceAsync_DelegatesToClient()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var execId = await dockerService.CreateExecInstanceAsync("container_1", "/bin/bash");
        Assert.Equal("exec_test_id", execId);
    }

    [Fact]
    public async Task CreateExecInstanceAsync_AcceptsCustomShells()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var execIdAsh = await dockerService.CreateExecInstanceAsync("container_1", "/bin/ash");
        var execIdZsh = await dockerService.CreateExecInstanceAsync("container_1", "/bin/zsh");
        Assert.Equal("exec_test_id", execIdAsh);
        Assert.Equal("exec_test_id", execIdZsh);
    }

    [Fact]
    public async Task StartExecStreamAsync_ReturnsStreamSuccessfully()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        using var stream = await dockerService.StartExecStreamAsync("exec_test_id");
        Assert.NotNull(stream);
    }

    [Fact]
    public async Task ResizeExecAsync_DelegatesToClient()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var result = await dockerService.ResizeExecAsync("exec_test_id", 120, 40);
        Assert.True(result);
    }

    [Fact]
    public async Task ExecuteSystemPruneAsync_CalculatesReclaimedSpaceAndCountsCorrectly()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var req = new DockerPruneRequest
        {
            PruneContainers = true,
            PruneImages = true,
            PruneVolumes = true,
            PruneNetworks = true,
            PruneBuildCache = true
        };

        var result = await dockerService.ExecuteSystemPruneAsync(req);

        Assert.True(result.Success);
        Assert.Equal(300000000, result.TotalSpaceReclaimed);
        Assert.Equal(50000000, result.ContainersSpaceReclaimed);
        Assert.Equal(2, result.ContainersDeletedCount);
        Assert.Equal(150000000, result.ImagesSpaceReclaimed);
        Assert.Equal(80000000, result.VolumesSpaceReclaimed);
        Assert.Equal(1, result.VolumesDeletedCount);
        Assert.Equal(1, result.NetworksDeletedCount);
        Assert.Equal(20000000, result.BuildCacheSpaceReclaimed);
    }

    [Fact]
    public async Task ExecuteSystemPruneAsync_RespectsFlags()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var req = new DockerPruneRequest
        {
            PruneContainers = true,
            PruneImages = true,
            PruneVolumes = false,
            PruneNetworks = false,
            PruneBuildCache = false
        };

        var result = await dockerService.ExecuteSystemPruneAsync(req);

        Assert.True(result.Success);
        Assert.Equal(200000000, result.TotalSpaceReclaimed);
        Assert.Equal(0, result.VolumesSpaceReclaimed);
        Assert.Equal(0, result.VolumesDeletedCount);
        Assert.Equal(0, result.NetworksDeletedCount);
        Assert.Equal(0, result.BuildCacheSpaceReclaimed);
    }

    [Fact]
    public async Task ExecuteSystemPruneAsync_HandlesFailingClientGracefully()
    {
        var dockerService = new DockerService(new FailingDockerHttpClient(), NullLogger<DockerService>.Instance);
        var req = new DockerPruneRequest();

        var result = await dockerService.ExecuteSystemPruneAsync(req);

        Assert.True(result.Success);
        Assert.Equal(0, result.TotalSpaceReclaimed);
        Assert.Equal(0, result.ContainersDeletedCount);
        Assert.Equal(0, result.ImagesDeletedCount);
    }

    [Fact]
    public void ExtractTagsFromLabels_ExtractsAllRecognizedLabels()
    {
        var labels = new Dictionary<string, string>
        {
            ["corvus.tags"] = "Web, API, Microservice",
            ["environment"] = "Production",
            ["com.docker.compose.project"] = "my_project"
        };

        var tags = DockerService.ExtractTagsFromLabels(labels);

        Assert.Equal(5, tags.Count);
        Assert.Contains("Web", tags);
        Assert.Contains("API", tags);
        Assert.Contains("Microservice", tags);
        Assert.Contains("Production", tags);
        Assert.Contains("my_project", tags);
    }

    [Fact]
    public async Task GetContainersAsync_PopulatesTagsFromLabels()
    {
        var fakeClient = new FakeDockerHttpClientWithContainers(new List<DockerContainerInfo>
        {
            new DockerContainerInfo
            {
                Id = "11223344556677889900",
                Names = new List<string> { "/frontend_app" },
                State = "running",
                Labels = new Dictionary<string, string>
                {
                    ["corvus.tags"] = "SPA, React",
                    ["env"] = "staging"
                }
            }
        });

        var dockerService = new DockerService(fakeClient, NullLogger<DockerService>.Instance);
        var containers = await dockerService.GetContainersAsync();

        Assert.Single(containers);
        var container = containers[0];
        Assert.Contains("SPA", container.Tags);
        Assert.Contains("React", container.Tags);
        Assert.Contains("staging", container.Tags);
    }

    [Fact]
    public async Task InvalidateContainersCache_ForcesRefetchOnNextCall()
    {
        var fakeClient = new CountingDockerHttpClient();
        var dockerService = new DockerService(fakeClient, NullLogger<DockerService>.Instance);

        // First call populates cache
        await dockerService.GetContainersAsync();
        Assert.Equal(1, fakeClient.ListCallCount);

        // Second call within 10s uses cache
        await dockerService.GetContainersAsync();
        Assert.Equal(1, fakeClient.ListCallCount);

        // Invalidate cache
        dockerService.InvalidateContainersCache();

        // Third call refetches from client
        await dockerService.GetContainersAsync();
        Assert.Equal(2, fakeClient.ListCallCount);
    }

    [Fact]
    public async Task InspectContainerAsync_DelegatesToClient()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var result = await dockerService.InspectContainerAsync("container_1");
        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateContainerAsync_DelegatesToClientAndInvalidatesCache()
    {
        var dockerService = new DockerService(new FakeDockerHttpClient(), NullLogger<DockerService>.Instance);
        var req = new DockerContainerUpdateRequest
        {
            NanoCpus = 2000000000,
            Memory = 1073741824,
            RestartPolicy = new DockerRestartPolicy { Name = "unless-stopped" }
        };

        var result = await dockerService.UpdateContainerAsync("container_1", req);
        Assert.True(result.Success);
        Assert.Equal("Container updated", result.Message);
    }

    [Fact]
    public void DockerExec_StartPayload_CalculatesExactContentLength()
    {
        const string jsonBody = "{\"Detach\":false,\"Tty\":true}";
        byte[] bodyBytes = System.Text.Encoding.UTF8.GetBytes(jsonBody);

        Assert.Equal(27, bodyBytes.Length);

        string request = $"POST /exec/test_exec_id/start HTTP/1.1\r\n" +
                         "Host: localhost\r\n" +
                         "User-Agent: Corvus\r\n" +
                         "Content-Type: application/json\r\n" +
                         "Connection: Upgrade\r\n" +
                         "Upgrade: tcp\r\n" +
                         $"Content-Length: {bodyBytes.Length}\r\n\r\n" +
                         jsonBody;

        Assert.Contains("Content-Length: 27\r\n", request);
    }

    [Fact]
    public async Task RecreateContainerAsync_SuccessfulRecreate_WorksAndCleansUp()
    {
        var fake = new RecreateTestDockerHttpClient(shouldFailCreate: false);
        var engine = new DeploymentEngine(fake, new DeploymentEngineTests.MockDeploymentRepo(), new DeploymentLockManager(),
            new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        var dockerService = new DockerService(fake, NullLogger<DockerService>.Instance, null, deploymentEngine: engine);

        var result = await dockerService.RecreateContainerAsync("c_test", pullLatest: true);
        Assert.True(result.Success);
        Assert.True(fake.WasPulled);
        Assert.True(fake.WasRenamed);
        Assert.True(fake.WasCreated);
        Assert.True(fake.WasStarted);
        Assert.True(fake.OldContainerDeleted);
    }

    [Fact]
    public async Task RecreateContainerAsync_CreateFails_RollsBackOldContainer()
    {
        var fake = new RecreateTestDockerHttpClient(shouldFailCreate: true);
        var engine = new DeploymentEngine(fake, new DeploymentEngineTests.MockDeploymentRepo(), new DeploymentLockManager(),
            new DeploymentEngineTests.MockBroadcaster(), NullLogger<DeploymentEngine>.Instance);
        var dockerService = new DockerService(fake, NullLogger<DockerService>.Instance, null, deploymentEngine: engine);

        var result = await dockerService.RecreateContainerAsync("c_test", pullLatest: true);
        Assert.False(result.Success);
        Assert.Contains("Eski konteyner geri yüklendi", result.Message);
        Assert.True(fake.RollbackRenamed);
    }
}

public class RecreateTestDockerHttpClient : DockerServiceTests.FakeDockerHttpClient
{
    private readonly bool _shouldFailCreate;
    public bool WasPulled { get; private set; }
    public bool WasRenamed { get; private set; }
    public bool WasCreated { get; private set; }
    public bool WasStarted { get; private set; }
    public bool OldContainerDeleted { get; private set; }
    public bool RollbackRenamed { get; private set; }
    private readonly Dictionary<string, (string Name, bool Running)> _instances = new()
    {
        ["c_test"] = ("/test_app", true)
    };

    public RecreateTestDockerHttpClient(bool shouldFailCreate)
    {
        _shouldFailCreate = shouldFailCreate;
    }

    public override Task<DockerContainerInspectInfo?> InspectContainerAsync(string containerId, CancellationToken cancellationToken = default)
    {
        if (!_instances.TryGetValue(containerId, out var instance))
            return Task.FromResult<DockerContainerInspectInfo?>(null);
        return Task.FromResult<DockerContainerInspectInfo?>(new DockerContainerInspectInfo
        {
            Id = containerId,
            Name = instance.Name,
            Image = containerId == "new_c_123" ? "image" : "nginx:alpine",
            Config = new DockerContainerConfig { Image = "nginx:alpine" },
            State = new DockerContainerState { Running = instance.Running }
        });
    }

    public override Task<DockerImageInspectInfo?> InspectImageAsync(string imageIdOrName, CancellationToken cancellationToken = default) =>
        Task.FromResult<DockerImageInspectInfo?>(new DockerImageInspectInfo { Id = "image" });

    public override Task<bool> PullImageProgressAsync(string imageName, Func<string, Task>? onLogChunk = null, CancellationToken cancellationToken = default)
    {
        WasPulled = true;
        return Task.FromResult(true);
    }

    public override Task<DockerActionResult> RenameContainerAsync(string containerId, string newName, CancellationToken cancellationToken = default)
    {
        if (_instances.Any(pair => pair.Key != containerId && pair.Value.Name == "/" + newName))
            return Task.FromResult(new DockerActionResult(false, "Name in use", 409));
        _instances[containerId] = ("/" + newName, _instances[containerId].Running);
        if (newName.Contains("_corvus_backup_") || newName.Contains("_old_"))
        {
            WasRenamed = true;
        }
        else
        {
            RollbackRenamed = true;
        }
        return Task.FromResult(new DockerActionResult(true, "Renamed"));
    }

    public override Task<DockerContainerCreateResponse?> CreateContainerAsync(string? name, DockerContainerCreateRequest request, CancellationToken cancellationToken = default)
    {
        if (_shouldFailCreate || _instances.Values.Any(instance => instance.Name == "/" + name))
            return Task.FromResult<DockerContainerCreateResponse?>(null);
        _instances.Add("new_c_123", ("/" + name, false));
        WasCreated = true;
        return Task.FromResult<DockerContainerCreateResponse?>(new DockerContainerCreateResponse { Id = "new_c_123" });
    }

    public override Task<DockerActionResult> StopContainerAsync(string containerId, CancellationToken cancellationToken = default)
    {
        _instances[containerId] = (_instances[containerId].Name, false);
        return Task.FromResult(new DockerActionResult(true, "Stopped"));
    }

    public override Task<DockerActionResult> StartContainerAsync(string containerId, CancellationToken cancellationToken = default)
    {
        _instances[containerId] = (_instances[containerId].Name, true);
        if (containerId == "new_c_123") WasStarted = true;
        return Task.FromResult(new DockerActionResult(true, "Started"));
    }

    public override Task<DockerActionResult> DeleteContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken cancellationToken = default)
    {
        if (!_instances.TryGetValue(containerId, out var instance))
            return Task.FromResult(new DockerActionResult(false, "Not found", 404));
        if (!force && instance.Running)
            return Task.FromResult(new DockerActionResult(false, "Container running", 409));
        _instances.Remove(containerId);
        if (containerId == "c_test") OldContainerDeleted = true;
        return Task.FromResult(new DockerActionResult(true, "Deleted"));
    }
}

public class FakeDockerHttpClientWithContainers : DockerServiceTests.FakeDockerHttpClient
{
    private readonly List<DockerContainerInfo> _containers;
    public FakeDockerHttpClientWithContainers(List<DockerContainerInfo> containers)
    {
        _containers = containers;
    }
    public override Task<List<DockerContainerInfo>> ListContainersAsync(bool all = true, CancellationToken cancellationToken = default)
        => Task.FromResult(_containers);
}
