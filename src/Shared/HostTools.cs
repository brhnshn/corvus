using System.Diagnostics;
using System.Text.Json;
#if CORVUS_AGENT
namespace Corvus.Agent.Services;
#else
using Corvus.Api.Utils;

namespace Corvus.Api.Services;
#endif

internal enum ComposeCommand { None, Plugin, Standalone }

// Probe tools only on demand. A single shared task per feature prevents concurrent
// dashboard requests from spawning many processes. Refresh after one minute, including failed probes.
internal sealed class HostTools
{
    internal static bool SystemdEnabled => IsEnabled(Environment.GetEnvironmentVariable("CORVUS_SYSTEMD_ENABLED"));
    internal static bool IsEnabled(string? value) => bool.TryParse(value, out var enabled) && enabled;

    internal static readonly HostTools Current = new(ProbeAsync, OperatingSystem.IsLinux());
    internal const string InventoryProbe = "/containers/json?all=1&limit=1";

    internal static bool IsInventory(byte[] data)
    {
        using var document = JsonDocument.Parse(data);
        var items = document.RootElement;
        if (items.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in items.EnumerateArray())
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("Id", out var id)
                || id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()))
                return false;
        return true;
    }

    private sealed class Probe<T>(TimeProvider clock, Func<Task<T>> run)
    {
        private readonly object _gate = new();
        private Task<T>? _result;
        private long _started;

        public Task<T> Value
        {
            get
            {
                lock (_gate)
                {
                    if (_result is null || (_result.IsCompleted && clock.GetElapsedTime(_started) >= TimeSpan.FromMinutes(1)))
                    {
                        _started = clock.GetTimestamp();
                        _result = run();
                    }
                    return _result;
                }
            }
        }
    }

    private readonly Probe<ComposeCommand> _compose;
    private readonly Probe<bool> _systemd;
    private readonly Probe<bool> _journal;

    internal HostTools(Func<string, string[], Task<bool>> probe, bool linux, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        _compose = new(clock, async () =>
        {
            if (await probe("docker", ["compose", "version"])) return ComposeCommand.Plugin;
            if (await probe("docker-compose", ["version"])) return ComposeCommand.Standalone;
            return ComposeCommand.None;
        });
        // Match the JSON mode used by SystemdServiceClient and require a working bus.
        _systemd = new(clock, () => linux
            ? probe("systemctl", ["list-units", "--type=service", "--output=json", "--no-pager"])
            : Task.FromResult(false));
        // A readable journal can be mounted separately from the systemd bus.
        // Only request metadata. No journal content is logged or returned.
        _journal = new(clock, () => linux
            ? probe("journalctl", ["--quiet", "--no-pager", "-n", "1", "--output=json", "--output-fields=_BOOT_ID"])
            : Task.FromResult(false));
    }

    internal Task<ComposeCommand> Compose => _compose.Value;
    internal Task<bool> Systemd => _systemd.Value;
    internal Task<bool> Journal => _journal.Value;

    private static async Task<bool> ProbeAsync(string executable, string[] arguments)
    {
        if ((executable is "systemctl" or "journalctl") && !SystemdEnabled) return false;
        try
        {
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in arguments) info.ArgumentList.Add(arg);
            using var proc = Process.Start(info);
            if (proc is null) return false;
            var output = await ProcessOutputReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(2), CancellationToken.None);
            if (output.TimedOut || proc.ExitCode != 0) return false;
            var text = output.StdOut.Trim();
            return executable switch
            {
                "systemctl" => text.StartsWith('[') && text.EndsWith(']'),
                "journalctl" => text.StartsWith('{') && text.EndsWith('}'),
                _ => text.Length > 0
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException
            or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
