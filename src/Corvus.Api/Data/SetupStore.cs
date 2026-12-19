using Corvus.Api.Models;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Data;

public sealed partial class SetupStore(IDbConnectionFactory db)
{
    private SqliteConnection Open() => (SqliteConnection)db.CreateConnection();

    private static SqliteCommand Query(SqliteConnection c, SqliteTransaction? transaction, string sql,
        params (string name, object value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    public SetupStatus Read()
    {
        using var c = Open();
        return State(c, null);
    }

    private static SetupStatus State(SqliteConnection c, SqliteTransaction? tx)
    {
        using var cmd = Query(c, tx, "SELECT step,revision,permissions FROM hub_setup WHERE singleton=1");
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("Missing Hub setup state.");
        int step = row.GetInt32(0);
        return new(step == 1, step is >= 2 and <= 5, step, row.GetInt32(1),
            step < 2 ? null : SetupPolicy.From((HostFeature)row.GetInt32(2)));
    }

    private static void Audit(SqliteConnection c, SqliteTransaction tx, string actor, string action)
    {
        using var cmd = Query(c, tx, """
            INSERT INTO activity_logs(id,actor_username,action_type,category,target_resource,system_id,created_at)
            VALUES(lower(hex(randomblob(16))),$actor,$action,'security','setup','local-host',$now)
            """, ("$actor",actor), ("$action",action), ("$now", DateTime.UtcNow.ToString("O")));
        cmd.ExecuteNonQuery();
    }

    internal SetupStatus? Update(int revision, int next, SetupPolicy? policy, string actor)
    {
        using var c = Open();
        using var tx = c.BeginTransaction(deferred: false);
        var current = State(c, tx);
        if (current.Policy == null || current.Revision != revision) return null;
        bool complete = policy == null;
        if (complete && current.Step != 5) return null;
        if (!complete && (next is < 2 or > 5 || next > current.Step + 1)) return null;
        var old = current.Policy.Flags;
        var flags = policy?.Flags ?? old;
        if (current.Step == 6 || complete) next = 6;
        using var update = Query(c, tx, """
            UPDATE hub_setup SET step=$step, revision=revision+1, permissions=$flags WHERE singleton=1
            """, ("$step",next), ("$flags",(int)flags));
        update.ExecuteNonQuery();
        if (old != flags)
        {
            // Invalidate the prior authorization snapshot even when a feature is re-enabled.
            using var revoke = Query(c, tx, """
                UPDATE mcp_connections SET revoked=1 WHERE revoked=0 AND
                  (json_extract(policy,'$.connection.includeFutureSystems')=1 OR
                   EXISTS(SELECT 1 FROM json_each(policy,'$.connection.systemIds') WHERE value='local-host'));
                """);
            revoke.ExecuteNonQuery();
            if (!flags.HasFlag(HostFeature.Docker))
            {
                using var pause = Query(c, tx, "UPDATE automations SET enabled=0,revision=revision+1 WHERE system_id='local-host' AND enabled=1");
                pause.ExecuteNonQuery();
            }
        }
        Audit(c,tx,actor,complete ? "setup_complete" : "setup_policy");
        var updated = State(c,tx);
        tx.Commit();
        return updated;
    }
}
