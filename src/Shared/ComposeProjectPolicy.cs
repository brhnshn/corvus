using System.Runtime.InteropServices;
using System.Text.Json;

namespace Corvus.Shared;

// Exact Linux directories and ordered file names come only from host configuration.
// Docker labels are untrusted evidence of identity. They never supply a path to open here.
internal sealed record AllowedComposeProject(string Name, string Directory, string[] Files)
{
    internal const int MaxBytes = 128 * 1024;
    internal string Env => Path.Combine(Directory, ".env");
    internal string Yaml => Files[0];

    internal bool Matches(ComposeDefinition definition) =>
        definition.Name == Name && definition.Directory == Directory && definition.HasService &&
        definition.Files == string.Join(',', Files) &&
        (string.IsNullOrEmpty(definition.EnvironmentFile) || definition.EnvironmentFile == Env);

    internal void CheckFiles()
    {
        for (var parent = new DirectoryInfo(Directory); parent != null; parent = parent.Parent)
            if (!parent.Exists || parent.LinkTarget != null) throw new IOException("Unsafe project directory.");

        foreach (var path in Files) CheckRegular(path, required: true);
        foreach (var path in new[] { Env, Env + ".bak", Yaml + ".bak", Path.Combine(Directory, ".corvus-pending") })
            CheckRegular(path, required: false);
    }

    // statx has a fixed ABI across Linux architectures. Check the type without opening a FIFO
    // or following a link. Optional paths may be absent, never inaccessible.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct FileStatus
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(40)] public ulong Size;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int Stat(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags, uint mask, out FileStatus status);

    private static void CheckRegular(string path, bool required)
    {
        const uint requested = 0x001 | 0x004 | 0x200; // STATX_TYPE, STATX_NLINK, STATX_SIZE
        const int atCurrentDirectory = -100, noFollow = 0x100;
        if (!OperatingSystem.IsLinux()) throw new IOException("Linux required.");
        try
        {
            if (Stat(atCurrentDirectory, path, noFollow, requested, out var info) != 0)
            {
                if (!required && Marshal.GetLastPInvokeError() == 2) return;
                throw new IOException("Project file unavailable.");
            }
            if ((info.Mask & requested) != requested || (info.Mode & 0xf000) != 0x8000 ||
                info.Links != 1 || info.Size > MaxBytes)
                throw new IOException("Unsafe project file.");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new IOException("File identity unavailable.", ex);
        }
    }
}

internal sealed class ComposeProjectPolicy
{
    internal const string Variable = "CORVUS_COMPOSE_PROJECTS";
    internal static readonly ComposeProjectPolicy Current = Parse(Environment.GetEnvironmentVariable(Variable));
    private readonly Dictionary<string, AllowedComposeProject> _items = new(StringComparer.Ordinal);
    internal bool Configured { get; private init; }
    internal bool Invalid { get; private init; }

    internal AllowedComposeProject? Find(string name) => _items.GetValueOrDefault(name);

    internal static bool ValidFile(string? name) =>
        name is { Length: > 0 and <= 128 } && char.IsAsciiLetterOrDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        Path.GetExtension(name) is ".yaml" or ".yml";

    internal static ComposeProjectPolicy Parse(string? json)
    {
        if (json == null) return new();
        var denied = new ComposeProjectPolicy { Configured = true, Invalid = true };
        if (!OperatingSystem.IsLinux() || json.Length is 0 or > 65536) return denied;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > 128)
                return denied;
            var policy = new ComposeProjectPolicy { Configured = true };
            var directories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 3 ||
                    !item.TryGetProperty("name", out var projectProperty) ||
                    !item.TryGetProperty("directory", out var directoryProperty) ||
                    !item.TryGetProperty("files", out var filesProperty) ||
                    filesProperty.ValueKind != JsonValueKind.Array || filesProperty.GetArrayLength() is < 1 or > 16)
                    return denied;
                var name = projectProperty.GetString();
                var directory = directoryProperty.GetString();
                if (!ComposeDefinition.ValidName(name) || directory is not { Length: > 1 and <= 4096 } ||
                    !Path.IsPathFullyQualified(directory) || Path.GetFullPath(directory) != directory ||
                    Path.EndsInDirectorySeparator(directory) || directory.Contains(',') || directory.Any(char.IsControl) ||
                    !directories.Add(directory)) return denied;
                var names = filesProperty.EnumerateArray().Select(file => file.GetString()).ToArray();
                if (names.Any(file => !ValidFile(file)) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                    return denied;
                var paths = names.Select(file => Path.Combine(directory, file!)).ToArray();
                if (!policy._items.TryAdd(name!, new(name!, directory, paths))) return denied;
            }
            return policy;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or IOException)
        {
            return denied;
        }
    }
}
