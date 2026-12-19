using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services.Docker;
using Corvus.Api.Services.Uptime;
using Corvus.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Corvus.Api.Tests;

// Konteyner yeniden oluşturulunca (Watchtower, compose up) kullanıcı ayarlarının servise geri bağlanması
// ve Docker keşfinin uptime denetiminin yazdığı durumu ezmemesi
public class HistoryAuditTests : IDisposable
{
    private readonly string _tempDbDir;
    private readonly IDbConnectionFactory _dbFactory;
    private readonly ServicesRepository _repo;

    private const string OldId = "aaaaaaaaaaaa1111111111111111111111111111111111111111111111111111";
    private const string NewId = "bbbbbbbbbbbb2222222222222222222222222222222222222222222222222222";

    public HistoryAuditTests()
    {
        _tempDbDir = Path.Combine(Path.GetTempPath(), "corvus_override_rebind_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDbDir);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:DataDir"] = _tempDbDir })
            .Build();
        _dbFactory = new DbConnectionFactory(config);
        DatabaseMigrator.Migrate(_dbFactory, NullLogger.Instance);
        _repo = new ServicesRepository(_dbFactory);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDbDir)) Directory.Delete(_tempDbDir, recursive: true); } catch { }
    }

    // ContainerDiscoveryService'in DockerService.MapContainerToService ile ürettiği satırın aynısı
    private static Service Discovered(string containerId, string name, string status = "healthy", string? systemId = null) => new()
    {
        Id = $"docker_{containerId[..12]}",
        Source = "docker",
        ContainerId = containerId,
        SystemId = systemId ?? "local-host",
        Name = name,
        Url = "http://localhost:5000",
        Status = status,
        CheckType = "http",
        IsUptimeEnabled = false,
        CreatedAt = DateTime.UtcNow.ToString("o"),
        UpdatedAt = DateTime.UtcNow.ToString("o")
    };

    private Task EnableUptimeAsync(string serviceId, string name) =>
        _repo.UpdateAsync(serviceId, new UpdateServiceRequest(
            Name: name, Description: null, Url: "https://portfolio.example.com/",
            Icon: null, Category: null, HealthCheckUrl: null,
            CheckType: "http", IsPublic: true, IsUptimeEnabled: true));

    private class CapturingDockerHttpTransport : IDockerHttpTransport
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public HttpRequestMessage? CapturedRequest { get; private set; }
        public string? CapturedRequestBody { get; private set; }
        public List<string> CapturedRequestBodies { get; } = new();

        public CapturingDockerHttpTransport(HttpStatusCode statusCode = HttpStatusCode.OK, string responseJson = "{\"Warnings\":[]}")
            : this((req, ct) => Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(responseJson, System.Text.Encoding.UTF8, "application/json")
            }))
        {
        }

        public CapturingDockerHttpTransport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public HttpClient HttpClient => new(new FakeHttpMessageHandler(async (req, ct) =>
        {
            CapturedRequest = req;
            if (req.Content != null)
            {
                CapturedRequestBody = await req.Content.ReadAsStringAsync(ct);
                CapturedRequestBodies.Add(CapturedRequestBody);
            }
            return await _responder(req, ct);
        }))
        {
            BaseAddress = new Uri("http://localhost")
        };

        public Task<Stream> CreateRawDockerStreamAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream());

        public void Dispose() { }
    }

    private class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }


    [Fact]
    public async Task Audit_ListFailure_MustPreserveHistory()
    {
        await _repo.SyncDockerBatchAsync([Discovered(OldId, "portfolio_web")], [OldId]);
        string sid = $"docker_{OldId[..12]}";
        await EnableUptimeAsync(sid,"portfolio_web");
        var uptime = new UptimeRepository(_dbFactory);
        await uptime.InsertAsync(new UptimeCheck { ServiceId = sid, Status = "up", ResponseTimeMs = 12 });
        Assert.Single(await uptime.GetByServiceAsync(sid, "7d"));
        using var transport = new CapturingDockerHttpTransport(HttpStatusCode.ServiceUnavailable);
        var client = new DockerContainerClient(transport, NullLogger<DockerHttpClient>.Instance);
        await Assert.ThrowsAsync<DockerInventoryException>(async () =>
        {
            var result = await client.ListContainersAsync();
            if (result.Count == 0) await _repo.SyncDockerBatchAsync([], []);
        });
        using var empty = new CapturingDockerHttpTransport(HttpStatusCode.OK, "[]");
        Assert.Empty(await new DockerContainerClient(empty, NullLogger<DockerHttpClient>.Instance).ListContainersAsync());
        await _repo.SyncDockerBatchAsync([Discovered(OldId, "portfolio_web")], [OldId]);
        Assert.Single(await uptime.GetByServiceAsync(sid,"7d"));
        await _repo.SyncDockerBatchAsync([], []);
        Assert.Empty(await _repo.GetAllAsync());
        await _repo.SyncDockerBatchAsync([Discovered(NewId, "portfolio_web")], [NewId]);
        Assert.Single(await uptime.GetByServiceAsync($"docker_{NewId[..12]}", "7d"));
    }
}
