using System.Diagnostics;
using System.Runtime.InteropServices;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public interface ISystemMetricCollector
{
    AgentTelemetryPayload CollectMetrics();
}

public class SystemMetricCollector : ISystemMetricCollector
{
    // Linux /proc/net points to the calling process. PID 1 in the host mount
    // identifies the host network namespace even from a bridged container.
    private static string ProcPath(string path) =>
        Directory.Exists("/host/proc") ? "/host/proc/" + (path == "net/dev" ? "1/net/dev" : path) : "/proc/" + path;

    private long _lastNetRx = 0;
    private long _lastNetTx = 0;
    private DateTime _lastNetTime = DateTime.UtcNow;

    private long _prevTotalCpu = 0;
    private long _prevIdleCpu = 0;

    public AgentTelemetryPayload CollectMetrics()
    {
        float cpu = GetCpuUsagePercent();
        ushort cores = (ushort)Math.Max(1, Environment.ProcessorCount);
        var (ramUsed, ramTotal) = GetRamUsageBytes();
        var (diskUsed, diskTotal) = GetDiskUsageBytes();
        var (rxSec, txSec) = GetNetworkRateBytesPerSec();
        var (load1, load5, load15) = GetLoadAverages();

        return new AgentTelemetryPayload(
            CpuPercent: cpu,
            CpuCores: cores,
            RamUsedBytes: ramUsed,
            RamTotalBytes: ramTotal,
            DiskUsedBytes: diskUsed,
            DiskTotalBytes: diskTotal,
            NetRxBytesSec: rxSec,
            NetTxBytesSec: txSec,
            LoadAvg1m: load1,
            LoadAvg5m: load5,
            LoadAvg15m: load15
        );
    }

    private float GetCpuUsagePercent()
    {
        // Linux /proc/stat CPU hesaplama (Delta tabanlı)
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && File.Exists(ProcPath("stat")))
        {
            try
            {
                using var reader = new StreamReader(ProcPath("stat"));
                string? firstLine = reader.ReadLine();
                if (!string.IsNullOrWhiteSpace(firstLine) && firstLine.StartsWith("cpu "))
                {
                    var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 5 &&
                        long.TryParse(parts[1], out long user) &&
                        long.TryParse(parts[2], out long nice) &&
                        long.TryParse(parts[3], out long system) &&
                        long.TryParse(parts[4], out long idle))
                    {
                        long iowait = parts.Length > 5 && long.TryParse(parts[5], out long iw) ? iw : 0;
                        long irq = parts.Length > 6 && long.TryParse(parts[6], out long iq) ? iq : 0;
                        long softirq = parts.Length > 7 && long.TryParse(parts[7], out long siq) ? siq : 0;
                        long steal = parts.Length > 8 && long.TryParse(parts[8], out long st) ? st : 0;

                        long total = user + nice + system + idle + iowait + irq + softirq + steal;
                        long idleAll = idle + iowait;

                        long deltaTotal = total - _prevTotalCpu;
                        long deltaIdle = idleAll - _prevIdleCpu;

                        _prevTotalCpu = total;
                        _prevIdleCpu = idleAll;

                        if (deltaTotal > 0 && deltaIdle >= 0 && deltaTotal >= deltaIdle)
                        {
                            double busyDelta = deltaTotal - deltaIdle;
                            return (float)Math.Round((busyDelta * 100.0) / deltaTotal, 1);
                        }
                    }
                }
            }
            catch { }
        }

        return 0.0f;
    }

    private static (long Used, long Total) GetRamUsageBytes()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && File.Exists(ProcPath("meminfo")))
        {
            try
            {
                long totalKb = 0;
                long availableKb = 0;

                foreach (var line in File.ReadLines(ProcPath("meminfo")))
                {
                    if (line.StartsWith("MemTotal:"))
                    {
                        totalKb = ParseMemInfoKb(line);
                    }
                    else if (line.StartsWith("MemAvailable:"))
                    {
                        availableKb = ParseMemInfoKb(line);
                    }

                    if (totalKb > 0 && availableKb > 0) break;
                }

                if (totalKb > 0)
                {
                    long totalBytes = totalKb * 1024L;
                    long usedBytes = (totalKb - availableKb) * 1024L;
                    return (Math.Max(0, usedBytes), totalBytes);
                }
            }
            catch { }
        }

        // Cross-platform GC memory fallback
        long mem = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        long totalRam = mem > 0 ? mem : 0;
        long usedRam = GC.GetTotalMemory(false);
        return (usedRam > 0 ? usedRam : 0, totalRam);
    }

    private static long ParseMemInfoKb(string line)
    {
        var parts = line.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length == 2)
        {
            var numStr = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (long.TryParse(numStr, out long kb)) return kb;
        }
        return 0;
    }

    private static (long Used, long Total) GetDiskUsageBytes()
    {
        try
        {
            if (Directory.Exists("/host"))
            {
                try
                {
                    var hostDrive = new DriveInfo("/host");
                    if (hostDrive.IsReady && hostDrive.TotalSize > 0)
                    {
                        long total = hostDrive.TotalSize;
                        long free = hostDrive.AvailableFreeSpace;
                        return (Math.Max(0, total - free), total);
                    }
                }
                catch { }
            }

            var drives = DriveInfo.GetDrives();
            DriveInfo? bestDrive = null;
            foreach (var d in drives)
            {
                if (d.IsReady && d.TotalSize > 0)
                {
                    if (bestDrive == null || d.TotalSize > bestDrive.TotalSize)
                    {
                        bestDrive = d;
                    }
                }
            }

            if (bestDrive != null)
            {
                long total = bestDrive.TotalSize;
                long free = bestDrive.AvailableFreeSpace;
                return (Math.Max(0, total - free), total);
            }
        }
        catch { }

        return (0, 0);
    }

    private (long RxSec, long TxSec) GetNetworkRateBytesPerSec()
    {
        long currentRx = 0;
        long currentTx = 0;

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && File.Exists(ProcPath("net/dev")))
        {
            try
            {
                foreach (var line in File.ReadLines(ProcPath("net/dev")).Skip(2))
                {
                    var parts = line.Split(':', StringSplitOptions.TrimEntries);
                    if (parts.Length == 2 && !parts[0].StartsWith("lo"))
                    {
                        var stats = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (stats.Length >= 9 &&
                            long.TryParse(stats[0], out long rx) &&
                            long.TryParse(stats[8], out long tx))
                        {
                            currentRx += rx;
                            currentTx += tx;
                        }
                    }
                }
            }
            catch { }
        }

        var now = DateTime.UtcNow;
        double seconds = (now - _lastNetTime).TotalSeconds;

        long rxRate = 0;
        long txRate = 0;

        if (seconds > 0 && _lastNetRx > 0)
        {
            rxRate = (long)Math.Max(0, (currentRx - _lastNetRx) / seconds);
            txRate = (long)Math.Max(0, (currentTx - _lastNetTx) / seconds);
        }

        _lastNetRx = currentRx;
        _lastNetTx = currentTx;
        _lastNetTime = now;

        return (rxRate, txRate);
    }

    private static (float Load1, float Load5, float Load15) GetLoadAverages()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && File.Exists(ProcPath("loadavg")))
        {
            try
            {
                string text = File.ReadAllText(ProcPath("loadavg"));
                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 &&
                    float.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out float l1) &&
                    float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out float l5) &&
                    float.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out float l15))
                {
                    return (l1, l5, l15);
                }
            }
            catch { }
        }

        return (0.0f, 0.0f, 0.0f);
    }
}
