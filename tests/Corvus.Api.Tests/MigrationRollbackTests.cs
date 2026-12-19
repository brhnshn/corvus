using Corvus.Api.Data;
using DbUp;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public sealed class MigrationRollbackTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("corvus-rollback-");
    private readonly TemporaryDatabase _db;
    private string Root => _db.DatabasePath + ".pre-021";

    public MigrationRollbackTests()
    {
        _db = new TemporaryDatabase(Path.Combine(_dir.FullName, "corvus.db"));
    }

    private void LegacySchema()
    {
        var result = DeployChanges.To.SqliteDatabase(_db.ConnectionString)
            .WithScriptsEmbeddedInAssembly(typeof(DatabaseMigrator).Assembly, name =>
                System.Text.RegularExpressions.Regex.IsMatch(name, @"\.Migrations\.(00[1-9]|01[0-6])_.*\.sql$"))
            .Build().PerformUpgrade();
        Assert.True(result.Successful, result.Error?.Message);
    }

    private void Upgrade() => DatabaseMigrator.Migrate(_db, NullLogger.Instance);

    [Fact]
    public void FreshInstallSkipsSnapshot()
    {
        Upgrade();
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void SnapshotFailurePreventsEven017()
    {
        LegacySchema();
        File.WriteAllText(Root, "occupied");
        Assert.Throws<IOException>(Upgrade);
        using var db = (SqliteConnection)_db.CreateConnection();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM SchemaVersions";
        Assert.Equal(16L, cmd.ExecuteScalar());
    }

    [Fact]
    public void Restored016AcceptsLegacyRollupThatFailsOn021()
    {
        LegacySchema();
        using var db = (SqliteConnection)_db.CreateConnection();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA wal_autocheckpoint=0;
            INSERT INTO systems(id,name,created_at,updated_at) VALUES ('a','alpha','2025-01-01','2025-01-01');
            INSERT INTO system_metrics_1m(system_id,recorded_at,cpu_percent,ram_used_bytes,ram_total_bytes,disk_used_bytes,disk_total_bytes)
            VALUES ('a','2025-01-01T10:01:00Z',10,1,2,3,4), ('a','2025-01-01T10:31:00Z',12,2,2,3,4);
            """;
        cmd.ExecuteNonQuery();
        const string legacy = """
            INSERT INTO system_metrics_1h(system_id,recorded_at,cpu_avg,cpu_max,ram_used_avg,disk_used_avg,network_rx_total,network_tx_total)
            SELECT system_id,strftime('%Y-%m-%dT%H:00:00Z',recorded_at),ROUND(AVG(cpu_percent),2),ROUND(MAX(cpu_percent),2),
                   CAST(AVG(ram_used_bytes) AS INTEGER),CAST(AVG(disk_used_bytes) AS INTEGER),
                   SUM(network_rx_bytes_sec),SUM(network_tx_bytes_sec)
            FROM system_metrics_1m WHERE recorded_at < @cutoff
            GROUP BY system_id,strftime('%Y-%m-%dT%H:00:00Z',recorded_at);
            DELETE FROM system_metrics_1m WHERE recorded_at < @cutoff;
            """;
        cmd.CommandText = legacy;
        cmd.Parameters.AddWithValue("@cutoff", "2025-01-01T10:15:00Z");
        cmd.ExecuteNonQuery();
        Assert.True(new FileInfo(_db.DatabasePath + "-wal").Length > 0);
        Upgrade();
        Upgrade();
        cmd.Parameters["@cutoff"].Value = "2025-01-01T11:00:00Z";
        Assert.Equal(2067, Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery()).SqliteExtendedErrorCode);

        var snapshot = Assert.Single(Directory.GetFiles(Root, "snapshot.db", SearchOption.AllDirectories));
        var restored = new TemporaryDatabase(Path.Combine(_dir.CreateSubdirectory("recovery").FullName, "corvus.db"));
        File.Copy(snapshot, restored.DatabasePath);
        using var recovered = (SqliteConnection)restored.CreateConnection();
        using var query = recovered.CreateCommand();
        query.CommandText = "PRAGMA integrity_check";
        Assert.Equal("ok", query.ExecuteScalar());
        query.CommandText = "SELECT count(*) FROM SchemaVersions";
        Assert.Equal(16L, query.ExecuteScalar());
        query.CommandText = legacy;
        query.Parameters.AddWithValue("@cutoff", "2025-01-01T11:00:00Z");
        query.ExecuteNonQuery();
        query.CommandText = "SELECT count(*) FROM system_metrics_1h WHERE system_id='a' AND recorded_at='2025-01-01T10:00:00Z'";
        Assert.Equal(2L, query.ExecuteScalar());
    }

    public void Dispose() => _dir.Delete(recursive: true);
}
