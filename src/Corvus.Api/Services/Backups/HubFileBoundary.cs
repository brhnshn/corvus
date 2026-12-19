using System.Runtime.InteropServices;
using Corvus.Api.Data;

namespace Corvus.Api.Services.Backups;

// Validate before acquiring the backup lease, applying a pending restore, or starting HTTP.
internal static class HubFileBoundary
{
    internal static string? Validate(IDbConnectionFactory db, IConfiguration config, string web)
    {
        string? backup = config["CORVUS_BACKUP_DIR"];
        string? root = Environment.GetEnvironmentVariable("CORVUS_FILE_ROOT");
        if (OperatingSystem.IsLinux() && !string.IsNullOrWhiteSpace(root))
        {
            var database = new FileInfo(db.DatabasePath);
            if (database.LinkTarget != null) throw new InvalidOperationException("Managed files require a direct database path.");
            Separate(root, database.DirectoryName!, backup, config["CORVUS_SSH_DIRECTORY"], web);
        }
        return backup;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Status
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(136)] public uint Major;
        [FieldOffset(140)] public uint Minor;
    }

    [DllImport("libc")]
    private static extern int statx(int fd, string name, int flags, uint mask, out Status status);

    private static (uint, uint, ulong)? Identity(DirectoryInfo directory)
    {
        if (!OperatingSystem.IsLinux() || !directory.Exists) return null;
        if (statx(-100, directory.FullName, 0x100, 0x100, out var info) != 0 || (info.Mask & 0x100) == 0)
            throw new InvalidOperationException("Cannot verify managed directory identity.");
        return (info.Major, info.Minor, info.Inode);
    }

    private static bool Contains(DirectoryInfo parent, DirectoryInfo child)
    {
        var identity = Identity(parent);
        for (DirectoryInfo? part = child; part != null; part = part.Parent)
        {
            if (part.LinkTarget != null)
                throw new InvalidOperationException("Managed and protected directories must not use symlinks.");
            if (parent.FullName == part.FullName || (identity != null && identity == Identity(part))) return true;
        }
        return false;
    }

    internal static void Separate(string root, params string?[] protectedPaths)
    {
        if (!Path.IsPathFullyQualified(root))
            throw new InvalidOperationException("CORVUS_FILE_ROOT requires an absolute path.");
        var files = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)));
        foreach (var path in protectedPaths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var other = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
            if (Contains(files, other) || Contains(other, files))
                throw new InvalidOperationException("CORVUS_FILE_ROOT must be separate from database, backup, SSH and web directories.");
        }
    }
}
