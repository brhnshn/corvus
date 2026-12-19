using Corvus.Api.Data;
using Corvus.Api.Services;
using Corvus.Api.Mcp.Catalog;
using Microsoft.Data.Sqlite;
using static Corvus.Api.Mcp.McpStore;

namespace Corvus.Api.Mcp;

public sealed partial class McpAccess(IDbConnectionFactory db, IAuthService auth)
{
    private readonly McpStore store = new(db);
    private static readonly AsyncLocal<McpConnection?> Current = new();
    internal static McpConnection? Binding => Current.Value;
    private sealed class Scope(McpConnection? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }

    public static IDisposable Bind(McpConnection connection)
    {
        var scope = new Scope(Current.Value);
        Current.Value = connection;
        return scope;
    }

    public Task<McpConnection?> AuthenticateAsync(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!auth.IsAuthEnabled || header.Length != 76 || !header.StartsWith("Bearer cmcp_", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<McpConnection?>(null);
        return Task.FromResult(store.Run(cmd => Load(cmd, "", Hash(header[7..]))?.Connection, true));
    }

    private McpPolicy? Active(SqliteCommand cmd, McpConnection c) =>
        auth.IsAuthEnabled && Load(cmd, c.Id) is { } policy &&
        policy.Connection.Revision == c.Revision && policy.Connection.Owner == c.Owner ? policy : null;

    public Task<bool> ActiveAsync(McpConnection c) =>
        Task.FromResult(store.Run(cmd => Active(cmd, c) != null, true));

    internal static bool MandatoryApproval(McpOperation op) => op.Id is
        "user_create" or "user_role" or "user_delete" or "registration_toggle" or "password_change" or
        "system_create" or "system_token_revoke" or "webhook_token" or "settings_update" or "backups_restore" or
        "backup_download" or "backups_download" or "push_monitor_create" or "push_monitors_list";

    // Unfiltered panel views and global mutations are eligible only for grants spanning every current target.
    internal static bool RequiresAllSystems(McpOperation op) => !op.Targeted && (op.Id is
        "systems_list" or "systems_status" or "events_stream" or "dashboard_hub_summary" or "activity_all" or
        "services_all" or
        "services_reorder" or "status_page" or "incidents_list" or
        "incident_create" or "incident_update" or "incident_resolve" or "incident_delete" or "alerts_list" or
        "alert_read" or "alert_create" or "alert_update" or "alert_delete" ||
        op.Id.StartsWith("backup", StringComparison.Ordinal));

    private static bool InScope(McpPolicy policy, string system) =>
        policy.Connection.SystemIds.Contains(system) ||
        policy.Connection.IncludeFutureSystems && !policy.KnownSystems.Contains(system);

    private static bool Matches(McpPolicy policy, McpOperation op, string system, string? resource, string[] systems, out bool approval)
    {
        approval = false;
        var c = policy.Connection;
        if (op.Targeted)
        {
            if (system is "" or "*" or "hub" || op.LocalOnly && system != "local-host" ||
                op.RemoteOnly && system == "local-host" || !InScope(policy, system)) return false;
        }
        else if (system != "hub" || !c.Hub ||
            RequiresAllSystems(op) && !systems.All(id => InScope(policy, id))) return false;
        bool known = policy.KnownOperations.Contains(op.Id);
        bool allowed = c.FullAccess && known || c.IncludeFutureOperations && !known;
        foreach (var p in c.Permissions)
        {
            if (p.Operation != op.Id || !(p.SystemId == system || op.Targeted && p.SystemId == "*") ||
                resource != null && p.ResourceId != "" && resource != p.ResourceId) continue;
            allowed = true;
            approval |= p.Approval;
        }
        if (MandatoryApproval(op)) approval = true;
        return allowed;
    }

    // Discovery snapshot only. Execution always reloads the policy inside the approval transaction.
    private McpPolicy? discovery;
    private string[]? targets;
    public bool Visible(McpConnection c, string operation, bool hub)
    {
        if (McpCatalog.Find(operation) is not { } op || op.Targeted == hub) return false;
        if (discovery?.Connection.Id != c.Id || discovery.Connection.Revision != c.Revision)
            (discovery, targets) = store.Run(cmd => (Active(cmd, c), Systems(cmd)), true);
        return discovery is { } p && (hub ? Matches(p, op, "hub", null, targets!, out _) :
            targets!.Any(s => Matches(p, op, s, null, targets!, out _)));
    }

    // An automation action carries a task ID. Resolve it on the claimed system before
    // matching the container grant, and bind approvals to the current task revision.
    private static string? Resource(SqliteCommand cmd, McpOperation op, string system, string input, out string taskRevision)
    {
        taskRevision = "";
        if (op.Id is not ("automation_enable" or "automation_disable" or "automation_delete" or "automation_run"))
            return input;
        using var reader = Sql(cmd, "SELECT container_id,revision FROM automations WHERE system_id=@p0 AND id=@p1",
            system, input).ExecuteReader();
        if (!reader.Read()) return null;
        taskRevision = reader.GetInt64(1).ToString();
        return reader.GetString(0);
    }

    public Task<bool> CanExecuteAsync(McpConnection c, McpOperation op, string system, string resource) =>
        Task.FromResult(store.Run(cmd =>
        {
            var systems = Systems(cmd);
            return Active(cmd, c) is { } policy && (!op.Targeted || systems.Contains(system)) &&
                Resource(cmd, op, system, resource, out _) is { } resolved &&
                Matches(policy, op, system, resolved, systems, out _);
        }, true));

    public Task<McpDecision> AuthorizeAsync(McpConnection c, string operation, string systemId,
        string resourceId, string arguments, string revision, string? approvalId) =>
        Task.FromResult(store.Run(cmd =>
        {
            McpDecision decision;
            var systems = Systems(cmd);
            if (Active(cmd, c) is not { } policy || McpCatalog.Find(operation) is not { } op ||
                op.Targeted && !systems.Contains(systemId) ||
                Resource(cmd, op, systemId, resourceId, out var taskRevision) is not { } resolved ||
                !Matches(policy, op, systemId, resolved, systems, out var approval))
                decision = new(false, "denied");
            else if (approval)
            {
                // Approval of an aggregate request cannot silently expand when a new system joins.
                string version = RequiresAllSystems(op) ? Hash(revision) + Hash(string.Join('\0', systems)) : revision;
                if (taskRevision != "") version = Hash(version) + Hash(taskRevision);
                decision = ApproveOnce(cmd, c, operation, systemId, resolved, arguments, version, approvalId);
            }
            else decision = new(true, "allowed");
            Audit(cmd, c, operation, systemId, decision.Result);
            return decision;
        }));

    public Task AuditAsync(McpConnection c, string operation, string systemId, string result)
    {
        store.Run(cmd => { Audit(cmd, c, operation, systemId, result); return true; });
        return Task.CompletedTask;
    }
}
