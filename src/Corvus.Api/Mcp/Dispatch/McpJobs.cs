using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Corvus.Api.Mcp.Catalog;

namespace Corvus.Api.Mcp;

internal sealed class McpJobs(IServiceScopeFactory scopes, McpDispatch dispatch, IHostApplicationLifetime lifetime) : BackgroundService
{
    private sealed class Job(McpConnection grant, McpOperation op, McpInvocation invocation, CancellationToken shutdown)
    {
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly McpConnection Grant = grant;
        public readonly McpDownload? Download = op.Id is "backup_download" or "backups_download" ? new() : null;
        public readonly McpOperation Operation = op;
        public readonly string Target = invocation.SystemId ?? "hub";
        public readonly string Resource = invocation.ResourceId ?? "";
        public readonly McpTerminal? Terminal = op.Terminal ? new() : null;
        public readonly CancellationTokenSource Stop = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
        public volatile McpResult? Result;
        public DateTimeOffset RemoveAt = DateTimeOffset.MaxValue;
        public void Cancel()
        {
            Terminal?.Abort();
            try { Stop.Cancel(); } catch (ObjectDisposedException) { }
        }
    }
    private readonly ConcurrentDictionary<string,Job> jobs = new();
    private readonly object gate = new();

    public McpResult Start(McpConnection grant, McpOperation op, McpInvocation invocation)
    {
        Job job;
        lock (gate)
        {
            if (jobs.Count >= 32 || jobs.Values.Count(j => j.Grant.Id == grant.Id && j.Result == null) >= 4)
                return McpResult.Error("job_capacity");
            job = new Job(grant,op,invocation,lifetime.ApplicationStopping);
            jobs[job.Id] = job;
        }
        job.Stop.CancelAfter(TimeSpan.FromMinutes(op.Terminal ? 5 : 15));
        _ = Run(job,op,invocation);
        return new(new JsonObject { ["jobId"]=job.Id, ["state"]="started",
            ["next"]=op.Terminal ? "terminal_read" : "job_status" });
    }

    private async Task Run(Job job, McpOperation op, McpInvocation invocation)
    {
        McpResult outcome;
        try
        {
            outcome = await dispatch.Run(job.Grant,op,invocation,job.Terminal,job.Stop.Token,job.Download);
            if (job.Stop.IsCancellationRequested) outcome = McpResult.Error("cancelled_check_target");
        }
        catch (OperationCanceledException) { outcome = McpResult.Error("cancelled_check_target"); }
        catch (Exception) { outcome = McpResult.Error("job_failed_check_target"); }
        finally { job.Terminal?.Dispose(); }
        if (outcome.Failed) job.Download?.Dispose();
        job.RemoveAt = DateTimeOffset.UtcNow.AddMinutes(job.Download == null ? 3 : 15);
        job.Result = outcome;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<McpAccess>().AuditAsync(job.Grant,op.Id,
                job.Target,outcome.Failed ? "job_failed" : "job_finished");
        }
        catch (Exception) { /* Do not replay a completed operation on audit storage failure. */ }
    }

    public static readonly string[] Operations = ["job_status","job_cancel","job_download","terminal_read","terminal_write","terminal_close"];
    public async Task<McpResult> Follow(McpAccess access,McpConnection grant,string name,JsonElement args)
    {
        var id = McpTransport.Text(args,"jobId");
        if (id == null || !jobs.TryGetValue(id,out var job) || job.Grant.Id != grant.Id ||
            job.Grant.Revision != grant.Revision) return McpResult.Error("job_unavailable");
        if (!await access.CanExecuteAsync(grant,job.Operation,job.Target,job.Resource))
        {
            job.Cancel();
            return McpResult.Error("job_unavailable");
        }
        if (name.StartsWith("terminal_",StringComparison.Ordinal) && job.Terminal == null)
            return McpResult.Error("not_terminal");
        switch (name)
        {
            case "job_download":
                if (job.Download == null || job.Result is not { Failed:false } ||
                    !args.TryGetProperty("offset",out var offset) || offset.ValueKind != JsonValueKind.Number ||
                    !offset.TryGetInt64(out var position)) return McpResult.Error("download_unavailable");
                return job.Download.Read(position);
            case "job_cancel":
            case "terminal_close":
                job.Cancel();
                if (job.Result != null) job.Download?.Dispose();
                return new(new JsonObject { ["state"]="stop_requested" });
            case "terminal_write":
                if (!job.Terminal!.Input(McpTransport.Text(args,"text") ?? "")) return McpResult.Error("input_not_accepted");
                return new(new JsonObject { ["accepted"]=true });
            case "terminal_read":
                var output = job.Terminal!.Read();
                if (job.Result is { Failed:true } failed) output["failure"]=failed.Data?.DeepClone();
                return new(output);
            default:
                var result = job.Result;
                return new(new JsonObject { ["state"]=result == null ? "running" : result.Failed ? "failed" : "finished",
                    ["result"]=result?.Data?.DeepClone() },result?.Failed == true);
        }
    }

    public override void Dispose()
    {
        foreach (var job in jobs.Values) { job.Cancel(); job.Download?.Dispose(); }
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            foreach (var job in jobs.Values)
            {
                if (job.Result != null)
                {
                    if (job.RemoveAt < DateTimeOffset.UtcNow && jobs.TryRemove(job.Id,out _))
                    {
                        job.Download?.Dispose();
                        job.Stop.Dispose();
                    }
                    continue;
                }
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    if (!await scope.ServiceProvider.GetRequiredService<McpAccess>().CanExecuteAsync(job.Grant,job.Operation,job.Target,job.Resource)) job.Cancel();
                }
                catch (Exception) { job.Cancel(); }
            }
        }
    }
}
