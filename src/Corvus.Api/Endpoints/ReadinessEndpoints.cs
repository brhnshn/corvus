using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

public sealed record HubCapabilities(bool DatabaseWritable, bool DockerAvailable,
    DateTimeOffset? LastDiscovery, bool ComposeCli, bool Systemd, bool Journal, bool Ready);

public sealed class DiscoveryClock
{
    private long _last;
    public void Succeeded() => Interlocked.Exchange(ref _last, DateTimeOffset.UtcNow.Ticks);
    public DateTimeOffset? Last => Interlocked.Read(ref _last) is long ticks && ticks != 0
        ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
}

public static class ReadinessEndpoints
{
    internal static bool Ready(bool writable, bool docker, DateTimeOffset? last, DateTimeOffset now) =>
        writable && docker && last.HasValue && last <= now && now - last.Value < TimeSpan.FromMinutes(2);

    internal static async Task<HubCapabilities> Probe(IDbConnectionFactory db, IDockerHttpClient docker,
        DiscoveryClock clock, CancellationToken ct, bool includeTools = false)
    {
        bool writable = false, available = false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var conn = db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandTimeout = 1;
            cmd.CommandText = "BEGIN IMMEDIATE; ROLLBACK;";
            cmd.ExecuteNonQuery();
            writable = true;
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { }
        try { available = await docker.PingAsync(limit.Token); }
        catch (Exception ex) when (ex is IOException or HttpRequestException or OperationCanceledException) { }
        var tools = HostTools.Current;
        if (includeTools)
            await Task.WhenAll(tools.Compose, tools.Systemd, tools.Journal).WaitAsync(ct);
        var last = clock.Last;
        return new(writable, available, last,
            includeTools && await tools.Compose != ComposeCommand.None,
            includeTools && await tools.Systemd, includeTools && await tools.Journal,
            Ready(writable, available, last, DateTimeOffset.UtcNow));
    }

    public static void MapReadinessEndpoints(this WebApplication app)
    {
        app.MapGet("/api/ready", async (IDbConnectionFactory db, IDockerHttpClient docker, DiscoveryClock clock,
            HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var state = await Probe(db, docker, clock, ct);
            return state.Ready
                ? Results.Text(Environment.GetEnvironmentVariable("CORVUS_BUILD") ?? "local")
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        });
        app.MapGet("/api/v1/capabilities", async (IDbConnectionFactory db, IDockerHttpClient docker,
            DiscoveryClock clock, CancellationToken ct) =>
            Results.Json(await Probe(db, docker, clock, ct, includeTools: true), CorvusJsonSerializerContext.Default.HubCapabilities))
            .AddEndpointFilter<CorvusAuthFilter>().RequireAdmin();
    }
}
