using Corvus.Api.BackgroundServices;
using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;
using System.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class DataAuditTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("corvus-data-");
    private readonly TemporaryDatabase _db;
    public DataAuditTests()
    {
        _db = new TemporaryDatabase(Path.Combine(_dir.FullName, "corvus.db"));
        DatabaseMigrator.Migrate(_db, NullLogger.Instance);
        using var conn = _db.CreateConnection();
        ExecuteSql(conn, "INSERT INTO systems(id,name,created_at,updated_at) VALUES ('a','A','t','t')");
        ExecuteSql(conn, "INSERT INTO services(id,name,source,created_at,updated_at) VALUES ('a','A','manual','t','t')");
    }

    private static object? ExecuteSql(IDbConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public async Task Flush_UsesEachMinuteOnce_IncludingOnShutdown()
    {
        var buffer = new TelemetryRingBuffer();
        using var provider = new ServiceCollection().AddSingleton<IDbConnectionFactory>(_db)
            .AddScoped<ISystemMetricRepository,SystemMetricRepository>().BuildServiceProvider();
        using var worker = new MetricsBatchFlusherBackgroundService(buffer, provider, NullLogger<MetricsBatchFlusherBackgroundService>.Instance);
        buffer.Push("a", new SystemTelemetryPoint(600,0,1,1,2,1,2,100,0,0,0,0));
        buffer.Push("a", new SystemTelemetryPoint(660,100,1,1,2,1,2,100,0,0,0,0));
        buffer.UpdateContainers("a", []);
        await worker.FlushBatchAsync();
        await worker.FlushBatchAsync();
        await worker.StopAsync(default);
        var rows = await new SystemMetricRepository(_db).Get1mHistoryAsync("a","1970");
        Assert.Equal(new double[] { 0,100 }, rows.Select(r=>r.CpuPercent));
        Assert.Equal(2,buffer.GetRecentPoints("a").Count);
    }

    [Fact]
    public async Task Rollup_CombinesMinutesWithHistory_KeepingRatesAndRecentWeek()
    {
        var repo = new SystemMetricRepository(_db);
        var now = DateTime.UtcNow.Date;
        SystemMetric1mEntity Sample(DateTime t) => new() {SystemId="a",RecordedAt=t.ToString("o"),CpuPercent=25,NetworkRxBytesSec=100};
        var samples = Enumerable.Range(0,60).Select(i=>Sample(now.AddDays(-9).AddMinutes(i))).ToList();
        samples.Add(Sample(now.AddDays(-5)));
        samples.Add(Sample(now.AddHours(-1)));
        await repo.Insert1mBatchAsync(samples);
        Assert.Equal(0, await repo.Insert1mBatchAsync(samples));
        await repo.AggregateAndPruneRollingMetricsAsync();
        await repo.AggregateAndPruneRollingMetricsAsync();
        Assert.Single(await repo.Get1hHistoryAsync("a","1970"));
        var all = await repo.GetHourlyRatesAsync("a",now.AddDays(-30).ToString("o"));
        Assert.Equal(3,all.Count);
        Assert.All(all, point=>Assert.Equal(100,point.NetworkRxTotal));
        Assert.Equal(2,(await repo.GetHourlyRatesAsync("a",now.AddDays(-7).ToString("o"))).Count);
    }

    [Fact]
    public async Task Inventory_BindsIdsAsOneSqliteParameterAndMatchesExactValues()
    {
        var repo = new SystemRepository(_db);
        var entries = Enumerable.Range(0, 1100).Select(i => new SystemContainerCacheEntity
        {
            ContainerId = $"id-{i}", Name = $"container-{i}", State = "running"
        }).ToList();
        entries.Add(new() { ContainerId = "quoted-\"-ç", Name = "quoted", State = "running" });
        await repo.UpsertContainersCacheAsync("a", entries);
        Assert.Equal(1101, (await repo.GetCachedContainersAsync("a")).Count);
        await repo.UpsertContainersCacheAsync("a", [entries[1], entries[^1]]);
        var remaining = await repo.GetCachedContainersAsync("a");
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, row => row.ContainerId == "id-1");
        Assert.Contains(remaining, row => row.ContainerId == entries[^1].ContainerId);
    }

    [Fact]
    public async Task Inventory_UsesTunnelIdentityAndCanBecomeEmpty()
    {
        var repo = new SystemRepository(_db);
        await repo.UpsertContainersCacheAsync("a",[new() { ContainerId="x", SystemId="other", Name="x", State="running" }]);
        Assert.Equal("a",Assert.Single(await repo.GetCachedContainersAsync("a")).SystemId);
        await repo.UpsertContainersCacheAsync("a",[]);
        Assert.Empty(await repo.GetCachedContainersAsync("a"));
        var before = await repo.GetByIdAsync("a");
        await repo.UpdateStatusAsync("a","online",DateTime.UtcNow.ToString("o"));
        Assert.Equal(0,await repo.UpdateStatusIfUnchangedAsync(before!,"offline"));
    }

    [Fact]
    public async Task Push_RejectsStaleDownDecision()
    {
        var repo = new PushMonitorRepository(_db);
        var monitor = new PushMonitor {Token="test", Status="healthy", LastSeenAt=DateTime.UtcNow.AddDays(-2).ToString("o")};
        await repo.CreateAsync(monitor);
        await repo.RecordPingAsync(monitor.Token);
        Assert.False(await repo.TryMarkOverdueAsync(monitor));
    }

    [Fact]
    public async Task Uptime_RetainsRatioAfterCleanup()
    {
        var repo = new UptimeRepository(_db);
        for(int i=0;i<100;i++)
            await repo.InsertAsync(new() {ServiceId="a",CheckedAt=DateTime.UtcNow.AddDays(-3).ToString("o"),
                Status=i==0?"down":"up",IsTransition=i==0});
        await repo.AggregateDailyStatsAsync();
        await repo.CleanupOldAsync(30);
        var result=await repo.GetSummaryAsync("a","7d");
        Assert.Single(result.Checks);
        Assert.Equal(100,result.TotalChecks);
        Assert.Equal(99,result.UpChecks);
    }

    [Fact]
    public async Task Incident_NormalizedAndRepeatedResolutionKeepsDate()
    {
        var repo = new IncidentRepository(_db);
        var incident = await repo.CreateAsync(new("title","message",Status:" RESOLVED "));
        Assert.NotNull(incident.ResolvedAt);
        await repo.ResolveAsync(incident.Id);
        Assert.Equal(incident.ResolvedAt,(await repo.GetByIdAsync(incident.Id))!.ResolvedAt);
        Assert.False(IncidentFields.Valid("fake","info"));
    }

    [Fact]
    public async Task Backup_RestoresSyntheticDatabaseAndAbortedTransferIsNotSuccess()
    {
        var repo = new BackupRepository(_db);
        var ctx = new DefaultHttpContext();
        using var body = new MemoryStream();
        ctx.Response.Body = body;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BackupEndpoints.DownloadAsync(ctx,_db,repo,new EventBroadcaster(),new CancellationToken(true)));
        Assert.Empty(await repo.GetRecentAsync());
        await BackupEndpoints.DownloadAsync(ctx,_db,repo,new EventBroadcaster(),default);
        Assert.Equal("success",(await repo.GetLatestAsync())!.Status);
        var restored = new TemporaryDatabase(Path.Combine(_dir.CreateSubdirectory("restore").FullName, "corvus.db"));
        await File.WriteAllBytesAsync(restored.DatabasePath,body.ToArray());
        DatabaseMigrator.Migrate(restored,NullLogger.Instance);
        using (var conn = restored.CreateConnection())
        {
            Assert.Equal("ok",ExecuteSql(conn, "PRAGMA integrity_check"));
            Assert.Null(ExecuteSql(conn, "PRAGMA foreign_key_check"));
            Assert.Equal(1L,ExecuteSql(conn, "SELECT COUNT(*) FROM services"));
        }
    }

    private sealed class SlowStore : ISessionRepository
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task CreateSessionAsync(string token, string username, DateTime expiresAt) => Ready.Task;
        public Task DeleteSessionAsync(string token) => Task.FromException(new IOException("failed"));
        public Task<(bool Exists,string? Username,DateTime ExpiresAt)> GetSessionAsync(string token) =>
            Task.FromResult((true, (string?)"test", DateTime.UtcNow.AddMinutes(1)));
        public Task DeleteSessionsByUsernameAsync(string username) => Task.CompletedTask;
        public Task CleanupExpiredSessionsAsync() => Task.CompletedTask;
    }

    [Fact]
    public async Task Session_AwaitsInsertAndPropagatesLogoutFailure()
    {
        var store = new SlowStore();
        var auth = new AuthService(new UserRepository(_db), new SettingsRepository(_db), new ConfigurationBuilder().Build(), store);
        var pending = auth.GenerateSessionTokenAsync("test");
        Assert.False(pending.IsCompleted);
        store.Ready.SetResult();
        string token = await pending;
        await Assert.ThrowsAsync<SessionStoreException>(() => auth.InvalidateSessionTokenAsync(token));
    }

    private sealed class SlowLog : IActivityLogRepository
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Failures;
        public int Persisted;
        public async Task InsertBatchAsync(IEnumerable<ActivityLogEntry> entries)
        {
            await Ready.Task;
            if (Failures++ == 0) throw new IOException();
            Persisted += entries.Count();
        }
        public Task InsertAsync(ActivityLogEntry entry) => Task.CompletedTask;
        public Task CleanupOldLogsAsync(int retentionDays) => Task.CompletedTask;
        public Task<ActivityLogPagedResult> GetPagedAsync(int page, int limit, string? category, string? search, string? systemId) =>
            Task.FromResult(new ActivityLogPagedResult());
    }

    [Fact]
    public async Task Activity_RetriesCountsOverflowAndDrainsOnShutdown()
    {
        var log = new SlowLog();
        using var provider = new ServiceCollection().AddSingleton<IActivityLogRepository>(log).BuildServiceProvider();
        await using var service = new ActivityLogService(provider, NullLogger<ActivityLogService>.Instance);
        for (int i = 0; i < 1100; i++) service.Log("tester", "start", "test", "x");
        log.Ready.SetResult();
        await service.StopAsync(default);
        Assert.True(service.Dropped > 0);
        Assert.Equal(1100L,service.Dropped + log.Persisted);
        Assert.Equal((long)log.Persisted,service.Written);
    }

    [Fact]
    public void Deployment_AuditedInSameTransaction()
    {
        using var db = _db.CreateConnection();
        ExecuteSql(db, "INSERT INTO deployments(id,target_id,target_name,image_name,created_at) VALUES ('x','y','z','image','t')");
        ExecuteSql(db, "UPDATE deployments SET status='success' WHERE id='x'");
        Assert.Equal(2L,ExecuteSql(db, "SELECT COUNT(*) FROM activity_logs WHERE category='deployment'"));
    }

    private sealed class FailingStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(new IOException("interrupted"));
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException(new IOException("interrupted"));
    }

    [Fact]
    public async Task Backup_InterruptedDownloadHasNoSuccessMarker()
    {
        var ctx = new DefaultHttpContext();
        using var sink = new FailingStream();
        ctx.Response.Body = sink;
        var repo = new BackupRepository(_db);
        await Assert.ThrowsAsync<IOException>(() => BackupEndpoints.DownloadAsync(ctx,_db,repo,new EventBroadcaster(),default));
        Assert.Equal("created",Assert.Single(await repo.GetRecentAsync()).Status);
    }
}
