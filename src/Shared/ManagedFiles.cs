using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

#if CORVUS_AGENT
namespace Corvus.Agent.Models;
#else
namespace Corvus.Api.Models.Systems;
#endif

public sealed record FileCommand(string Operation, string Directory, string? Name = null,
    string? NewName = null, string? Revision = null, byte[]? Data = null)
{
    internal const int MaxBytes = 256 * 1024;
    internal const int MaxText = 64 * 1024;
    internal static bool Segment(string? s) => s is { Length: > 0 and <= 128 } && s is not ("." or "..") &&
        !s.StartsWith(".corvus-stage-", StringComparison.Ordinal) && Encoding.UTF8.GetByteCount(s) <= 255 &&
        !s.Any(c => char.IsControl(c) || c is '/' or '\\' or '\ufffd');

    internal static bool IsText(byte[] bytes)
    {
        if (bytes.Length > MaxText || bytes.Contains((byte)0)) return false;
        try { _ = new UTF8Encoding(false, true).GetCharCount(bytes); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    internal bool Valid()
    {
        if (Directory is not { Length: <= 1024 } || (Directory.Length != 0 &&
            (Directory.Split('/').Length > 32 || !Directory.Split('/').All(Segment)))) return false;
        if (Operation == "list") return Name == null && NewName == null && Revision == null && Data == null;
        if (!Segment(Name) || (Operation == "rename" ? !Segment(NewName) || NewName == Name : NewName != null)) return false;
        if (Operation is "upload" or "mkdir")
            return Revision == null && (Operation == "mkdir" ? Data == null : Data is { Length: <= MaxBytes });
        if (Revision is not { Length: > 0 and <= 128 } || !Revision.All(c => char.IsAsciiHexDigit(c) || c == '-')) return false;
        return Operation switch
        {
            "read" or "rename" or "delete" => Data == null,
            "save" => Data != null && IsText(Data),
            _ => false
        };
    }
}

public sealed record ManagedEntry(string Name, bool Directory, long Size, string Revision);
public sealed record ManagedPage(ManagedEntry[] Entries, bool Partial = false, byte[]? Data = null, string? SystemId = null)
{
    internal bool Valid(FileCommand command) => Entries is { Length: <= 512 } &&
        Entries.All(e => e != null && FileCommand.Segment(e.Name) && e.Size >= 0 && e.Revision is { Length: > 0 and <= 128 }
            && e.Revision.All(c => char.IsAsciiHexDigit(c) || c == '-')) &&
        (command.Operation == "list" || Entries.Length == 0) &&
        (command.Operation == "read" ? Data is { Length: <= FileCommand.MaxBytes } : Data == null);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(FileCommand))]
[JsonSerializable(typeof(ManagedPage))]
internal partial class FileWire : JsonSerializerContext { }

internal static class ManagedFiles
{
    private const int PathOnly = 0x200000, CloExec = 0x80000;
    private const uint NoReplace = 1;
    private static int NoFollow => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0x8000 : 0x20000;
    private static readonly object Gate = new();

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Status
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public long Size;
        [FieldOffset(96)] public long Changed;
        [FieldOffset(104)] public uint Nanos;
        [FieldOffset(144)] public ulong Mount;
        internal readonly bool Folder => (Mode & 0xf000) == 0x4000;
        internal readonly string Version => $"{Mount:x}-{Inode:x}-{Changed:x}-{Nanos:x}-{Size:x}";
    }

    [DllImport("libc", SetLastError = true)] private static extern int openat(int fd, string name, int flags, uint mode);
    [DllImport("libc")] private static extern int mkdirat(int fd, string name, uint mode);
    [DllImport("libc")] private static extern int unlinkat(int fd, string name, int flags);
    [DllImport("libc")] private static extern int renameat2(int from, string name, int to, string dest, uint flags);
    [DllImport("libc")] private static extern int statx(int fd, string name, int flags, uint mask, out Status info);

    private static int Fd(SafeFileHandle handle) => handle.DangerousGetHandle().ToInt32();
    private static SafeFileHandle Open(int fd, string name, bool create = false)
    {
        int raw = openat(fd, name, CloExec | NoFollow | (create ? 0xc1 : PathOnly), 0x180); // WRONLY|CREAT|EXCL, 0600
        if (raw < 0) throw new IOException();
        return new SafeFileHandle(raw, true);
    }

    private static Status Inspect(int fd, string name = "")
    {
        const uint mask = 0x1387; // type, mode, nlink, ctime, ino, size, mount ID
        if (statx(fd, name, 0x100 | 0x1000, mask, out var s) != 0 || (s.Mask & mask) != mask ||
            (!s.Folder && ((s.Mode & 0xf000) != 0x8000 || s.Links != 1))) throw new IOException();
        return s;
    }

    // Component opens are relative to pinned parents. Reject symlinks before using any descriptor.
    private static SafeFileHandle Parent(string root, string relative)
    {
        if (!root.StartsWith('/') || root.Length > 4096 || root.EndsWith('/') ||
            root is "/tmp" or "/var" or "/root" or "/usr" or "/home" or "/opt" || !root[1..].Split('/').All(FileCommand.Segment) ||
            root.Split('/')[1] is "proc" or "sys" or "dev" or "etc" or "run" or "boot") throw new IOException();
        var handle = Open(-100, "/");
        try
        {
            var parts = root[1..].Split('/');
            ulong? mount = null;
            int depth = 0;
            foreach (var part in parts.Concat(relative.Length == 0 ? Array.Empty<string>() : relative.Split('/')))
            {
                var next = Open(Fd(handle), part);
                handle.Dispose();
                handle = next;
                var info = Inspect(Fd(handle));
                if (!info.Folder) throw new IOException();
                if (++depth < parts.Length) continue;
                mount ??= info.Mount;
                if (info.Mount != mount || (info.Mode & 0x12) != 0) throw new IOException();
            }
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    private static byte[] Read(int parent, string name, Status expected, int limit)
    {
        if (expected.Folder || expected.Size > limit) throw new IOException();
        using var pinned = Open(parent, name);
        if (Inspect(Fd(pinned)).Version != expected.Version) throw new IOException();
        // Reopen the checked regular inode, never the original name.
        using var stream = File.OpenRead($"/proc/self/fd/{Fd(pinned)}");
        var bytes = new byte[checked((int)expected.Size)];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1 || Inspect(Fd(pinned)).Version != expected.Version) throw new IOException();
        return bytes;
    }

    private static ManagedPage List(int parent, ulong mount, CancellationToken ct)
    {
        List<ManagedEntry> rows = [];
        bool partial = false;
        int count = 0;
        foreach (string path in Directory.EnumerateFileSystemEntries($"/proc/self/fd/{parent}"))
        {
            ct.ThrowIfCancellationRequested();
            if (++count > 512) { partial = true; break; }
            string name = Path.GetFileName(path);
            if (!FileCommand.Segment(name)) { partial = true; continue; }
            try
            {
                var status = Inspect(parent, name);
                if (status.Mount != mount) { partial = true; continue; }
                rows.Add(new(name, status.Folder, status.Size, status.Version));
            }
            catch (IOException) { partial = true; }
        }
        return new([.. rows.OrderByDescending(e => e.Directory).ThenBy(e => e.Name, StringComparer.Ordinal)], partial);
    }

    private static void Write(int parent, FileCommand command, CancellationToken ct)
    {
        string stage = ".corvus-stage-" + Guid.NewGuid().ToString("N");
        using var file = Open(parent, stage, true);
        bool moved = false;
        try
        {
            RandomAccess.Write(file, command.Data!, 0);
            RandomAccess.FlushToDisk(file);
            ct.ThrowIfCancellationRequested();
            bool replace = command.Operation == "save";
            if (replace && Inspect(parent, command.Name!).Version != command.Revision) throw new IOException();
            if (Inspect(parent, stage).Version != Inspect(Fd(file)).Version ||
                renameat2(parent, stage, parent, command.Name!, replace ? 0u : NoReplace) != 0) throw new IOException();
            moved = true;
        }
        finally { if (!moved) unlinkat(parent, stage, 0); }
    }

    internal static ManagedPage Execute(string root, FileCommand command, CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)
            || !command.Valid()) throw new IOException();
        lock (Gate)
        {
            ct.ThrowIfCancellationRequested();
            using var handle = Parent(root, command.Directory);
            int parent = Fd(handle);
            ulong mount = Inspect(parent).Mount;
            if (command.Operation == "list") return List(parent, mount, ct);
            string name = command.Name!;
            if (command.Operation == "mkdir")
            {
                if (mkdirat(parent, name, 0x1c0) != 0) throw new IOException(); // 0700
                return new([]);
            }
            if (command.Operation == "upload") { Write(parent, command, ct); return new([]); }
            var status = Inspect(parent, name);
            if (status.Mount != mount || status.Version != command.Revision) throw new IOException();
            switch (command.Operation)
            {
                case "read": return new([], Data: Read(parent, name, status, FileCommand.MaxBytes));
                case "save":
                    if (!FileCommand.IsText(Read(parent, name, status, FileCommand.MaxText))) throw new IOException();
                    Write(parent, command, ct);
                    break;
                case "rename":
                    if (renameat2(parent, name, parent, command.NewName!, NoReplace) != 0) throw new IOException();
                    break;
                case "delete":
                    if (unlinkat(parent, name, status.Folder ? 0x200 : 0) != 0) throw new IOException();
                    break;
                default: throw new IOException();
            }
            return new([]);
        }
    }

    internal static DockerRpcResponse Rpc(DockerRpcRequest req, CancellationToken ct)
    {
        string? root = Environment.GetEnvironmentVariable("CORVUS_FILE_ROOT");
        if (req.Action != "files.manage" || !req.HasAdminSession || string.IsNullOrWhiteSpace(root)
            || req.FileContent is not { Length: <= 400000 }) return new(false, "disabled");
        try
        {
            var command = JsonSerializer.Deserialize(req.FileContent, FileWire.Default.FileCommand) ?? throw new IOException();
            var result = Execute(root, command, ct);
            return new(true, FileContent: JsonSerializer.Serialize(result, FileWire.Default.ManagedPage));
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return new(false, "conflict"); }
    }
}
