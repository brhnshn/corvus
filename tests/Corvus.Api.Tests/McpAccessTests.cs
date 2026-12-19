using Corvus.Api.Data;
using Corvus.Api.Mcp;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

public sealed class McpAccessTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("mcp-test-");
    private readonly TemporaryDatabase db;
    private readonly McpAccess access;
    private readonly McpGrant baseline = new("monitor", DateTimeOffset.UtcNow.AddHours(1), false,
        false, false, false, ["local-host"], []);
    private const string Owner = "admin1";

    public McpAccessTests()
    {
        db = new(Path.Combine(dir.FullName, "test.db"));
        DatabaseMigrator.Migrate(db, NullLogger.Instance);
        Execute("INSERT INTO users VALUES ('1','admin1','x','admin','now'),('2','admin2','x','admin','now')");
        Execute("INSERT INTO systems(id,name,created_at,updated_at) VALUES('other','other','now','now')");
        access = new(db, new AuthService(new UserRepository(db), new SettingsRepository(db), new ConfigurationBuilder().Build()));
    }

    private void Execute(string sql)
    {
        using var conn = db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private Task<McpConnection?> Login(string token)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers.Authorization = "Bearer " + token;
        return access.AuthenticateAsync(ctx);
    }

    [Fact]
    public async Task DenyByDefaultAndRotateOnEveryChange()
    {
        var created = access.Save(Owner, baseline)!;
        var c = (await Login(created.Token))!;
        Assert.False(access.Visible(c, "memory_read", false));
        Assert.Null(await Login("session"));
        var updated = access.Save(Owner, baseline with { Revision = 1,
            Permissions = [new("memory_read", "*", "", false)] }, c.Id)!;
        Assert.Null(await Login(created.Token));
        Assert.False(await access.ActiveAsync(c));
        Assert.Null(access.Save(Owner, baseline with { Revision = 1 }, c.Id));
        c = (await Login(updated.Token))!;
        Assert.True(access.Visible(c, "memory_read", false));
        Assert.False(access.Visible(c, "containers_list", false));
        Assert.True((await access.AuthorizeAsync(c,"memory_read","local-host","","{}","",null)).Allowed);
        foreach (var target in new[] { "", "other", "hub", "unknown" })
            Assert.False((await access.AuthorizeAsync(c,"memory_read",target,"","{}","",null)).Allowed);
        Assert.False(access.Revoke("admin2", c.Id));
        Assert.True(access.Revoke(Owner, c.Id));
        Assert.Null(await Login(updated.Token));
    }

    [Fact]
    public async Task SingleApprovalBoundToOwnerParametersResourceAndRevision()
    {
        var container = new string('a', 64);
        var c = access.Save(Owner, baseline with { Permissions = [new("container_restart", "*", container, true)] })!.Connection;
        Task<McpDecision> Call(string? id, string args = "{}", string revision = "1") =>
            access.AuthorizeAsync(c, "container_restart", "local-host", container, args, revision, id);
        Assert.False((await access.AuthorizeAsync(c, "container_restart", "local-host", new string('b',64), "{}", "1", null)).Allowed);
        var request = await Call(null);
        var id = request.ApprovalId!;
        Assert.False(request.Allowed);
        Assert.Equal(id, Assert.Single(access.Approvals(Owner)).Id);
        Assert.False(access.Decide("admin2", id, true));
        using (McpAccess.Bind(c))
        {
            Assert.False(access.Decide(Owner, id, true));
            Assert.Null(access.Save(Owner, baseline with { FullAccess = true }));
            Assert.False(access.Revoke(Owner, c.Id));
        }
        Assert.True(access.Decide(Owner, id, true));
        Assert.False((await Call(id, revision:"2")).Allowed);
        Assert.False((await Call(id, args:"changed")).Allowed);
        Assert.True((await Call(id)).Allowed);
        Assert.False((await Call(id)).Allowed);
    }

    [Fact]
    public async Task FullAccessRetainsBoundariesAndRequiresIndependentApproval()
    {
        Assert.Null(access.Save(Owner, baseline with { IncludeFutureSystems = true }));
        var c = access.Save(Owner, baseline with { FullAccess = true, Hub = true, IncludeFutureSystems = true })!.Connection;
        Assert.False((await access.AuthorizeAsync(c, "memory_read", "other", "", "{}", "", null)).Allowed);
        Execute("INSERT INTO systems(id,name,created_at,updated_at) VALUES('new','new','now','now')");
        Assert.True((await access.AuthorizeAsync(c, "memory_read", "new", "", "{}", "", null)).Allowed);
        var decision = await access.AuthorizeAsync(c, "user_create", "hub", "",
            """{"body":{"username":"newadmin","password":"topsecret","role":"admin"}}""", "", null);
        Assert.False(decision.Allowed);
        var preview = Assert.Single(access.Approvals(Owner)).Preview;
        Assert.Contains("newadmin", preview);
        Assert.DoesNotContain("topsecret", preview);
        Assert.DoesNotContain(access.Log(), entry => entry.ToString().Contains("topsecret"));
        Execute("UPDATE users SET role='viewer' WHERE id='1'");
        Execute("UPDATE users SET role='admin' WHERE id='1'");
        Assert.False(await access.ActiveAsync(c));
    }

    [Fact]
    public async Task ExpiryStopsScheduledWork()
    {
        var c = access.Save(Owner, baseline with { FullAccess = true })!.Connection;
        var store = new AutomationStore(db);
        Assert.True(store.Create("local-host", new AutomationSpec(new string('a',64), "restart", 5,-1), Owner, 1));
        var task = Assert.Single(store.Page("local-host").Tasks);
        using (McpAccess.Bind(c)) Assert.True(store.Change("local-host",task.Id,1,"enable",Owner,2));
        Assert.True(store.ScheduledAccess(task));
        Execute("UPDATE mcp_connections SET expires=1");
        Assert.False(store.ScheduledAccess(task));
        Assert.False(await access.ActiveAsync(c));
    }

    [Fact]
    public async Task CrossSystemOperationsRecheckWholeInventory()
    {
        var full = baseline with { FullAccess = true, Hub = true };
        var partial = access.Save(Owner, full)!.Connection;
        var all = access.Save(Owner, full with { SystemIds = ["local-host", "other"] })!.Connection;
        foreach (string id in new[] { "systems_list", "backups_download", "activity_all", "dashboard_hub_summary", "services_reorder" })
        {
            Assert.False(access.Visible(partial, id, true));
            Assert.True(access.Visible(all, id, true));
        }
        foreach (string id in new[] { "service_read", "service_update", "service_delete", "uptime_read", "uptime_daily" })
        {
            Assert.True(access.Visible(partial, id, false));
            Assert.False((await access.AuthorizeAsync(partial, id, "other", "", "{}", "", null)).Allowed);
            Assert.True((await access.AuthorizeAsync(partial, id, "local-host", "", "{}", "", null)).Allowed);
        }
        Assert.True((await access.AuthorizeAsync(all, "systems_list", "hub", "", "{}", "", null)).Allowed);
        var expanding = access.Save(Owner, full with { SystemIds = ["local-host", "other"], IncludeFutureSystems = true })!.Connection;
        var request = await access.AuthorizeAsync(expanding, "backups_download", "hub", "", "{}", "", null);
        Assert.True(access.Decide(Owner, request.ApprovalId!, true));
        Execute("INSERT INTO systems(id,name,created_at,updated_at) VALUES('new','new','now','now')");
        Assert.False((await access.AuthorizeAsync(expanding, "backups_download", "hub", "", "{}", "", request.ApprovalId)).Allowed);
        Assert.False((await access.AuthorizeAsync(all, "systems_list", "hub", "", "{}", "", null)).Allowed);
        Assert.False(await access.CanExecuteAsync(all, Corvus.Api.Mcp.Catalog.McpCatalog.Find("systems_list")!, "hub", ""));
    }

    [Fact]
    public async Task RestoredSnapshotsAndRollbackCannotReactivateTokens()
    {
        var created = access.Save(Owner, baseline with { FullAccess = true, Hub = true })!;
        var backups = new Corvus.Api.Services.Backups.HubBackups(db, dir.FullName, Path.Combine(dir.FullName, "web"));
        var snapshot = backups.Capture();
        backups.Stage(snapshot.Id, new("RESTORE " + snapshot.Id, true));
        Assert.True(backups.BeforeMigration(true));
        Assert.Null(await Login(created.Token));
        backups.AfterMigration();
        Assert.True(backups.BeforeMigration(true));
        Assert.Null(await Login(created.Token));
    }

    [Fact]
    public async Task ExpiredGrantRenewsOnlyForOwnerWithCurrentRevisionAndFreshToken()
    {
        var issued = access.Save(Owner, baseline)!;
        var id = issued.Connection.Id;
        Execute("UPDATE mcp_connections SET expires=1");
        Assert.Null(await Login(issued.Token));
        var edit = baseline with { Revision = issued.Connection.Revision };
        Assert.Null(access.Save("admin2", edit, id));
        Assert.Null(access.Save(Owner, baseline, id));
        var renewal = access.Save(Owner, edit, id)!;
        Assert.Equal(2, renewal.Connection.Revision);
        Assert.Null(await Login(issued.Token));
        Assert.Equal(id, (await Login(renewal.Token))!.Id);
        Assert.True(access.Revoke(Owner, id));
        Assert.Null(access.Save(Owner, edit with { Revision = 2 }, id));
    }

    [Theory]
    [InlineData("settings_update", """{"body":{"username":"secret","smtp.password":"secret"}}""", "username, smtp.password")]
    [InlineData("system_create", """{"body":{"name":"Sunucu A","environment":"test","notes":"secret"}}""", "name=Sunucu A, environment=test")]
    [InlineData("push_monitor_create", """{"body":{"name":"Durum","token":"secret","expectedIntervalMinutes":10}}""", "name=Durum, expectedIntervalMinutes=10")]
    public async Task ApprovalPreviewShowsOnlySafeFields(string operation, string input, string expected)
    {
        var c = access.Save(Owner, baseline with { FullAccess = true, Hub = true })!.Connection;
        var decision = await access.AuthorizeAsync(c, operation, "hub", "", input, "", null);
        Assert.False(decision.Allowed);
        var approval = Assert.Single(access.Approvals(Owner));
        Assert.Equal(expected, approval.Preview);
        Assert.DoesNotContain("secret", approval.ToString());
    }

    [Fact]
    public async Task AutomationPermissionsResolveTheRealContainerOnThatSystem()
    {
        string container = new('a',64);
        var store = new AutomationStore(db);
        foreach (var id in new[] { container, new string('b',64) })
            Assert.True(store.Create("local-host", new AutomationSpec(id, "restart", 5,-1), Owner, 1));
        var tasks = store.Page("local-host").Tasks;
        var target = tasks.Single(t => t.Spec.ContainerId == container);
        var other = tasks.Single(t => t.Id != target.Id);
        var c = access.Save(Owner, baseline with { Permissions = [new("automation_run", "*", container, true)],
            SystemIds = ["local-host", "other"] })!.Connection;
        Task<McpDecision> Run(string id, string system, string? approval = null) =>
            access.AuthorizeAsync(c, "automation_run", system, id, "{}", "", approval);
        Assert.Equal("denied", (await Run(other.Id, "local-host")).Result);
        Assert.Equal("denied", (await Run(target.Id, "other")).Result);
        var decision = await Run(target.Id, "local-host");
        Assert.Equal(container, Assert.Single(access.Approvals(Owner)).ResourceId);
        Assert.True(access.Decide(Owner, decision.ApprovalId!, true));
        Assert.True(store.Change("local-host", target.Id, 1, "enable", Owner, 2));
        Assert.False((await Run(target.Id, "local-host", decision.ApprovalId)).Allowed);
    }

    public void Dispose() => dir.Delete(true);
}
