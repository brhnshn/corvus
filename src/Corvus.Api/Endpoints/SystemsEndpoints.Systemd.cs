using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Shared;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Endpoints;

// Yerel ve uzak systemd unit yönetimi ile journalctl log uç noktaları
public static partial class SystemsEndpoints
{
    private static readonly SemaphoreSlim JournalReads = new(8, 8);

    internal static async Task<IResult> ReadJournalAsync(string id, string unitName, int? lines,
        string? cursor, ISystemTunnelManager tunnelManager, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(id) || !JournalReader.Valid(unitName, cursor))
            return Results.BadRequest();
        int limit = Math.Clamp(lines ?? 100, 1, JournalReader.MaxLines);
        if (!JournalReads.Wait(0)) return Results.StatusCode(429);
        try
        {
            var result = new SystemdLogsDto { Unit = unitName };
            if (id is "local" or "local-host")
            {
                if (!OperatingSystem.IsLinux()) return Results.StatusCode(501);
                if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
                var page = await JournalReader.ReadAsync(unitName, cursor, limit, ct);
                result.Logs = page.Logs;
                result.Cursor = page.Cursor;
            }
            else
            {
                if (!tunnelManager.IsConnected(id)) return Results.StatusCode(503);
                ct.ThrowIfCancellationRequested();
                var request = new DockerRpcRequest("systemd.journal", ProjectName: unitName,
                    TailLines: limit, JournalCursor: cursor);
                var rpc = await tunnelManager.SendDockerRequestAsync(id, request, TimeSpan.FromSeconds(6));
                if (!rpc.Success && rpc.Message?.StartsWith("Unknown systemd action", StringComparison.Ordinal) == true)
                    return Results.StatusCode(501);
                if (!rpc.Success && rpc.Message == "Systemd operation failed: " + JournalReader.MissingCursor)
                    return Results.StatusCode(410);
                if (!rpc.Success || rpc.Logs is null || rpc.Logs.Count > limit
                    || rpc.Logs.Any(line => line is null) || rpc.Logs.Sum(line => line.Length) > JournalReader.MaxChars
                    || !JournalReader.Valid(unitName, rpc.JournalCursor)
                    || (rpc.Logs.Count > 0 ? rpc.JournalCursor is null || cursor == rpc.JournalCursor : cursor != rpc.JournalCursor))
                    return Results.StatusCode(502);
                result.Logs = rpc.Logs;
                result.Cursor = rpc.JournalCursor;
            }
            return Results.Json(result, CorvusJsonSerializerContext.Default.SystemdLogsDto);
        }
        catch (InvalidDataException ex) when (ex.Message == JournalReader.MissingCursor)
        {
            return Results.StatusCode(410);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or InvalidDataException
            or System.ComponentModel.Win32Exception or JsonException or FormatException or TimeoutException
            or OperationCanceledException or KeyNotFoundException or ArgumentException or OverflowException or InvalidOperationException)
        {
            return Results.StatusCode(502);
        }
        finally { JournalReads.Release(); }
    }

    private static void MapSystemdEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/{id}/systemd/{unitName}/logs/live", ReadJournalAsync).RequireAdmin();

        // 13. Systemd Servis ve Süreç (Process) Yönetimi (Modül 2.3)
        group.MapGet("/systemd", async (ISystemdServiceClient systemdClient, CancellationToken ct) =>
        {
            if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
            var units = await systemdClient.ListUnitsAsync(ct);
            return Results.Json(units, CorvusJsonSerializerContext.Default.ListSystemdUnitDto);
        });

        group.MapGet("/{id}/systemd", async (
            string id,
            ISystemdServiceClient systemdClient,
            ISystemTunnelManager tunnelManager,
            CancellationToken ct) =>
        {
            if (id == "local-host" || string.Equals(id, "local", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(id))
            {
                if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
                var units = await systemdClient.ListUnitsAsync(ct);
                return Results.Json(units, CorvusJsonSerializerContext.Default.ListSystemdUnitDto);
            }

            if (!tunnelManager.IsConnected(id))
            {
                return Results.StatusCode(502);
            }

            var rpcRes = await tunnelManager.SendDockerRequestAsync(id, new DockerRpcRequest(Action: "systemd.list"), TimeSpan.FromSeconds(10));
            if (!rpcRes.Success || string.IsNullOrWhiteSpace(rpcRes.Message))
            {
                return Results.StatusCode(502);
            }

            try
            {
                var units = SystemdServiceClient.ParseUnits(rpcRes.Message);
                return Results.Json(units, CorvusJsonSerializerContext.Default.ListSystemdUnitDto);
            }
            catch
            {
                return Results.StatusCode(502);
            }
        });

        group.MapPost("/systemd/{unitName}/action", async (
            string unitName,
            SystemdActionRequest request,
            ISystemdServiceClient systemdClient,
            CancellationToken ct) =>
        {
            if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
            var result = await systemdClient.ControlUnitAsync(unitName, request.Action, ct);
            return result.Success
                ? Results.Ok(result)
                : Results.Json(result, CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 400);
        }).RequireAdmin();

        group.MapPost("/{id}/systemd/{unitName}/action", async (
            string id,
            string unitName,
            SystemdActionRequest request,
            ISystemdServiceClient systemdClient,
            ISystemTunnelManager tunnelManager,
            CancellationToken ct) =>
        {
            if (id == "local-host" || string.Equals(id, "local", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(id))
            {
                if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
                var localResult = await systemdClient.ControlUnitAsync(unitName, request.Action, ct);
                return localResult.Success
                    ? Results.Ok(localResult)
                    : Results.Json(localResult, CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 400);
            }

            if (!tunnelManager.IsConnected(id))
            {
                return Results.Json(new GenericApiResponse(false, "Sistem çevrimdışı veya tünel bağlantısı kapalı."), CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 503);
            }

            var rpcReq = new DockerRpcRequest(
                Action: "systemd.action",
                ContainerId: request.Action,
                ProjectName: unitName
            );

            var rpcRes = await tunnelManager.SendDockerRequestAsync(id, rpcReq, TimeSpan.FromSeconds(15));
            return rpcRes.Success
                ? Results.Ok(new GenericApiResponse(true, rpcRes.Message ?? "Eylem tamamlandı."))
                : Results.Json(new GenericApiResponse(false, rpcRes.Message ?? "Eylem başarısız."), CorvusJsonSerializerContext.Default.GenericApiResponse, statusCode: 400);
        }).RequireAdmin();

        group.MapGet("/systemd/{unitName}/logs", async (
            string unitName,
            int? lines,
            ISystemdServiceClient systemdClient,
            CancellationToken ct) =>
        {
            if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
            var logs = await systemdClient.GetUnitLogsAsync(unitName, lines ?? 100, ct);
            return Results.Json(logs, CorvusJsonSerializerContext.Default.SystemdLogsDto);
        }).RequireAdmin();

        group.MapGet("/{id}/systemd/{unitName}/logs", async (
            string id,
            string unitName,
            int? lines,
            ISystemdServiceClient systemdClient,
            ISystemTunnelManager tunnelManager,
            CancellationToken ct) =>
        {
            if (id == "local-host" || string.Equals(id, "local", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(id))
            {
                if (!HostTools.SystemdEnabled) return Results.StatusCode(403);
                var localLogs = await systemdClient.GetUnitLogsAsync(unitName, lines ?? 100, ct);
                return Results.Json(localLogs, CorvusJsonSerializerContext.Default.SystemdLogsDto);
            }

            if (!tunnelManager.IsConnected(id))
            {
                return Results.StatusCode(503);
            }

            var rpcReq = new DockerRpcRequest(
                Action: "systemd.logs",
                ProjectName: unitName,
                TailLines: lines ?? 100
            );

            var rpcRes = await tunnelManager.SendDockerRequestAsync(id, rpcReq, TimeSpan.FromSeconds(15));
            if (!rpcRes.Success) return Results.StatusCode(502);
            var logLines = rpcRes.Logs ?? (rpcRes.Message != null ? [rpcRes.Message] : []);
            return Results.Json(new SystemdLogsDto { Unit = unitName, Logs = logLines }, CorvusJsonSerializerContext.Default.SystemdLogsDto);
        }).RequireAdmin();
    }
}
