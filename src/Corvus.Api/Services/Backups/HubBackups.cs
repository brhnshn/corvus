using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Services.Backups;

public sealed record SnapshotInfo(string Id, long Bytes, DateTime CreatedUtc, string Sha256, bool Recovery);
public sealed record BackupPolicy(int IntervalHours = 0, int Keep = 7);
public sealed record RestoreRequest(string Confirmation, bool AcceptDataLoss);
public sealed record BackupView(bool Enabled, BackupPolicy Policy, SnapshotInfo[] Items, string? Pending, string? Outcome);

public sealed partial class HubBackups
{
    private readonly IDbConnectionFactory _db;
    private readonly string? _directory;
    private string Store => _directory ?? throw new InvalidOperationException();
    private string PolicyFile => Path.Combine(Store, "policy.json");
    private string Marker => Path.GetFullPath(_db.DatabasePath) + ".restore";
    public bool Enabled => _directory != null;
    public bool Pending => File.Exists(Marker);
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public HubBackups(IDbConnectionFactory db, IConfiguration config, IWebHostEnvironment env)
        : this(db, HubFileBoundary.Validate(db, config, env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot")),
            env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot")) { }

    internal HubBackups(IDbConnectionFactory db, string? root, string web)
    {
        _db = db;
        if (string.IsNullOrWhiteSpace(root)) return;
        if (!Path.IsPathFullyQualified(root)) throw new InvalidOperationException("CORVUS_BACKUP_DIR requires an absolute path.");
        _directory = Path.GetFullPath(Path.Combine(root, "corvus-snapshots"));
        CheckDirectory(web);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Store);
        else
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(Store, owner);
            if ((File.GetUnixFileMode(Store) & ~owner) != 0)
                throw new InvalidOperationException("Snapshot directory requires private permissions.");
        }
    }

    internal FileStream? AcquireLease() => Enabled
        ? new FileStream(Path.Combine(Store, ".hub.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
        : null;

    private void CheckDirectory(string web)
    {
        for (var part = new DirectoryInfo(Store); part != null; part = part.Parent)
            if (part.LinkTarget != null || part.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(web)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unsafe backup directory.");
    }

    internal static bool ValidId(string? id) => id is { Length: 84 } &&
        Regex.IsMatch(id, @"\A[br]-[0-9]{17}-[A-F0-9]{64}\z", RegexOptions.CultureInvariant);

    private string Resolve(string id)
    {
        if (!ValidId(id)) throw new FileNotFoundException();
        var file = new FileInfo(Path.Combine(Store, id + ".db"));
        if (!file.Exists || file.LinkTarget != null) throw new FileNotFoundException();
        return file.FullName;
    }

    private SnapshotInfo Info(string id)
    {
        var file = new FileInfo(Resolve(id));
        return new(id, file.Length, file.LastWriteTimeUtc, id[20..], id[0] == 'r');
    }

    public BackupView View()
    {
        if (!Enabled) return new(false, new(), [], null, null);
        var policy = File.Exists(PolicyFile)
            ? JsonSerializer.Deserialize(File.ReadAllText(PolicyFile), CorvusJsonSerializerContext.Default.BackupPolicy)
            : new BackupPolicy();
        if (policy == null || !ValidPolicy(policy)) throw new InvalidDataException();
        var items = Directory.EnumerateFiles(Store, "*.db").Select(path => Path.GetFileNameWithoutExtension(path))
            .Where(ValidId).Select(Info).OrderByDescending(i => i.CreatedUtc).ToArray();
        var outcome = Path.Combine(Store, "outcome");
        return new(true, policy, items, Pending ? File.ReadAllText(Marker)[1..] : null,
            File.Exists(outcome) ? File.ReadAllText(outcome) : null);
    }

    internal static bool ValidPolicy(BackupPolicy p) => p.IntervalHours is >= 0 and <= 720 && p.Keep is >= 1 and <= 100;

    public void Configure(BackupPolicy policy)
    {
        if (!ValidPolicy(policy) || Pending) throw new InvalidOperationException();
        WriteAtomic(PolicyFile, JsonSerializer.Serialize(policy, CorvusJsonSerializerContext.Default.BackupPolicy));
        Trim();
    }

    private static void WriteAtomic(string path, string value)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes(value));
                file.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    private void Trim(string? newest = null)
    {
        if (Pending) return;
        var view = View();
        foreach (var item in view.Items.Where(x => !x.Recovery).OrderByDescending(x => x.Id == newest).Skip(view.Policy.Keep))
            File.Delete(Resolve(item.Id));
        foreach (var item in view.Items.Where(x => x.Recovery).Skip(3))
            File.Delete(Resolve(item.Id));
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private static void Check(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        using var rows = cmd.ExecuteReader();
        if (!rows.Read() || rows.GetString(0) != "ok" || rows.Read()) throw new InvalidDataException();
    }

    private static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public SnapshotInfo Capture(bool recovery = false)
    {
        if (!recovery && Pending) throw new InvalidOperationException();
        string temp = Path.Combine(Store, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var source = Open(_db.DatabasePath, SqliteOpenMode.ReadWrite))
            using (var cmd = source.CreateCommand())
            {
                cmd.CommandText = "SELECT page_count * page_size FROM pragma_page_count(), pragma_page_size()";
                var bytes = Convert.ToInt64(cmd.ExecuteScalar());
                var drive = DriveInfo.GetDrives().Where(d => d.IsReady && Store.StartsWith(d.Name, StringComparison.Ordinal))
                    .MaxBy(d => d.Name.Length);
                if (drive != null && drive.AvailableFreeSpace < bytes + 16 * 1024 * 1024)
                    throw new IOException("Insufficient backup space.");
                cmd.CommandText = "VACUUM INTO $path";
                cmd.Parameters.AddWithValue("$path", temp);
                cmd.ExecuteNonQuery();
            }
            using (var copy = Open(temp, SqliteOpenMode.ReadOnly)) Check(copy);
            var id = (recovery ? "r-" : "b-") + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "-" + Digest(temp);
            File.Move(temp, Path.Combine(Store, id + ".db"));
            if (!recovery) Trim(id);
            return Info(id);
        }
        finally { File.Delete(temp); }
    }

    public SnapshotInfo Verify(string id)
    {
        var path = Resolve(id);
        if (Digest(path) != id[20..] || File.Exists(path + "-wal") || File.Exists(path + "-journal"))
            throw new InvalidDataException();
        using var copy = Open(path, SqliteOpenMode.ReadOnly);
        Check(copy);
        return Info(id);
    }

    public FileStream Download(string id)
    {
        Verify(id);
        return File.OpenRead(Resolve(id));
    }
}
