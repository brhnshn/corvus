using System.Text.Json;
using Microsoft.Data.Sqlite;
using static Corvus.Api.Mcp.McpStore;

namespace Corvus.Api.Mcp;

public sealed partial class McpAccess
{
    private static string Preview(string operation, string arguments)
    {
        List<string> summary = [];
        void Read(JsonElement fields)
        {
            if (fields.ValueKind != JsonValueKind.Object) return;
            foreach (var field in fields.EnumerateObject())
            {
                if (operation == "settings_update")
                {
                    if (summary.Count < 32 && field.Name.Length is > 0 and <= 80 &&
                        field.Name.All(c => char.IsAsciiLetterOrDigit(c) || "-_.:".Contains(c)))
                        summary.Add(field.Name);
                    continue;
                }
                bool label = operation is "system_create" or "push_monitor_create" &&
                    field.Name is "name" or "environment" or "expectedIntervalMinutes" or "gracePeriodMinutes";
                if (!label && field.Name is not ("id" or "role" or "username" or "taskId" or "projectName" or "revision" or
                    "expectedRevision" or "containerId" or "action" or "enabled" or "force" or "removeVolumes" or
                    "intervalMinutes" or "dailyMinute" or "containerName" or "shell")) continue;
                string value = field.Value.ToString();
                if (value.Length is > 0 and <= 128 && value.All(c => char.IsLetterOrDigit(c) || "-_.@".Contains(c) || label && c == ' '))
                    summary.Add($"{field.Name}={value}");
            }
        }
        try
        {
            using var doc = JsonDocument.Parse(arguments);
            if (operation != "settings_update") Read(doc.RootElement);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("body", out var body))
                Read(body);
        }
        catch (JsonException) { }
        return string.Join(", ", summary);
    }

    private static McpDecision ApproveOnce(SqliteCommand cmd, McpConnection c, string operation, string system,
        string resource, string arguments, string revision, string? approvalId)
    {
        // Hash each field before concatenation to preserve boundaries without storing request secrets.
        var digest = Hash(Hash(c.Id) + Hash(c.Revision.ToString()) + Hash(operation) + Hash(system) +
            Hash(resource) + Hash(arguments) + Hash(revision));
        Sql(cmd, "DELETE FROM mcp_approvals WHERE expires<=@p0", Now).ExecuteNonQuery();
        if (approvalId != null)
        {
            int used = Sql(cmd, """
                DELETE FROM mcp_approvals WHERE id=@p0 AND connection_id=@p1 AND revision=@p2
                AND digest=@p3 AND approved=1 AND expires>@p4
                """, approvalId, c.Id, c.Revision, digest, Now).ExecuteNonQuery();
            return used == 1 ? new(true, "approved") : new(false, "invalid_approval");
        }
        if (Sql(cmd, "SELECT id FROM mcp_approvals WHERE connection_id=@p0 AND revision=@p1 AND digest=@p2",
            c.Id, c.Revision, digest).ExecuteScalar() is string id) return new(false, "approval_required", id);
        var request = new McpApproval(Guid.NewGuid().ToString("N"), c.Id, operation, system, resource,
            DateTimeOffset.FromUnixTimeSeconds(Math.Min(Now + 300, c.ExpiresAt.ToUnixTimeSeconds())), digest, Preview(operation, arguments));
        int inserted = Sql(cmd, """
            INSERT INTO mcp_approvals(id,connection_id,revision,digest,expires,request)
            SELECT @p0,@p1,@p2,@p3,@p4,@p5 WHERE (SELECT count(*) FROM mcp_approvals WHERE connection_id=@p1)<100
            """, request.Id, c.Id, c.Revision, digest, request.ExpiresAt.ToUnixTimeSeconds(),
            JsonSerializer.Serialize(request, Json.McpApproval)).ExecuteNonQuery();
        return inserted == 1 ? new(false, "approval_required", request.Id) : new(false, "approval_limit");
    }

    internal McpApproval[] Approvals(string actor) => store.Run(cmd => Rows(Sql(cmd, """
        SELECT a.request FROM mcp_approvals a JOIN mcp_connections c ON c.id=a.connection_id
        WHERE c.owner_id=@p0 AND c.revoked=0 AND a.revision=c.revision AND a.expires>@p1
        AND c.expires>@p1 AND a.approved=0 ORDER BY a.rowid DESC
        """, OwnerId(cmd, actor) ?? "invalid", Now), Json.McpApproval), true);

    internal bool Decide(string actor, string id, bool approve) => store.Run(cmd =>
    {
        if (!auth.IsAuthEnabled || Binding != null ||
            Sql(cmd, "SELECT request FROM mcp_approvals WHERE id=@p0 AND approved=0 AND expires>@p1", id, Now)
                .ExecuteScalar() is not string json) return false;
        var request = JsonSerializer.Deserialize(json, Json.McpApproval)!;
        if (Load(cmd, request.ConnectionId)?.Connection is not { } c ||
            !actor.Equals(c.Owner, StringComparison.OrdinalIgnoreCase)) return false;
        if (Sql(cmd, approve ? "UPDATE mcp_approvals SET approved=1 WHERE id=@p0 AND revision=@p1" :
            "DELETE FROM mcp_approvals WHERE id=@p0 AND revision=@p1", id, c.Revision).ExecuteNonQuery() != 1) return false;
        Audit(cmd, c, request.Operation, request.SystemId, approve ? "owner_approved" : "owner_denied");
        return true;
    });

    internal McpAudit[] Log() => store.Run(cmd =>
        Rows(Sql(cmd, "SELECT entry FROM mcp_audit ORDER BY seq DESC LIMIT 250"), Json.McpAudit), true);
}
