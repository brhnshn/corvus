using Corvus.Api.Models;
using Corvus.Api.Mcp;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Data;

// A write transaction covers every state transition and its audit entry. Never hold it during Docker I/O.
public sealed class AutomationStore(IDbConnectionFactory db)
{
    private const string Tasks = """
        SELECT id,system_id,container_id,action,interval_minutes,daily_minute,owner,enabled,due,revision,
            EXISTS(SELECT 1 FROM automation_runs r WHERE task_id=a.id AND finished IS NULL)
        FROM automations a
        """;

    private T Transaction<T>(Func<SqliteCommand,T> work, bool read = false)
    {
        using var conn = (SqliteConnection)db.CreateConnection();
        using var tx = conn.BeginTransaction(deferred: read);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        var result = work(cmd);
        tx.Commit();
        return result;
    }

    private static SqliteCommand Sql(SqliteCommand cmd, string sql, params object[] values)
    {
        cmd.CommandText = sql;
        cmd.Parameters.Clear();
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue($"@p{i}", values[i]);
        return cmd;
    }

    private static AutomationTask[] Read(SqliteCommand cmd)
    {
        List<AutomationTask> rows = [];
        using var r = cmd.ExecuteReader();
        while (r.Read()) rows.Add(new(r.GetString(0), r.GetString(1),
            new(r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5)), r.GetString(6),
            r.GetBoolean(7), r.GetInt64(8), r.GetInt64(9), r.GetBoolean(10)));
        return [.. rows];
    }

    private static void Audit(SqliteCommand cmd, AutomationTask task, string actor, string action)
    {
        Sql(cmd, """
            INSERT INTO activity_logs (id,actor_username,action_type,category,target_resource,system_id,created_at)
            VALUES (@p0,@p1,@p2,'automation',@p3,@p4,@p5)
            """, Guid.NewGuid().ToString("N"), actor, "automation_" + action,
            $"{task.Id} {task.Spec.Action} {task.Spec.ContainerId}", task.SystemId, DateTime.UtcNow.ToString("o")).ExecuteNonQuery();
    }

    internal AutomationPage Page(string system) => Transaction<AutomationPage>(cmd =>
    {
        var tasks = Read(Sql(cmd, Tasks + " WHERE system_id=@p0 ORDER BY due LIMIT 100", system));
        List<AutomationRun> history = [];
        using var r = Sql(cmd, """
            SELECT r.id,r.task_id,r.actor,r.manual,r.started,r.finished,r.outcome FROM automation_runs r
            JOIN automations a ON a.id=r.task_id WHERE a.system_id=@p0 ORDER BY r.started DESC LIMIT 200
            """, system).ExecuteReader();
        while (r.Read()) history.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3),
            r.GetInt64(4), r.IsDBNull(5) ? null : r.GetInt64(5), r.GetString(6)));
        return new(system, false, tasks, [.. history], []);
    }, true);

    internal AutomationTask[] Due(long now) => Transaction(cmd =>
        Read(Sql(cmd, Tasks + " WHERE enabled=1 AND due<=@p0 AND NOT EXISTS(SELECT 1 FROM automation_runs WHERE task_id=a.id AND finished IS NULL) ORDER BY due LIMIT 16", now)), true);

    internal bool Create(string system, AutomationSpec spec, string actor, long now) => Transaction(cmd =>
    {
        if (!spec.Valid()) return false;
        var task = new AutomationTask(Guid.NewGuid().ToString("N"), system, spec, actor, false, spec.Next(now), 1, false);
        int inserted = Sql(cmd, """
            INSERT INTO automations(id,system_id,container_id,action,interval_minutes,daily_minute,owner,due)
            SELECT @p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7
            WHERE (SELECT count(*) FROM automations WHERE system_id=@p1)<100
            ON CONFLICT(system_id,container_id) DO NOTHING
            """, task.Id, system, spec.ContainerId, spec.Action, spec.IntervalMinutes, spec.DailyMinute, actor, task.Due).ExecuteNonQuery();
        if (inserted == 1) Audit(cmd, task, actor, "created");
        return inserted == 1;
    });

    private static AutomationTask? Find(SqliteCommand cmd, string system, string id) =>
        Read(Sql(cmd, Tasks + " WHERE system_id=@p0 AND id=@p1", system, id)).SingleOrDefault();

    internal bool Change(string system, string id, long revision, string operation, string actor, long now) => Transaction(cmd =>
    {
        var task = Find(cmd, system, id);
        if (task == null || task.Running || task.Revision != revision) return false;
        if (operation == "delete")
            Sql(cmd, "DELETE FROM automations WHERE id=@p0", id).ExecuteNonQuery();
        else if (operation is "enable" or "disable" && task.Enabled != (operation == "enable"))
            Sql(cmd, "UPDATE automations SET enabled=@p0,owner=@p1,due=@p2,revision=revision+1 WHERE id=@p3",
                operation == "enable", actor, task.Spec.Next(now), id).ExecuteNonQuery();
        else return false;
        if (operation == "enable")
        {
            var binding = McpAccess.Binding;
            Sql(cmd, "UPDATE automations SET mcp_id=@p0,mcp_revision=@p1 WHERE id=@p2",
                (object?)binding?.Id ?? DBNull.Value, (object?)binding?.Revision ?? DBNull.Value, id).ExecuteNonQuery();
        }
        Audit(cmd, task, actor, operation);
        return true;
    });

    // An immutable task can run only under the exact grant revision that enabled it.
    internal bool ScheduledAccess(AutomationTask task) => Transaction(cmd =>
    {
        using var reader = Sql(cmd, "SELECT mcp_id,mcp_revision FROM automations WHERE id=@p0", task.Id).ExecuteReader();
        if (!reader.Read()) return false;
        if (reader.IsDBNull(0)) return true;
        var id = reader.GetString(0);
        var revision = reader.GetInt32(1);
        reader.Close();
        return McpStore.Load(cmd, id)?.Connection is { } c && c.Owner == task.Owner && c.Revision == revision;
    }, true);

    internal AutomationRun? Claim(AutomationTask task, string? user, long now) => Transaction<AutomationRun?>(cmd =>
    {
        var stored = Find(cmd, task.SystemId, task.Id);
        bool manual = user != null;
        if (stored != task || task.Running || !task.Spec.Valid() ||
            (!manual && (!task.Enabled || task.Due > now))) return null;
        var run = new AutomationRun(Guid.NewGuid().ToString("N"), task.Id, user ?? task.Owner, manual, now, null, "running");
        Sql(cmd, "UPDATE automations SET due=@p0,revision=revision+1 WHERE id=@p1",
            task.Spec.Next(now), task.Id).ExecuteNonQuery();
        Sql(cmd, """
            INSERT INTO automation_runs(id,task_id,actor,manual,started,outcome)
            VALUES(@p0,@p1,@p2,@p3,@p4,'running')
            """, run.Id, task.Id, run.Actor, manual, now).ExecuteNonQuery();
        Audit(cmd, task, run.Actor, manual ? "manual" : "scheduled");
        return run;
    });

    private static void Finish(SqliteCommand cmd, AutomationTask task, string runId, string actor, string outcome, long now)
    {
        if (Sql(cmd, "UPDATE automation_runs SET finished=@p0,outcome=@p1 WHERE id=@p2 AND task_id=@p3 AND finished IS NULL",
            now, outcome, runId, task.Id).ExecuteNonQuery() != 1) return;
        if (outcome is "unconfirmed" or "revoked" or "interrupted")
            Sql(cmd, "UPDATE automations SET enabled=0,revision=revision+1 WHERE id=@p0", task.Id).ExecuteNonQuery();
        Sql(cmd, """
            DELETE FROM automation_runs WHERE task_id=@p0 AND id NOT IN
                (SELECT id FROM automation_runs WHERE task_id=@p0 ORDER BY started DESC,rowid DESC LIMIT 50)
            """, task.Id).ExecuteNonQuery();
        Audit(cmd, task, actor, outcome);
    }

    internal void Complete(AutomationTask task, AutomationRun run, string outcome, long now) => Transaction(cmd =>
    {
        Finish(cmd, task, run.Id, run.Actor, outcome, now);
        return true;
    });

    internal void Recover(long now, bool restored = false) => Transaction(cmd =>
    {
        // Restored tasks must not act on a possibly different Docker environment.
        if (restored)
        {
            foreach (var task in Read(Sql(cmd, Tasks + " WHERE enabled=1")))
                Audit(cmd, task, "system", "disabled-after-restore");
            Sql(cmd, "UPDATE automations SET enabled=0, revision=revision+1 WHERE enabled=1").ExecuteNonQuery();
        }
        var tasks = Read(Sql(cmd, Tasks + " WHERE EXISTS(SELECT 1 FROM automation_runs WHERE task_id=a.id AND finished IS NULL)"));
        foreach (var task in tasks)
        {
            using var reader = Sql(cmd, "SELECT id,actor FROM automation_runs WHERE task_id=@p0 AND finished IS NULL", task.Id).ExecuteReader();
            reader.Read();
            string id = reader.GetString(0), actor = reader.GetString(1);
            reader.Close();
            Finish(cmd, task, id, actor, "interrupted", now);
        }
        return true;
    });
}
