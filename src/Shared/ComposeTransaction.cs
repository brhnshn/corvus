using System.Security.Cryptography;
using System.Text;

namespace Corvus.Shared;

// Shared by Hub and Agent. Callers hold the directory lease across read, save or compose up.
internal static class ComposeTransaction
{
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1,1)).ToArray();
    private sealed class Lease(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    internal static async Task<IDisposable> EnterAsync(string yaml, string env, CancellationToken ct,
        Func<CancellationToken, Task>? beforeRecovery = null)
    {
        var gate = Gates[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(Path.GetFullPath(env)) % Gates.Length];
        await gate.WaitAsync(ct);
        try
        {
            // Recovery can replace files. Remote projects must establish ownership under the same lease first.
            if (beforeRecovery != null) await beforeRecovery(ct);
            Recover(yaml, env);
            return new Lease(gate);
        }
        catch
        {
            gate.Release();
            throw;
        }
    }

    internal static string Revision(IEnumerable<string> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in files)
        {
            hash.AppendData(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
            if (File.Exists(path))
            {
                using var stream = File.OpenRead(path);
                hash.AppendData(SHA256.HashData(stream));
            }
            else hash.AppendData(new byte[32]);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static string Marker(string env) => Path.Combine(Path.GetDirectoryName(env)!, ".corvus-pending");
    internal static string MarkerOwner(string yaml) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(yaml))));

    private static void Recover(string yaml, string env)
    {
        var marker = Marker(env);
        if (!File.Exists(marker)) return;
        var fields = File.ReadAllText(marker).Split('|');
        if (fields.Length != 2 || fields[0] != MarkerOwner(yaml))
            throw new IOException("Bu dizindeki önceki Compose projesinin işlemi tamamlanmamış.");
        var flags = fields[1];
        if (flags.Length != 2 || flags.Any(c => c is not ('0' or '1' or '-')))
            throw new InvalidDataException("Geçersiz Compose kurtarma kaydı.");
        void Restore(string path, char state)
        {
            if (state == '0') File.Delete(path);
            if (state == '1')
            {
                var tmp = path + ".restore-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.Copy(path + ".bak", tmp);
                    File.Move(tmp, path, true);
                }
                finally { File.Delete(tmp); }
            }
        }
        Restore(yaml, flags[0]);
        Restore(env, flags[1]);
        File.Delete(marker);
    }

    internal static async Task SaveAsync(string yaml, string env, string? content, string? envContent, CancellationToken ct)
    {
        var marker = Marker(env);
        string suffix = ".stage-" + Guid.NewGuid().ToString("N");
        var entries = new[] { (Path: yaml, Text: content), (Path: env, Text: envContent) };
        var flags = new StringBuilder();
        try
        {
            foreach (var entry in entries)
            {
                if (entry.Text == null) { flags.Append('-'); continue; }
                var path = entry.Path;
                if (Directory.Exists(path) || new FileInfo(path).LinkTarget != null)
                    throw new IOException("Compose hedefi normal bir dosya olmalı.");
                bool exists = File.Exists(path);
                flags.Append(exists ? '1' : '0');
                var temp = path + suffix;
                var opts = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) opts.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                await using (var file = new FileStream(temp, opts))
                {
                    await file.WriteAsync(Encoding.UTF8.GetBytes(entry.Text), ct);
                    file.Flush(true);
                }
                if (exists)
                {
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
                    File.Copy(path, temp + ".bak");
                    File.Move(temp + ".bak", path + ".bak", true);
                }
            }
            await File.WriteAllTextAsync(marker + suffix, MarkerOwner(yaml) + "|" + flags, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(marker + suffix, marker);
            try
            {
                foreach (var entry in entries)
                    if (entry.Text != null) File.Move(entry.Path + suffix, entry.Path, true);
                File.Delete(marker);
            }
            catch
            {
                Recover(yaml, env);
                throw;
            }
        }
        finally
        {
            foreach (var entry in entries)
            {
                File.Delete(entry.Path + suffix);
                File.Delete(entry.Path + suffix + ".bak");
            }
            File.Delete(marker + suffix);
        }
    }
}
