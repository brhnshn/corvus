using Corvus.Shared;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

// Hub'dan gelen Compose ve systemd RPC eylemlerinin uç sistemde işlenmesi
public partial class AgentDockerClient
{
    private static readonly TimeSpan ComposeUpTimeout = TimeSpan.FromMinutes(10);

    internal void ConfigureComposeEndpoint(System.Diagnostics.ProcessStartInfo startInfo)
    {
        // Keep the CLI on the same Unix socket as Docker RPC, including the default socket.
        startInfo.Environment.Remove("DOCKER_CONTEXT");
        startInfo.Environment["DOCKER_HOST"] = "unix://" + _socketPath;
    }

    private readonly HostTools _tools = HostTools.Current;

    internal AgentDockerClient(string socketPath, HostTools tools) : this(socketPath) => _tools = tools;

    private async Task<DockerRpcResponse> ReadCapabilitiesAsync(CancellationToken ct)
    {
        var tools = _tools;
        var probes = Task.WhenAll(tools.Systemd, tools.Journal, tools.Compose);
        bool docker = false;
        if (File.Exists(_socketPath))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                docker = HostTools.IsInventory(await SendDockerHttpRawAsync("GET", HostTools.InventoryProbe, limit.Token));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException
                or HttpRequestException or OperationCanceledException or UnauthorizedAccessException
                or SocketException or NotSupportedException or ArgumentException or JsonException) { }
        }

        await probes.WaitAsync(ct);
        // managed.up requires the Docker CLI plugin, unlike the Hub's standalone fallback.
        bool files = docker && OperatingSystem.IsLinux();
        return new(true, Capabilities: new(docker, files && await tools.Compose == ComposeCommand.Plugin,
            await tools.Systemd, await tools.Journal, files, docker && TerminalEnabled, docker, AssetManagement: docker && !DockerReadOnly, DockerReadOnly: DockerReadOnly));
    }

    private async Task<DockerRpcResponse> HandleSystemdRpcActionAsync(string action, DockerRpcRequest request, CancellationToken ct)
    {
        // Older agents return "Unknown systemd action" even without a Docker socket.
        if (action == "systemd.capabilities") return await ReadCapabilitiesAsync(ct);
        if (!HostTools.SystemdEnabled) return new DockerRpcResponse(Success: false, Message: "Systemd is disabled.");
        if (!OperatingSystem.IsLinux())
        {
            return new DockerRpcResponse(Success: false, Message: "Systemd is only supported on Linux hosts.");
        }

        try
        {
            if (action == "systemd.list")
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "systemctl",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("list-units");
                psi.ArgumentList.Add("--type=service");
                psi.ArgumentList.Add("--output=json");

                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc == null) return new DockerRpcResponse(Success: false, Message: "Failed to start systemctl.");

                var output = await ProcessOutputReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(9), ct);
                if (output.TimedOut || proc.ExitCode != 0)
                    return new(false, output.TimedOut ? "Command timed out." : output.StdErr.Trim());
                string stdOut = output.StdOut;

                return new DockerRpcResponse(Success: true, Message: stdOut);
            }

            if (action == "systemd.action")
            {
                string unitName = (request.ProjectName ?? "").Trim();
                if (!AgentUnitRegex.IsMatch(unitName))
                {
                    return new DockerRpcResponse(Success: false, Message: "Invalid unit name.");
                }

                string cmdAction = (request.ContainerId ?? "restart").Trim().ToLowerInvariant();
                if (cmdAction is not ("start" or "stop" or "restart" or "enable" or "disable"))
                {
                    return new DockerRpcResponse(Success: false, Message: "Invalid action.");
                }

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "systemctl",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(cmdAction);
                psi.ArgumentList.Add("--");
                psi.ArgumentList.Add(unitName);

                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc == null) return new DockerRpcResponse(Success: false, Message: "Failed to start systemctl.");

                var output = await ProcessOutputReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(14), ct);
                if (output.TimedOut) return new(false, "Action timed out. Outcome unknown.");
                string err = output.StdErr;

                return proc.ExitCode == 0
                    ? new DockerRpcResponse(Success: true, Message: $"Unit {unitName} {cmdAction} executed.")
                    : new DockerRpcResponse(Success: false, Message: err);
            }

            if (action == "systemd.journal")
            {
                var page = await JournalReader.ReadAsync(request.ProjectName ?? "", request.JournalCursor,
                    request.TailLines ?? 100, ct);
                return new(true, Logs: page.Logs, JournalCursor: page.Cursor);
            }

            if (action == "systemd.logs")
            {
                string unitName = (request.ProjectName ?? "").Trim();
                if (!AgentUnitRegex.IsMatch(unitName))
                {
                    return new DockerRpcResponse(Success: false, Message: "Invalid unit name.");
                }

                int tail = Math.Clamp(request.TailLines ?? 100, 1, 1000);
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "journalctl",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-u");
                psi.ArgumentList.Add(unitName);
                psi.ArgumentList.Add("-n");
                psi.ArgumentList.Add(tail.ToString());
                psi.ArgumentList.Add("--no-pager");

                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc == null) return new DockerRpcResponse(Success: false, Message: "Failed to start journalctl.");

                var output = await ProcessOutputReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(9), ct);
                if (output.TimedOut || proc.ExitCode != 0)
                    return new(false, output.TimedOut ? "Command timed out." : output.StdErr.Trim());
                string stdOut = output.StdOut;

                var lines = stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
                return new DockerRpcResponse(Success: true, Logs: lines);
            }

            return new DockerRpcResponse(Success: false, Message: $"Unknown systemd action: {action}");
        }
        catch (Exception ex)
        {
            return new DockerRpcResponse(Success: false, Message: $"Systemd operation failed: {ex.Message}");
        }
    }
}
