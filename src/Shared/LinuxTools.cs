using System.Diagnostics;
using System.Text.Json;

#if CORVUS_AGENT
using Corvus.Agent.Services;
namespace Corvus.Agent.Models;
#else
using Corvus.Api.Services;
namespace Corvus.Api.Models.Systems;
#endif

public sealed record HostProcess(int Pid, string Name, string User, double Cpu, long Ram, string? Identity);
public sealed record HostDisk(string Device, string Type, string Mount, long Total, long Used, long Available);
public sealed record HostJob(string Name, string Schedule, string User, bool Timer, bool Manage);
public sealed record HostInventory(HostProcess[] Processes, HostDisk[] Disks, HostJob[] Jobs, bool Partial, string? SystemId = null)
{
    internal bool Valid(string kind) =>
        Processes is { Length: <= 1024 } && Disks is { Length: <= 256 } && Jobs is { Length: <= 512 } &&
        (kind == "processes" || Processes.Length == 0) && (kind == "storage" || Disks.Length == 0) &&
        (kind == "jobs" || Jobs.Length == 0) &&
        Processes.All(p => p is { Pid: > 0, Name.Length: <= 128, User.Length: <= 64, Ram: >= 0, Cpu: >= 0 }
            && double.IsFinite(p.Cpu) && (p.Identity == null || HostControl.ValidIdentity(p.Identity))) &&
        Disks.All(d => d is { Device.Length: <= 256, Type.Length: <= 64, Mount.Length: <= 512, Total: > 0, Used: >= 0, Available: >= 0 }) &&
        Jobs.All(j => j is { Name.Length: <= 256, Schedule.Length: <= 128, User.Length: <= 64 }
            && (!j.Manage || j.Timer && HostControl.TimerName(j.Name)));
}

public sealed record HostControl(string Action, string Target, string? Identity, string Confirmation)
{
    internal static bool TimerName(string? name) => name is { Length: > 6 and <= 200 } &&
        char.IsAsciiLetterOrDigit(name[0]) && name.EndsWith(".timer", StringComparison.Ordinal) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '@' or '.');

    internal static bool ValidIdentity(string? value) => value is { Length: > 37 and <= 57 }
        && Guid.TryParseExact(value[..36], "D", out _) && value[36] == '-' && value[37..].All(char.IsAsciiDigit);

    internal bool Valid() => Target is { Length: > 0 and <= 200 } && Confirmation == $"{Action} {Target}" &&
        (Action switch
        {
            "TERM" => int.TryParse(Target, out int pid) && pid > 1 && pid.ToString() == Target && ValidIdentity(Identity),
            "start" or "stop" => TimerName(Target) && Identity == null,
            _ => false
        });
}

internal static partial class LinuxTools
{
    private static readonly SemaphoreSlim Slots = new(3);
    private static bool Allowed(string key, string target) =>
        Environment.GetEnvironmentVariable(key)?.Split(',', StringSplitOptions.TrimEntries).Contains(target) == true;

    internal static async Task<DockerRpcResponse> ExecuteAsync(DockerRpcRequest req, CancellationToken ct)
    {
        if (!req.HasAdminSession || !OperatingSystem.IsLinux() || !Slots.Wait(0)) return new(false);
        try
        {
            ct.ThrowIfCancellationRequested();
            switch (req.Action)
            {
                case "host.processes": return new(true, Inventory: Processes(ct));
                case "host.storage": return new(true, Inventory: Storage(await Run("/usr/bin/df", ct, "-PT", "-B1", "-l")));
                case "host.jobs": return new(true, Inventory: await Jobs(ct));
                case "host.control" when req.Control is { } command && command.Valid():
                    if (command.Action == "TERM") return new(Terminate(command, ct));
                    if (!HostTools.SystemdEnabled || !Allowed("CORVUS_MANAGED_TIMERS", command.Target)) return new(false);
                    await Run("/usr/bin/systemctl", ct, "--no-ask-password", "--no-pager", command.Action, "--", command.Target);
                    return new(true);
                default: return new(false);
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return new(false); }
        finally { Slots.Release(); }
    }

    private static async Task<string> Run(string file, CancellationToken ct, params string[] args)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        info.Environment["LC_ALL"] = "C";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        ct.ThrowIfCancellationRequested();
        using var proc = Process.Start(info) ?? throw new IOException();
        try
        {
            var stderr = proc.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            var data = new char[256 * 1024];
            int n = await proc.StandardOutput.ReadBlockAsync(data, timeout.Token);
            if (n == data.Length) throw new InvalidDataException();
            await proc.WaitForExitAsync(timeout.Token);
            await stderr;
            if (proc.ExitCode != 0) throw new IOException();
            return new(data, 0, n);
        }
        finally { if (!proc.HasExited) proc.Kill(); }
    }

    internal static HostInventory Storage(string output)
    {
        List<HostDisk> disks = [];
        bool partial = false;
        foreach (string row in output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            if (disks.Count == 256) { partial = true; break; }
            string[] f = row.Split(' ', 7, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length != 7 || f[0].Length > 256 || f[1].Length > 64 || f[6].Length > 512 ||
                !long.TryParse(f[2], out long total) || !long.TryParse(f[3], out long used) ||
                !long.TryParse(f[4], out long free)) { partial = true; continue; }
            if (total > 0) disks.Add(new(f[0], f[1], f[6], total, used, Math.Max(0, free)));
        }
        return new([], [.. disks], [], partial);
    }

    // Never return cron command arguments, environment variables or comments.
    internal static HostJob? Cron(string line, string source)
    {
        string[] f = line.Split((char[]?)null, 7, StringSplitOptions.RemoveEmptyEntries);
        if (f.Length == 0) return null;
        int n = f[0] is "@reboot" or "@yearly" or "@annually" or "@monthly" or "@weekly" or "@daily" or "@midnight" or "@hourly" ? 1 : 5;
        if (f.Length < n + 2 || f[n].Length > 64 || !f[n].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')) return null;
        if (n == 5 && !f.Take(n).All(field => field.All(c => char.IsAsciiLetterOrDigit(c) || c is '*' or '/' or ',' or '-' or '~'))
            || n == 5 && !char.IsAsciiDigit(f[0][0]) && f[0][0] is not ('*' or '~')) return null;
        string schedule = string.Join(" ", f.Take(n));
        return schedule.Length <= 128 && source.Length <= 256 ? new(source, schedule, f[n], false, false) : null;
    }

    private static async Task<HostInventory> Jobs(CancellationToken ct)
    {
        List<HostJob> jobs = [];
        bool partial = !HostTools.SystemdEnabled;
        if (!partial) try
        {
            string json = await Run("/usr/bin/systemctl", ct, "list-units", "--all", "--type=timer", "--output=json", "--no-pager");
            using var doc = JsonDocument.Parse(json);
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (jobs.Count >= 256) { partial = true; break; }
                var name = row.GetProperty("unit").GetString();
                if (!HostControl.TimerName(name)) { partial = true; continue; }
                jobs.Add(new(name!, row.GetProperty("active").GetString() ?? "-", "systemd", true,
                    Allowed("CORVUS_MANAGED_TIMERS", name!)));
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { partial = true; }
        try
        {
            var files = Directory.Exists("/etc/cron.d") ? Directory.EnumerateFiles("/etc/cron.d") : Enumerable.Empty<string>();
            int count = 0;
            foreach (string path in files.Prepend("/etc/crontab"))
            {
                ct.ThrowIfCancellationRequested();
                if (++count > 64 || jobs.Count >= 512) { partial = true; break; }
                var file = new FileInfo(path);
                if (!file.Exists || file.LinkTarget != null || file.Length > 65536 ||
                    file.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))) { partial = true; continue; }
                int lineNumber = 0;
                foreach (string line in File.ReadLines(path))
                {
                    if (++lineNumber > 1024 || jobs.Count >= 512) { partial = true; break; }
                    if (Cron(line, $"{file.Name}:{lineNumber}") is { } job) jobs.Add(job);
                }
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { partial = true; }
        return new([], [], [.. jobs], partial);
    }
}
