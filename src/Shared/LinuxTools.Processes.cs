using System.Globalization;
using System.Runtime.InteropServices;

#if CORVUS_AGENT
namespace Corvus.Agent.Models;
#else
namespace Corvus.Api.Models.Systems;
#endif

internal static partial class LinuxTools
{
    [DllImport("libc")] private static extern nint sysconf(int name);
    [DllImport("libc")] private static extern int pidfd_open(int pid, uint flags);
    [DllImport("libc")] private static extern int pidfd_send_signal(int fd, int signal, nint info, uint flags);
    [DllImport("libc")] private static extern int close(int fd);

    internal sealed record Stat(string Name, int Parent, long Ticks, long Start, long Pages);

    internal static Stat ParseStat(string stat)
    {
        int end = stat.LastIndexOf(')');
        int begin = stat.IndexOf('(');
        if (begin < 0 || end <= begin || end + 2 >= stat.Length) throw new FormatException();
        string name = stat[(begin + 1)..end];
        string[] fields = stat[(end + 2)..].Split(' ');
        if (fields.Length < 22) throw new FormatException();
        return new(new string(name.Where(c => !char.IsControl(c)).Take(128).ToArray()), int.Parse(fields[1]),
            long.Parse(fields[11]) + long.Parse(fields[12]), long.Parse(fields[19]), long.Parse(fields[21]));
    }

    private static string? BootId() => File.ReadAllText("/proc/sys/kernel/random/boot_id").Trim();
    private static Stat ReadStat(int pid) => ParseStat(File.ReadAllText($"/proc/{pid}/stat"));
    private static string[] Uids(int pid) => File.ReadLines($"/proc/{pid}/status")
        .First(x => x.StartsWith("Uid:", StringComparison.Ordinal)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[1..];

    private static HashSet<int>? Protected()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CORVUS_TERM_TARGETS"))) return null;
        // Reject a /proc mounted from another PID namespace and protect the complete supervisor chain.
        if (new DirectoryInfo("/proc/self").LinkTarget != Environment.ProcessId.ToString()) return null;
        HashSet<int> ids = [0, 1];
        int pid = Environment.ProcessId;
        for (int i = 0; pid > 1; i++)
        {
            if (i >= 128 || !ids.Add(pid)) return null;
            pid = ReadStat(pid).Parent;
        }
        return ids;
    }

    private static bool Eligible(int pid, Stat stat, string[] ids, HashSet<int>? reserved)
    {
        if (reserved == null || reserved.Contains(pid) || stat.Parent <= 0 ||
            ids.Length != 4 || !int.TryParse(ids[0], out int uid) || uid < 1000 || uid == 65534 || ids.Any(id => id != ids[0]))
            return false;
        string? exe = new FileInfo($"/proc/{pid}/exe").LinkTarget;
        if (exe == null || !exe.StartsWith('/') || !Allowed("CORVUS_TERM_TARGETS", $"{uid}:{exe}")) return false;
        foreach (string name in new[] { Path.GetFileName(exe), stat.Name })
            if (name.Contains("corvus", StringComparison.OrdinalIgnoreCase) ||
                name.ToLowerInvariant() is "init" or "systemd" or "sshd" or "cron" or "crond" or "dockerd" or "containerd"
                    or "supervisord" or "tini" or "dumb-init" or "kubelet" or "runc" or "s6-svscan") return false;
        return !File.ReadLines($"/proc/{pid}/cgroup").Any(s => s.Contains("/system.slice/") ||
            s.Contains("corvus", StringComparison.OrdinalIgnoreCase));
    }

    private static HostInventory Processes(CancellationToken ct)
    {
        var users = new Dictionary<string, string>();
        if (File.Exists("/etc/passwd"))
            foreach (string line in File.ReadLines("/etc/passwd").Take(8192))
            {
                string[] fields = line.Split(':', 4);
                if (fields.Length >= 3 && fields[0].Length <= 64) users.TryAdd(fields[2], fields[0]);
            }
        double uptime = double.Parse(File.ReadAllText("/proc/uptime").Split(' ')[0], CultureInfo.InvariantCulture);
        long hz = sysconf(2); // Linux _SC_CLK_TCK
        if (hz <= 0) throw new InvalidDataException();
        var reserved = Protected();
        var boot = reserved == null ? null : BootId();
        List<HostProcess> rows = [];
        bool partial = false;
        foreach (string dir in Directory.EnumerateDirectories("/proc"))
        {
            ct.ThrowIfCancellationRequested();
            if (!int.TryParse(Path.GetFileName(dir), out int pid)) continue;
            if (rows.Count == 1024) { partial = true; break; }
            try
            {
                Stat stat = ReadStat(pid);
                string[] uids = Uids(pid);
                string? identity = Eligible(pid, stat, uids, reserved) ? $"{boot}-{stat.Start}" : null;
                double age = uptime * hz - stat.Start;
                double cpu = age > 0 ? Math.Round(100d * stat.Ticks / age, 1) : 0;
                rows.Add(new(pid, stat.Name, users.GetValueOrDefault(uids[1], uids[1]), cpu,
                    Math.Max(0, stat.Pages) * Environment.SystemPageSize, identity));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException)
            { partial = true; }
        }
        return new([.. rows.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Ram)], [], [], partial);
    }

    private static bool Terminate(HostControl command, CancellationToken ct)
    {
        int pid = int.Parse(command.Target);
        var reserved = Protected();
        if (reserved == null || reserved.Contains(pid)) return false;
        // Pin the kernel task before checking the boot/start tuple. Never fall back to kill(pid).
        int fd = pidfd_open(pid, 0);
        if (fd < 0) return false;
        try
        {
            Stat stat = ReadStat(pid);
            if (command.Identity != $"{BootId()}-{stat.Start}" || !Eligible(pid, stat, Uids(pid), reserved)) return false;
            ct.ThrowIfCancellationRequested();
            return pidfd_send_signal(fd, 15, 0, 0) == 0;
        }
        finally { close(fd); }
    }
}
