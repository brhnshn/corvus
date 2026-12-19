using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;
using Corvus.Api.Mcp.Catalog;
using Corvus.Api.Services.Systems;

namespace Corvus.Api.Mcp;

internal sealed class McpTools(McpAccess access, McpDispatch dispatch, McpJobs jobs, ISystemTunnelManager tunnels)
{
    private sealed class Epoch { public readonly string Value = Guid.NewGuid().ToString("N"); }
    private static readonly ConditionalWeakTable<TunnelConnection, Epoch> Epochs = new();

    private string Revision(string target) => tunnels.GetConnection(target) is { } t
        ? Epochs.GetValue(t, _ => new Epoch()).Value : "none";

    public JsonObject List(McpConnection grant)
    {
        JsonArray list = [];
        bool terminal = false, job = false, download = false;
        foreach (var op in McpCatalog.All)
        {
            if (!access.Visible(grant,op.Id,!op.Targeted)) continue;
            var schema = op.InputSchema;
            schema["properties"]!["approvalId"] = new JsonObject { ["type"]="string",
                ["description"]="Retry the identical request only after a person approves it in Corvus." };
            list.Add((JsonNode)new JsonObject {
                ["name"]=op.Id, ["description"]=op.Description +
                    (op.Terminal ? " Opens a five-minute terminal. Use terminal_read, terminal_write, terminal_close with jobId."
                    : op.LongRunning ? " Returns jobId. Use job_status." : op.Stream ? " Bounded snapshot." : ""),
                ["inputSchema"]=schema,
                ["annotations"]=new JsonObject { ["readOnlyHint"]=op.ReadOnly, ["destructiveHint"]=op.HighRisk }
            });
            download |= op.Id is "backup_download" or "backups_download";
            terminal |= op.Terminal;
            job |= op.LongRunning || op.Terminal;
        }
        if (job)
            foreach (var name in McpJobs.Operations)
            {
                if (!download && name == "job_download") continue;
                if (!terminal && name.StartsWith("terminal_",StringComparison.Ordinal)) continue;
                JsonObject properties = new() { ["jobId"]=new JsonObject { ["type"]="string" } };
                JsonArray required = new((JsonNode)"jobId");
                if (name == "job_download")
                {
                    properties["offset"]=new JsonObject { ["type"]="integer", ["minimum"]=0 };
                    required.Add((JsonNode)"offset");
                }
                if (name == "terminal_write")
                {
                    properties["text"]=new JsonObject { ["type"]="string", ["description"]="Terminal input, include newline to submit." };
                    required.Add((JsonNode)"text");
                }
                list.Add((JsonNode)new JsonObject { ["name"]=name, ["description"]=name.Replace('_',' ')+" for this connection only.",
                    ["inputSchema"]=new JsonObject { ["type"]="object", ["properties"]=properties, ["required"]=required,
                        ["additionalProperties"]=false } });
            }
        return new() { ["tools"]=list };
    }

    public async Task<McpResult> Call(McpConnection grant,string name,JsonElement args,CancellationToken ct)
    {
        if (McpJobs.Operations.Contains(name))
        {
            if (!await access.ActiveAsync(grant)) return McpResult.Error("revoked");
            var status = await jobs.Follow(access,grant,name,args);
            await access.AuditAsync(grant,name,"hub",status.Failed ? "rejected" : "ok");
            return status;
        }
        var op = McpCatalog.Find(name);
        if (op == null) return McpResult.Error("not_available");
        if (!access.Visible(grant,name,!op.Targeted))
        {
            await access.AuditAsync(grant,name,"","denied");
            return McpResult.Error("not_available");
        }
        var approval = McpTransport.Text(args,"approvalId");
        var values = JsonNode.Parse(args.GetRawText())!.AsObject();
        values.Remove("approvalId");
        var payload = values.ToJsonString();
        McpInvocation call;
        try { call = op.Bind(JsonElement.Parse(payload)); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
        { return McpResult.Error("invalid_arguments"); }
        var target = call.SystemId ?? "hub";
        var revision = Revision(target);
        var decision = await access.AuthorizeAsync(grant,name,target,call.ResourceId ?? "",payload,revision,approval);
        if (!decision.Allowed)
            return new(new JsonObject { ["error"]=decision.Result, ["approvalId"]=decision.ApprovalId },true);
        var approvedTunnel = tunnels.GetConnection(target);
        if (revision != (approvedTunnel == null ? "none" : Epochs.GetValue(approvedTunnel, _ => new Epoch()).Value)) return McpResult.Error("connection_changed");
        using var pinned = new McpTarget(target, approvedTunnel);
        if (op.LongRunning || op.Terminal) return jobs.Start(grant,op,call);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        McpResult result;
        try { result = await dispatch.Run(grant,op,call,null,timeout.Token); }
        catch (OperationCanceledException) { result = McpResult.Error("timeout_check_target"); }
        catch (Exception) { result = McpResult.Error("panel_request_failed"); }
        await access.AuditAsync(grant,name,target,result.Failed ? "failed" : "ok");
        return result;
    }
}
