using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Services.Backups;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

public sealed class BackupBoundaryTests : IDisposable
{
    private readonly DirectoryInfo sandbox = Directory.CreateTempSubdirectory("backup-boundary-");

    [Fact]
    public void FileBrowserCannotShareProtectedPathsOrTheirAncestorsOrDescendants()
    {
        string root = sandbox.FullName;
        string folder = Path.Combine(root, "files");
        Directory.CreateDirectory(folder);
        HubFileBoundary.Separate(folder, Path.Combine(root, "files-app"), null, Path.Combine(root, "ssh"));
        Assert.Throws<InvalidOperationException>(() => HubFileBoundary.Separate(folder, root));
        Assert.Throws<InvalidOperationException>(() => HubFileBoundary.Separate(folder, Path.Combine(folder, "db")));
        Assert.Throws<InvalidOperationException>(() => HubFileBoundary.Separate(folder, Path.Combine(folder, "..", "files")));
        Assert.Throws<InvalidOperationException>(() => HubFileBoundary.Separate("relative", root));
        if (!OperatingSystem.IsLinux()) return;
        string link = Path.Combine(root, "alias");
        Directory.CreateSymbolicLink(link, folder);
        Assert.Throws<InvalidOperationException>(() => HubFileBoundary.Separate(folder, Path.Combine(link, "db")));
    }

    [Fact]
    public async Task AuditSurvivesReopeningAndRefusesWorkWhenTheFirstWriteFails()
    {
        var db = new TemporaryDatabase(Path.Combine(sandbox.FullName, "hub.db"));
        DatabaseMigrator.Migrate(db, NullLogger.Instance);
        var audit = new ActivityLogRepository(db);
        string id = "b-20260101000000000-" + new string('B', 64);
        await BackupCenterEndpoints.Audited(audit, "operator", "restore", id, () => ValueTask.FromResult<object?>(Results.Ok()));
        await BackupCenterEndpoints.Audited(audit, "operator", "policy", null, () => ValueTask.FromResult<object?>(Results.BadRequest()));
        await Assert.ThrowsAsync<IOException>(() => BackupCenterEndpoints.Audited(audit, "operator",
            "verify", "private-input", () => throw new IOException()).AsTask());

        using var conn = db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT group_concat(action_type,',') FROM (
                SELECT action_type FROM activity_logs WHERE actor_username='operator'
                AND system_id='local-host' AND category='backup' AND target_resource<>'private-input' ORDER BY rowid)
            """;
        Assert.Equal("backup_restore_started,backup_restore_staged,backup_policy_started,backup_policy_rejected,backup_verify_started,backup_verify_unconfirmed",
            cmd.ExecuteScalar());
        cmd.CommandText = "CREATE TRIGGER reject_backup_audit BEFORE INSERT ON activity_logs BEGIN SELECT RAISE(ABORT,'fail'); END;";
        cmd.ExecuteNonQuery();
        bool called = false;
        await Assert.ThrowsAsync<SqliteException>(() => BackupCenterEndpoints.Audited(audit, "operator", "create", null, () =>
        {
            called = true;
            return ValueTask.FromResult<object?>(Results.Ok());
        }).AsTask());
        Assert.False(called);
    }

    public void Dispose() => sandbox.Delete(true);
}
