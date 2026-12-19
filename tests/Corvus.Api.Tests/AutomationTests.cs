using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

public sealed class AutomationTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("automation-test-");
    private readonly TemporaryDatabase db;
    private readonly AutomationStore store;
    private readonly AutomationSpec spec = new(new string('a', 64), "restart", 5, -1);

    public AutomationTests()
    {
        db = new(Path.Combine(dir.FullName, "test.db"));
        DatabaseMigrator.Migrate(db, NullLogger.Instance);
        store = new(db);
    }

    [Fact]
    public void RestoreRequiresExplicitReactivationEvenWithoutInterruptedRuns()
    {
        Assert.True(store.Create("node", spec, "admin", 10));
        var task = Assert.Single(store.Page("node").Tasks);
        Assert.True(store.Change("node", task.Id, 1, "enable", "admin", 20));
        store.Recover(30, restored: true);
        Assert.Empty(store.Due(900));
        Assert.False(Assert.Single(store.Page("node").Tasks).Enabled);
        Assert.False(store.Change("node", task.Id, 2, "enable", "admin", 40));
    }

    [Fact]
    public void OnlyFullDigestAndFixedActionsWithOneScheduleAreAccepted()
    {
        Assert.True(spec.Valid());
        Assert.False((spec with { ContainerId = "web" }).Valid());
        Assert.False((spec with { Action = "delete" }).Valid());
        Assert.False((spec with { DailyMinute = 0 }).Valid());
        Assert.False((spec with { IntervalMinutes = 4 }).Valid());
        Assert.Equal(400, spec.Next(100));
        var daily = spec with { IntervalMinutes = 0, DailyMinute = 45 };
        Assert.Equal(2700, daily.Next(0));
        Assert.Equal(89100, daily.Next(2700));
    }

    [Fact]
    public void RequiresSelectedSystemAndRejectsConflicts()
    {
        var ctx = new DefaultHttpContext();
        Assert.False(AutomationEndpoints.Matches(ctx, "remote"));
        ctx.Request.Headers["X-System-Id"] = "remote";
        Assert.True(AutomationEndpoints.Matches(ctx, "remote"));
        Assert.False(AutomationEndpoints.Matches(ctx, "local-host"));
        ctx.Request.QueryString = new QueryString("?systemId=local-host");
        Assert.False(AutomationEndpoints.Matches(ctx, "remote"));
    }

    [Fact]
    public void StaleChangesAndOverlappingRunsFailAndRecoveryDoesNotReplay()
    {
        Assert.True(store.Create("node", spec, "admin", 10));
        Assert.False(store.Create("node", spec, "admin", 10));
        var task = Assert.Single(store.Page("node").Tasks);
        Assert.False(task.Enabled);
        Assert.Empty(store.Due(400));
        Assert.False(store.Change("other", task.Id, 1, "enable", "admin", 20));
        Assert.True(store.Change("node", task.Id, 1, "enable", "admin", 20));
        Assert.False(store.Change("node", task.Id, 1, "delete", "admin", 20));
        task = Assert.Single(store.Due(320));
        Assert.NotNull(store.Claim(task, null, 320));
        Assert.Empty(store.Due(321));
        Assert.Null(store.Claim(task, "admin", 321));
        Assert.False(store.Change("node", task.Id, 3, "delete", "admin", 330));
        var reopened = new AutomationStore(db);
        reopened.Recover(500);
        reopened.Recover(501);
        var page = reopened.Page("node");
        Assert.Equal("interrupted", Assert.Single(page.Runs).Outcome);
        Assert.False(Assert.Single(page.Tasks).Enabled);
        Assert.Empty(reopened.Due(9000));
        Assert.True(reopened.Change("node", task.Id, page.Tasks[0].Revision, "delete", "admin", 600));
        Assert.Empty(reopened.Page("node").Runs);
        using var conn = db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM activity_logs WHERE category='automation' AND system_id='node'";
        Assert.Equal(5L, cmd.ExecuteScalar());
    }

    [Fact]
    public void AuditFailureRollsBackClaimAndManualExecutionDoesNotEnable()
    {
        Assert.True(store.Create("node", spec, "admin", 10));
        var task = Assert.Single(store.Page("node").Tasks);
        using var conn = db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "CREATE TRIGGER fail_audit BEFORE INSERT ON activity_logs BEGIN SELECT RAISE(ABORT,'fail'); END;";
        cmd.ExecuteNonQuery();
        Assert.Throws<SqliteException>(() => store.Claim(task, "operator", 50));
        Assert.Empty(store.Page("node").Runs);
        cmd.CommandText = "DROP TRIGGER fail_audit";
        cmd.ExecuteNonQuery();
        var run = store.Claim(task, "operator", 60)!;
        Assert.True(run.Manual);
        store.Complete(task, run, "offline", 61);
        var page = store.Page("node");
        Assert.False(Assert.Single(page.Tasks).Enabled);
        Assert.Equal("offline", Assert.Single(page.Runs).Outcome);
    }

    public void Dispose() => dir.Delete(true);
}
