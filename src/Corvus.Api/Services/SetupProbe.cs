using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Docker;

namespace Corvus.Api.Services;

public sealed class SetupProbe(IDbConnectionFactory db, IDockerHttpClient docker, DiscoveryClock clock,
    IConfiguration configuration)
{
    public async Task<SetupChecks> Run(CancellationToken ct)
    {
        var health = await ReadinessEndpoints.Probe(db,docker,clock,ct,true);
        var readOnly = SystemsEndpoints.IsReadOnlyDocker(configuration["CORVUS_DOCKER_READ_ONLY"],
            DockerEndpoint.ConfiguredValue(configuration));
        var profile = HostTerminalEndpoints.Profile(configuration["CORVUS_SSH_DIRECTORY"],"local-host");
        bool dockerReady = false;
        if (health.DockerAvailable && !readOnly)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try { dockerReady = await docker.CanListContainersAsync(timeout.Token); }
            catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException)
            { ct.ThrowIfCancellationRequested(); }
        }
        return new(dockerReady,health.DatabaseWritable,health.Systemd,
            profile != null,FilesAvailable(ct),DateTimeOffset.UtcNow.ToString("O"),
            configuration["CORVUS_VERSION"] ?? "local","local-host");
    }

    private static bool FilesAvailable(CancellationToken ct)
    {
        var root = Environment.GetEnvironmentVariable("CORVUS_FILE_ROOT");
        if (string.IsNullOrWhiteSpace(root)) return false;
        try { ManagedFiles.Execute(root,new("list",""),ct); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or NotSupportedException) { return false; }
    }
}
