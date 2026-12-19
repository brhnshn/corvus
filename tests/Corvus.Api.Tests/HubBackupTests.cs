using Corvus.Api.Endpoints;
using Corvus.Api.Services.Backups;
using Microsoft.AspNetCore.Http;

namespace Corvus.Api.Tests;

public sealed class HubBackupTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private readonly TemporaryDatabase _db;
    private readonly HubBackups _service;

    public HubBackupTests()
    {
        _db = new TemporaryDatabase(Path.Combine(_root, "hub.db"));
        _service = new HubBackups(_db, _root, Path.Combine(_root, "web"));
        Sql("PRAGMA journal_mode=WAL; CREATE TABLE user_sessions(token TEXT); INSERT INTO user_sessions VALUES('old'); CREATE TABLE sample(n INTEGER PRIMARY KEY); INSERT INTO sample VALUES(1)");
    }

    private long Sql(string query)
    {
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = query;
        var value = command.ExecuteScalar();
        return value is long n ? n : 0;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StartupUsesVerifiedSnapshotAndRevertsInterruptedBoot(bool started)
    {
        var snapshot = _service.Capture();
        Sql("INSERT INTO sample VALUES (2)");
        Assert.Throws<InvalidOperationException>(() => _service.Stage(snapshot.Id, new(snapshot.Id, true)));
        _service.Stage(snapshot.Id, new("RESTORE " + snapshot.Id, true));
        Assert.Equal(2, Sql("SELECT count(*) FROM sample"));
        Assert.Throws<InvalidOperationException>(() => _service.BeforeMigration(false));
        Assert.True(_service.BeforeMigration(true));
        _service.AfterMigration();
        Assert.Equal(1, Sql("SELECT count(*) FROM sample"));
        Assert.Equal(0, Sql("SELECT count(*) FROM user_sessions"));
        Assert.Single(_service.View().Items, s => s.Recovery);
        if (started) _service.Started();
        var next = new HubBackups(_db, _root, Path.Combine(_root, "web"));
        if (next.BeforeMigration(true)) next.AfterMigration();
        Assert.False(next.Pending);
        Assert.Equal(started ? "restored" : "rolledBack", next.View().Outcome);
        Assert.Equal(started ? 1 : 2, Sql("SELECT count(*) FROM sample"));
        Assert.Equal(0, Sql("SELECT count(*) FROM user_sessions"));
    }

    [Fact]
    public void TamperedSnapshotCannotBeDownloadedOrStaged()
    {
        var snapshot = _service.Capture();
        Assert.Equal(snapshot, _service.Verify(snapshot.Id));
        File.AppendAllText(Path.Combine(_root, "corvus-snapshots", snapshot.Id + ".db"), "corrupt");
        Assert.Throws<InvalidDataException>(() => _service.Download(snapshot.Id));
        Assert.Throws<InvalidDataException>(() => _service.Stage(snapshot.Id, new("RESTORE " + snapshot.Id, true)));
        Assert.False(_service.Pending);
        Assert.Throws<FileNotFoundException>(() => _service.Verify("../hub.db"));
        Assert.Throws<InvalidOperationException>(() => new HubBackups(_db, _root, _root));
    }

    [Fact]
    public void ScheduleAndRetentionPauseWhileRestoreIsStaged()
    {
        Assert.False(BackupScheduler.Due(_service.View(), DateTime.UtcNow));
        _service.Configure(new(2, 1));
        Assert.True(BackupScheduler.Due(_service.View(), DateTime.UtcNow));
        _service.Capture();
        Sql("INSERT INTO sample VALUES (2)");
        _service.Capture();
        var item = Assert.Single(_service.View().Items);
        Assert.False(BackupScheduler.Due(_service.View(), item.CreatedUtc.AddHours(1)));
        _service.Stage(item.Id, new("RESTORE " + item.Id, true));
        Assert.False(BackupScheduler.Due(_service.View(), item.CreatedUtc.AddHours(3)));
        _service.Cancel();
        Assert.True(BackupScheduler.Due(_service.View(), item.CreatedUtc.AddHours(3)));
    }

    [Fact]
    public void HubTargetCannotConflictOrDefault()
    {
        var request = new DefaultHttpContext().Request;
        Assert.False(BackupCenterEndpoints.Local(request));
        request.Headers["X-System-Id"] = "local-host";
        Assert.True(BackupCenterEndpoints.Local(request));
        request.QueryString = new QueryString("?systemId=node");
        Assert.False(BackupCenterEndpoints.Local(request));
    }

    public void Dispose() => Directory.Delete(_root, true);
}
