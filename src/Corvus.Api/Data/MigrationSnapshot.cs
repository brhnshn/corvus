using Microsoft.Data.Sqlite;

namespace Corvus.Api.Data;

internal static class MigrationSnapshot
{
    // Run before the first pending script so even a multi-version jump can be undone.
    internal static void CaptureExisting(IDbConnectionFactory factory, ILogger logger)
    {
        using var source = new SqliteConnection(factory.ConnectionString);
        source.Open();
        using var tables = source.CreateCommand();
        tables.CommandText = """
            SELECT 1 FROM sqlite_schema WHERE type='table'
            AND name NOT LIKE 'sqlite_%' AND lower(name) <> 'schemaversions' LIMIT 1
            """;
        if (tables.ExecuteScalar() is null) return;

        var root = Path.GetFullPath(factory.DatabasePath) + ".pre-021";
        Directory.CreateDirectory(root);
        if (new DirectoryInfo(root).LinkTarget != null)
            throw new IOException("Unsafe migration backup path.");

        var directory = Path.Combine(root, $"{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var pending = Path.Combine(directory, "snapshot.partial");
        var ready = Path.Combine(directory, "snapshot.db");
        using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = pending, Pooling = false }.ToString()))
        {
            destination.Open();
            source.BackupDatabase(destination);
            using var check = destination.CreateCommand();
            check.CommandText = "PRAGMA journal_mode=DELETE";
            if (!string.Equals(check.ExecuteScalar() as string, "delete", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Migration backup must be standalone.");
            check.CommandText = "PRAGMA integrity_check";
            if (check.ExecuteScalar() as string != "ok")
                throw new InvalidDataException("Migration backup failed integrity_check.");
        }
        File.Move(pending, ready);
        logger.LogWarning("Pre-021 SQLite snapshot: {Snapshot}. Restore a copy before reverting Hub.", ready);
    }
}
