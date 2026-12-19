using Corvus.Api.Data;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Services.Backups;

public sealed partial class HubBackups
{
    public void Stage(string id, RestoreRequest request)
    {
        if (Pending || !request.AcceptDataLoss || request.Confirmation != "RESTORE " + id)
            throw new InvalidOperationException();
        Verify(id);
        WriteAtomic(Marker, "+" + id);
    }

    public void Cancel()
    {
        if (!Pending || !File.ReadAllText(Marker).StartsWith('+')) throw new InvalidOperationException();
        File.Delete(Marker);
    }

    // Run before migrations or hosted services. A single durable marker always identifies
    // either the requested snapshot (+) or the automatic pre-restore snapshot (-).
    internal bool BeforeMigration(bool authenticated)
    {
        if (!Pending) return false;
        var marker = File.ReadAllText(Marker);
        if (!Enabled || marker.Length != 85 || !ValidId(marker[1..])) throw new InvalidDataException();
        if (marker[0] == '-')
        {
            Apply(marker[1..]);
            Finish("rolledBack");
            return true;
        }
        if (marker[0] != '+' || !authenticated) throw new InvalidOperationException("Restore requires authentication.");
        Verify(marker[1..]);
        var previous = Capture(recovery: true);
        WriteAtomic(Marker, "-" + previous.Id);
        Apply(marker[1..]);
        return true;
    }

    private void Apply(string id)
    {
        Verify(id);
        using var source = Open(Resolve(id), SqliteOpenMode.ReadOnly);
        using var destination = Open(_db.DatabasePath, SqliteOpenMode.ReadWrite);
        // SQLite handles the destination transaction and any WAL pages. Never copy over a live file.
        source.BackupDatabase(destination);
        Check(destination);
        // Invalidate restored bearer identities before clearing even a rollback marker.
        // Snapshots predating migration 025 have no MCP state.
        using var cmd = destination.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='mcp_connections'";
        if (cmd.ExecuteScalar() != null)
        {
            cmd.CommandText = "UPDATE mcp_connections SET revoked=1; DELETE FROM mcp_approvals;";
            cmd.ExecuteNonQuery();
        }
    }

    internal void AfterMigration()
    {
        using var db = Open(_db.DatabasePath, SqliteOpenMode.ReadWrite);
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM user_sessions";
        command.ExecuteNonQuery();
        Check(db);
    }

    internal void Started()
    {
        if (Pending && File.ReadAllText(Marker).StartsWith('-')) Finish("restored");
    }

    private void Finish(string result)
    {
        WriteAtomic(Path.Combine(Store, "outcome"), result);
        File.Delete(Marker);
    }
}
