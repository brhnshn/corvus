using System.Data;
using Corvus.Api.Data;
using DbUp;
using Corvus.Api.Endpoints;
using Corvus.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public sealed class UpgradeSafetyTests : IDisposable
{
    private static void Execute(IDbConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static T Scalar<T>(IDbConnection db, string sql) => Rows<T>(db, sql).Single();

    private static IEnumerable<T> Rows<T>(IDbConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return (T)Convert.ChangeType(reader.GetValue(0), typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("corvus-upgrade-");
    private readonly TemporaryDatabase _db;

    public UpgradeSafetyTests()
    {
        _db = new TemporaryDatabase(Path.Combine(_dir.FullName, "upgrade.db"));
        var assembly = typeof(DatabaseMigrator).Assembly;
        var original = assembly.GetManifestResourceNames()
            .Where(name => System.Text.RegularExpressions.Regex.IsMatch(name, @"\.Migrations\.(00[1-9]|01[0-9]|020)_.*\.sql$"))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Equal(20, original.Count);
        var result = DeployChanges.To.SqliteDatabase(_db.ConnectionString)
            .WithScriptsEmbeddedInAssembly(assembly, name => original.Contains(name))
            .Build().PerformUpgrade();
        Assert.True(result.Successful, result.Error?.Message);
        using var db = _db.CreateConnection();
        Execute(db, """
            INSERT INTO systems(id,name,created_at,updated_at)
            VALUES ('a','alpha','2025-01-01','2025-01-01'), ('b','beta','2025-01-01','2025-01-01');
            INSERT INTO services(id,source,name,system_id,created_at,updated_at)
            VALUES ('old','manual','sample','a','2025-01-01','2025-01-01');
            INSERT INTO deployments(id,target_id,target_name,image_name,triggered_by,status,log_output,created_at)
            VALUES ('before','container','app','demo','user','success','retained','2025-01-01');
            INSERT INTO system_metrics_1h(system_id,recorded_at,cpu_avg,cpu_max,ram_used_avg,disk_used_avg,network_rx_total,network_tx_total)
            VALUES ('a','2025-01-01T10:00:00Z',20,40,300,400,1200,600),
                   ('a','2025-01-01T10:00:00Z',40,80,500,600,1800,2400),
                   ('b','2025-01-01T10:00:00Z',10,20,100,200,600,1200);
            INSERT INTO system_metrics_1m(system_id,recorded_at,cpu_percent,ram_used_bytes,ram_total_bytes,disk_used_bytes,disk_total_bytes)
            VALUES ('a','2025-01-01T11:01:02.1234567Z',10,1,2,3,4),
                   ('a','2025-01-01T11:01:02.1234567Z',12,2,2,3,4),
                   ('b','2025-01-01T11:01:02.1234567Z',25,1,2,3,4);
            """);
    }

    private void Upgrade() => DatabaseMigrator.Migrate(_db, NullLogger.Instance);

    [Fact]
    public async Task UpgradeFrom020PreservesExistingRowsAndAuditsOnlyNewEvents()
    {
        Upgrade();
        Upgrade();
        using var db = _db.CreateConnection();
        Assert.Equal("ok", Scalar<string>(db, "PRAGMA integrity_check"));
        Assert.Empty(Rows<string>(db, "PRAGMA foreign_key_check"));
        Assert.Equal("sample", Scalar<string>(db, "SELECT name FROM services WHERE id='old' AND system_id='a' AND missing_since IS NULL"));
        Assert.Equal("retained", Scalar<string>(db, "SELECT log_output FROM deployments WHERE id='before' AND status='success' AND was_running IS NULL AND replacement_id IS NULL"));
        Assert.Equal(0, Scalar<int>(db, "SELECT count(*) FROM activity_logs WHERE category='deployment'"));
        Assert.Equal(2, Scalar<int>(db, "SELECT count(*) FROM system_metrics_1m"));
        Assert.Equal(12, Scalar<int>(db, "SELECT cpu_percent FROM system_metrics_1m WHERE system_id='a'"));
        Assert.Equal(25, Scalar<int>(db, "SELECT cpu_percent FROM system_metrics_1m WHERE system_id='b'"));
        Assert.Equal(2, Scalar<int>(db, "SELECT count(*) FROM system_metrics_1h"));
        Assert.Equal(1, Scalar<int>(db, "SELECT sample_count_estimated FROM system_metrics_1h WHERE system_id='a'"));
        Assert.Equal(80, Scalar<int>(db, "SELECT cpu_max FROM system_metrics_1h WHERE system_id='a'"));
        Assert.Equal(3000, Scalar<int>(db, "SELECT network_rx_total FROM system_metrics_1h WHERE system_id='a'"));
        Assert.Equal(new int[] { 10, 12 }, Rows<int>(db, "SELECT cpu_percent FROM metric_legacy_minutes WHERE system_id='a' ORDER BY cpu_percent").ToArray());
        Assert.Equal(new int[] { 20, 40 }, Rows<int>(db, "SELECT cpu_avg FROM metric_legacy_hours WHERE system_id='a' ORDER BY cpu_avg").ToArray());
        var rates = await new SystemMetricRepository(_db).GetHourlyRatesAsync("a", "2025-01-01");
        Assert.Equal(2, rates.Count);
        Assert.Equal(30d, rates[0].CpuAvg);
        Assert.Equal(50, rates[0].NetworkRxTotal);
        Assert.Equal(50, rates[0].NetworkTxTotal);
        Assert.Equal(12d, rates[1].CpuAvg);

        Execute(db, """
            INSERT INTO deployments(id,target_id,target_name,image_name,triggered_by,created_at)
            VALUES ('after','id2','app2','demo','user','2025-01-02');
            UPDATE deployments SET status='success' WHERE id='after';
            UPDATE deployments SET status='success' WHERE id='after';
            """);
        Assert.Equal(new[] { "deployment_started", "deployment_success" }, Rows<string>(db,
            "SELECT action_type FROM activity_logs WHERE target_resource='app2' ORDER BY rowid").ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadRestoresCommittedWalAndUpgradeHistoryInEmptyDirectory(bool upgradeFirst)
    {
        if (upgradeFirst) Upgrade();
        using var source = _db.CreateConnection();
        Execute(source, """
            PRAGMA journal_mode=WAL;
            PRAGMA wal_autocheckpoint=0;
            INSERT INTO uptime_checks(service_id,checked_at,status,response_time_ms)
            VALUES ('old','2025-01-02','up',123);
            """);
        Assert.True(new FileInfo(_db.DatabasePath + "-wal").Length > 32);

        var restoreDir = _dir.CreateSubdirectory("restore");
        var restored = new TemporaryDatabase(Path.Combine(restoreDir.FullName, "corvus.db"));
        var ctx = new DefaultHttpContext();
        var events = new BackupRepository(_db);
        await using (var file = new FileStream(restored.DatabasePath, FileMode.CreateNew, FileAccess.Write))
        {
            ctx.Response.Body = file;
            await BackupEndpoints.DownloadAsync(ctx, _db, events, new EventBroadcaster(), default);
            Assert.Equal("application/x-sqlite3", ctx.Response.ContentType);
            Assert.Equal(file.Length, ctx.Response.ContentLength);
            var latest = await events.GetLatestAsync();
            Assert.NotNull(latest);
            Assert.Equal("success", latest.Status);
            Assert.Equal(file.Length, latest.SizeBytes);
        }

        // Change the source after download. A rollback must recover the earlier point in time.
        if (!upgradeFirst) Upgrade();
        Execute(source, "DELETE FROM services WHERE id='old'");
        Assert.Equal(0, Scalar<int>(source, "SELECT count(*) FROM uptime_checks"));
        Assert.Single(restoreDir.GetFiles());
        using (var snapshot = restored.CreateConnection())
        {
            Assert.Equal("ok", Scalar<string>(snapshot, "PRAGMA integrity_check"));
            Assert.Empty(Rows<string>(snapshot, "PRAGMA foreign_key_check"));
            Assert.Equal(0, Scalar<int>(snapshot, "SELECT count(*) FROM backup_events"));
            Assert.Equal(upgradeFirst ? 1 : 0, Scalar<int>(snapshot,
                "SELECT count(*) FROM pragma_table_info('services') WHERE name='missing_since'"));
            Assert.Equal(upgradeFirst ? 2 : 3, Scalar<int>(snapshot, "SELECT count(*) FROM system_metrics_1h"));
            Assert.Equal(123, Scalar<int>(snapshot,
                "SELECT response_time_ms FROM uptime_checks JOIN services ON service_id=services.id WHERE services.name='sample'"));
        }

        DatabaseMigrator.Migrate(restored, NullLogger.Instance);
        using var db = restored.CreateConnection();
        Assert.Equal(2, Scalar<int>(db, "SELECT count(*) FROM metric_legacy_hours WHERE system_id='a'"));
        Assert.Equal(3000, Scalar<int>(db, "SELECT network_rx_total FROM system_metrics_1h WHERE system_id='a'"));
        Assert.Equal("retained", Scalar<string>(db, "SELECT log_output FROM deployments WHERE id='before'"));
        Execute(db, """
            INSERT INTO deployments(id,target_id,target_name,image_name,triggered_by,created_at)
            VALUES ('restored','id2','app2','demo','user','2025-01-02');
            UPDATE deployments SET status='rolled_back' WHERE id='restored';
            """);
        Assert.Equal(1, Scalar<int>(db, "SELECT count(*) FROM activity_logs WHERE action_type='deployment_rolled_back'"));
        Assert.Equal("ok", Scalar<string>(db, "PRAGMA integrity_check"));
        Assert.Empty(Rows<string>(db, "PRAGMA foreign_key_check"));
    }

    [Fact]
    public void FailureWithin023RollsBackItsDdlAndAllowsRetry()
    {
        using (var db = _db.CreateConnection())
            Execute(db, "CREATE TRIGGER audit_deployment_finished AFTER UPDATE ON deployments BEGIN SELECT 1; END;");
        Assert.ThrowsAny<Exception>(Upgrade);
        using (var db = _db.CreateConnection())
        {
            Assert.Equal(0, Scalar<int>(db, "SELECT count(*) FROM pragma_table_info('services') WHERE name='missing_since'"));
            Assert.Equal(0, Scalar<int>(db, "SELECT count(*) FROM sqlite_master WHERE name='audit_deployment_started'"));
            Assert.Equal("retained", Scalar<string>(db, "SELECT log_output FROM deployments WHERE id='before'"));
            Execute(db, "DROP TRIGGER audit_deployment_finished");
        }
        Upgrade();
        using var final = _db.CreateConnection();
        Assert.Equal(1, Scalar<int>(final, "SELECT count(*) FROM pragma_table_info('services') WHERE name='missing_since'"));
    }

    public void Dispose() => _dir.Delete(recursive: true);
}
