using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Corvus.Api.Data;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Mcp;

internal sealed class McpStore(IDbConnectionFactory db)
{
    internal T Run<T>(Func<SqliteCommand,T> work, bool read = false)
    {
        using var conn = (SqliteConnection)db.CreateConnection();
        using var tx = conn.BeginTransaction(deferred: read);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        var result = work(cmd);
        tx.Commit();
        return result;
    }

    internal static SqliteCommand Sql(SqliteCommand cmd, string sql, params object[] values)
    {
        cmd.CommandText = sql;
        cmd.Parameters.Clear();
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue($"@p{i}", values[i]);
        return cmd;
    }

    internal static T[] Rows<T>(SqliteCommand cmd, JsonTypeInfo<T> type)
    {
        using var reader = cmd.ExecuteReader();
        List<T> rows = [];
        while (reader.Read()) rows.Add(JsonSerializer.Deserialize(reader.GetString(0), type)!);
        return [.. rows];
    }

    internal static string? OwnerId(SqliteCommand cmd, string actor)
    {
        if (Sql(cmd, "SELECT id FROM users WHERE username=@p0 COLLATE NOCASE AND role='admin'", actor)
            .ExecuteScalar() is string id) return id;
        return null;
    }

    internal static McpPolicy? Load(SqliteCommand cmd, string id, string? hash = null)
    {
        using var reader = Sql(cmd, """
            SELECT policy,owner_id,revoked FROM mcp_connections
            WHERE (id=@p0 OR token_hash=@p1) AND expires>@p2
            """, id, hash ?? "", Now).ExecuteReader();
        if (!reader.Read() || reader.GetBoolean(2)) return null;
        var policy = JsonSerializer.Deserialize(reader.GetString(0), Json.McpPolicy)!;
        string ownerId = reader.GetString(1);
        reader.Close();
        return OwnerId(cmd, policy.Connection.Owner) == ownerId ? policy : null;
    }

    internal static string[] Systems(SqliteCommand cmd)
    {
        using var reader = Sql(cmd, "SELECT id FROM systems UNION SELECT 'local-host'").ExecuteReader();
        List<string> systems = [];
        while (reader.Read()) systems.Add(reader.GetString(0));
        return [.. systems];
    }

    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    internal static McpAccessJson Json => McpAccessJson.Default;

    internal static void Audit(SqliteCommand cmd, McpConnection c, string operation, string system, string result)
    {
        var entry = new McpAudit(DateTimeOffset.UtcNow, c.Id, c.Owner, operation, system, result);
        Sql(cmd, "INSERT INTO mcp_audit(entry) VALUES(@p0)", JsonSerializer.Serialize(entry, Json.McpAudit)).ExecuteNonQuery();
        Sql(cmd, "DELETE FROM mcp_audit WHERE seq <= last_insert_rowid()-10000").ExecuteNonQuery();
    }
}
