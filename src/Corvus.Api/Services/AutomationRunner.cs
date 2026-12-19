using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;
using Corvus.Api.Services.Docker;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Services;

public sealed class AutomationRunner(AutomationStore store, IAuthService auth, IUserRepository users,
    IDockerService docker, ISystemTunnelManager tunnels, ISystemRepository systems,
    ITelemetryRingBuffer telemetry, IConfiguration config, ILogger<AutomationRunner> log, SetupAccess? setup = null)
{
    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    internal async Task<bool> Admin(string actor)
    {
        if (!auth.IsAuthEnabled) return false;
        var user = await users.GetByUsernameAsync(actor);
        if (user != null) return user.Role == "admin";
        return await users.GetCountAsync() == 0 && await auth.GetUserRoleAsync(actor) == "admin";
    }

    internal async Task<AutomationTarget[]?> Targets(string system, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            IEnumerable<AutomationTarget> items;
            if (system == "local-host")
            {
                if (SystemsEndpoints.IsReadOnlyDocker(config["CORVUS_DOCKER_READ_ONLY"], DockerEndpoint.ConfiguredValue(config)) ||
                    !await docker.IsAvailableAsync(limit.Token)) return null;
                items = (await docker.GetContainersAsync(limit.Token))
                    .Select(c => new AutomationTarget(c.Id, c.Names?.FirstOrDefault()?.TrimStart('/') ?? c.Id));
            }
            else
            {
                if (SystemsEndpoints.IsReadOnlyDocker(config["CORVUS_DOCKER_READ_ONLY"], null) ||
                    !tunnels.IsConnected(system) || await systems.GetByIdAsync(system) == null ||
                    telemetry.GetInventory(system) is not { } inventory) return null;
                items = inventory.Select(c => new AutomationTarget(c.ContainerId, c.Name));
            }
            return items.Where(c => TerminalFrame.FullId(c.Id) && c.Name is { Length: > 0 and <= 256 })
                .DistinctBy(c => c.Id).Take(2048).ToArray();
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    internal async Task<AutomationRun?> Run(AutomationTask task, string? actor, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var run = store.Claim(task, actor, Now);
        if (run == null) return null;
        string outcome = "unconfirmed";
        try
        {
            if (!await Admin(run.Actor)) outcome = "revoked";
            else if (!run.Manual && run.Started - task.Due > 90) outcome = "missed";
            else if (await Targets(task.SystemId, ct) is not { } targets) outcome = "offline";
            else if (!targets.Any(t => t.Id == task.Spec.ContainerId)) outcome = "missing";
            else if (task.SystemId == "local-host" && setup != null && !setup.Allowed(HostFeature.Docker,out _)) outcome = "revoked";
            else if (!run.Manual && !store.ScheduledAccess(task)) outcome = "revoked";
            else
            {
                ct.ThrowIfCancellationRequested();
                var spec = task.Spec;
                if (task.SystemId == "local-host")
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    var result = spec.Action == "start"
                        ? await docker.StartContainerAsync(spec.ContainerId, timeout.Token)
                        : await docker.RestartContainerAsync(spec.ContainerId, timeout.Token);
                    outcome = result.Success ? "success" : "unconfirmed";
                }
                else if (!tunnels.IsConnected(task.SystemId)) outcome = "offline";
                else
                {
                    var reply = await tunnels.SendDockerRequestAsync(task.SystemId,
                        new DockerRpcRequest(spec.Action, ContainerId: spec.ContainerId, HasAdminSession: true),
                        TimeSpan.FromSeconds(30));
                    outcome = reply.Success ? "success" : "unconfirmed";
                }
            }
        }
        catch (Exception)
        {
            log.LogWarning("Automation {RunId} could not be confirmed", run.Id);
        }
        long end = Now;
        store.Complete(task, run, outcome, end);
        return run with { Outcome = outcome, Finished = end };
    }
}
