using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Corvus.Api.Mcp.Catalog;
using static Corvus.Api.Mcp.McpStore;

namespace Corvus.Api.Mcp;

public sealed partial class McpAccess
{
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal bool Admin(string actor) => auth.IsAuthEnabled && store.Run(cmd => OwnerId(cmd, actor) != null, true);

    internal McpConnection[] Connections(string actor) => store.Run(cmd =>
    {
        using var reader = Sql(cmd, "SELECT policy,revoked FROM mcp_connections WHERE owner_id=@p0 ORDER BY rowid DESC",
            OwnerId(cmd, actor) ?? "invalid").ExecuteReader();
        List<McpConnection> result = [];
        while (reader.Read())
        {
            var c = JsonSerializer.Deserialize(reader.GetString(0), Json.McpPolicy)!.Connection;
            result.Add(c with { Revoked = reader.GetBoolean(1) });
        }
        return result.ToArray();
    }, true);

    internal static bool ResourceScoped(McpOperation op) =>
        op.Targeted && op.ResourceScoped;

    private static bool Valid(McpGrant g, string[] systems)
    {
        if (!g.FullAccess && (g.IncludeFutureOperations || g.IncludeFutureSystems) ||
            string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > 80 || g.Name.Any(char.IsControl) ||
            g.ExpiresAt.ToUnixTimeSeconds() <= Now || g.ExpiresAt > DateTimeOffset.UtcNow.AddDays(366) ||
            g.SystemIds == null || g.Permissions == null || g.Permissions.Length > 4096 ||
            g.SystemIds.Any(id => id is "hub" or "*" || !systems.Contains(id))) return false;
        foreach (var p in g.Permissions)
        {
            if (p == null || string.IsNullOrEmpty(p.Operation) || McpCatalog.Find(p.Operation) is not { } op ||
                (op.Targeted ? p.SystemId != "*" && !g.SystemIds.Contains(p.SystemId) : !g.Hub || p.SystemId != "hub") ||
                p.ResourceId == null || p.ResourceId.Length != 0 && (g.FullAccess || !ResourceScoped(op) ||
                    p.ResourceId.Length != 64 || !p.ResourceId.All(char.IsAsciiHexDigitLower))) return false;
        }
        return true;
    }

    internal McpCreated? Save(string actor, McpGrant grant, string? id = null) => store.Run<McpCreated?>(cmd =>
    {
        if (Binding != null || !auth.IsAuthEnabled || OwnerId(cmd, actor) is not { } ownerId) return null;
        var systems = Systems(cmd);
        if (!Valid(grant, systems)) return null;
        // Renewal is a panel-only operation. Expired tokens still fail all authentication paths.
        McpPolicy? old = null;
        if (id != null)
        {
            if (Sql(cmd, """
                SELECT policy FROM mcp_connections
                WHERE id=@p0 AND owner_id=@p1 AND revision=@p2 AND revoked=0
                """, id, ownerId, grant.Revision).ExecuteScalar() is not string existing) return null;
            old = JsonSerializer.Deserialize(existing, Json.McpPolicy)!;
            if (!actor.Equals(old.Connection.Owner, StringComparison.OrdinalIgnoreCase)) return null;
        }

        var c = new McpConnection(id ?? Guid.NewGuid().ToString("N"), grant.Name.Trim(), actor, grant.ExpiresAt,
            false, (old?.Connection.Revision ?? 0) + 1, grant.FullAccess, grant.IncludeFutureOperations,
            grant.IncludeFutureSystems, grant.Hub, grant.SystemIds, grant.Permissions);
        var operations = McpCatalog.All.Select(o => o.Id).ToArray();
        // Editing a name or expiry must never expand a previously frozen full grant.
        var policy = new McpPolicy(c,
            old?.Connection.IncludeFutureSystems == true && c.IncludeFutureSystems ? old.KnownSystems : systems,
            old?.Connection.FullAccess == true && c.FullAccess && !old.Connection.IncludeFutureOperations
                ? old.KnownOperations : operations);
        string json = JsonSerializer.Serialize(policy, Json.McpPolicy);
        string token = "cmcp_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if (id == null)
        {
            Sql(cmd, """
                INSERT INTO mcp_connections(id,token_hash,owner_id,revision,expires,policy)
                VALUES(@p0,@p1,@p2,1,@p3,@p4)
                """, c.Id, Hash(token), ownerId, c.ExpiresAt.ToUnixTimeSeconds(), json).ExecuteNonQuery();
        }
        else
        {
            Sql(cmd, "DELETE FROM mcp_approvals WHERE connection_id=@p0", id).ExecuteNonQuery();
            Sql(cmd, "UPDATE mcp_connections SET token_hash=@p4,revision=@p0,expires=@p1,policy=@p2 WHERE id=@p3",
                c.Revision, c.ExpiresAt.ToUnixTimeSeconds(), json, id, Hash(token)).ExecuteNonQuery();
        }
        discovery = null;
        Audit(cmd, c, id == null ? "connection.create" : "connection.update", "hub", "ok");
        return new(c, token);
    });

    internal bool Revoke(string actor, string id) => store.Run(cmd =>
    {
        if (Binding != null || !auth.IsAuthEnabled || OwnerId(cmd, actor) is not { } ownerId ||
            Sql(cmd, "SELECT policy FROM mcp_connections WHERE id=@p0 AND owner_id=@p1", id, ownerId)
                .ExecuteScalar() is not string json) return false;
        Sql(cmd, "UPDATE mcp_connections SET revoked=1 WHERE id=@p0", id).ExecuteNonQuery();
        discovery = null;
        Audit(cmd, JsonSerializer.Deserialize(json, Json.McpPolicy)!.Connection, "connection.revoke", "hub", "ok");
        return true;
    });
}
