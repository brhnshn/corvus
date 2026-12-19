using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Xunit;

namespace Corvus.Api.Tests;

public sealed class SetupTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("corvus-setup-");
    private readonly TemporaryDatabase db;
    private readonly SetupStore store;
    public SetupTests()
    {
        db = new(Path.Combine(dir.FullName, "hub.db"));
        DatabaseMigrator.Migrate(db, NullLogger.Instance);
        store = new(db);
    }
    public void Dispose() => dir.Delete(true);

    private object? Sql(string sql)
    {
        using var conn = db.CreateConnection();
        using var command = conn.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static SetupClaim Owner(string code) => new("owner", "temporary-test-password", code);

    [Fact]
    public async Task ConcurrentClaimConsumesCodeOnce()
    {
        var claim = Owner(store.IssueCode()!);
        var results = await Task.WhenAll(Enumerable.Range(0,2).Select(_ =>
            Task.Run(() => new SetupStore(db).Claim(claim))));
        Assert.Single(results, value => value);
        Assert.False(store.Claim(claim));
        Assert.Null(store.IssueCode());
        Assert.Equal(1L, Sql("SELECT count(*) FROM users WHERE role='admin'"));
        Assert.Equal(1L, Sql("SELECT count(*) FROM activity_logs WHERE action_type='setup_claim'"));
        Assert.Equal(DBNull.Value, Sql("SELECT code_digest FROM hub_setup"));
    }

    [Theory]
    [InlineData("/api/containers/{id}/restart", "local-host", HostFeature.Docker)]
    [InlineData("/api/containers/{id}/restart", "node", HostFeature.None)]
    [InlineData("/api/containers/{id}/update", "node", HostFeature.Docker)]
    [InlineData("/api/containers/{id}/update-config", "node", HostFeature.None)]
    [InlineData("/api/containers/{id}/update-config", "local-host", HostFeature.Docker)]
    [InlineData("/api/compose/{projectName}", "node", HostFeature.None)]
    [InlineData("/api/compose/{projectName}", "local-host", HostFeature.Docker)]
    [InlineData("/api/v1/compose/{projectName}/deploy", "node", HostFeature.None)]
    [InlineData("/api/v1/systems/{id}/files", "node", HostFeature.None)]
    [InlineData("/api/v1/systems/{id}/shell", "local-host", HostFeature.Terminal)]
    [InlineData("/api/v1/systems/{id}/systemd", "local", HostFeature.Systemd)]
    [InlineData("/api/v1/systems/systemd/{unitName}/action", "node", HostFeature.Systemd)]
    public void LocalGateOnlyExemptsRoutesThatActuallyTargetAgents(string path, string system, HostFeature expected)
    {
        var ctx = new DefaultHttpContext();
        ctx.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(path), 0, null, path));
        ctx.Request.Method = "POST";
        ctx.Request.RouteValues["id"] = system;
        ctx.Request.Headers["X-System-Id"] = system;
        Assert.Equal(expected, SetupGate.Required(ctx));
    }

    [Fact]
    public void RotationExpiryAndAttemptLimit()
    {
        var first = Owner(store.IssueCode()!);
        var second = Owner(store.IssueCode()!);
        Assert.False(store.Claim(first));
        Sql("UPDATE hub_setup SET expires=unixepoch()-1");
        Assert.False(store.Claim(second));
        var third = Owner(store.IssueCode()!);
        for (int i=0; i<5; i++) Assert.False(store.Claim(first));
        Assert.False(store.Claim(third));
        Assert.True(store.Claim(Owner(store.IssueCode()!)));
    }

    [Fact]
    public void UpgradeKeepsExistingUsersAndPermissions()
    {
        Sql("""
            DROP TABLE hub_setup;
            DELETE FROM SchemaVersions WHERE ScriptName LIKE '%026_setup.sql';
            INSERT INTO users(id,username,password_hash,role,created_at) VALUES('1','existing','unused','admin','t');
            """);
        DatabaseMigrator.Migrate(db, NullLogger.Instance);
        Assert.Null(store.IssueCode());
        var access = new SetupAccess(store);
        Assert.Equal(0, access.Status.Step);
        Assert.True(access.Allowed(HostFeature.Docker, out _));
        Assert.Null(access.Save(0,2,new(false,false,false,false),"existing"));
    }

    [Fact]
    public void PolicyChangeInvalidatesLocalGrantsAndCancelsWork()
    {
        var access = new SetupAccess(store);
        Assert.True(access.Claim(Owner(store.IssueCode()!)));
        Assert.False(access.Allowed(HostFeature.Terminal, out _));
        Assert.NotNull(access.Save(1,3,new(false,false,true,false),"owner"));
        Assert.True(access.Allowed(HostFeature.Terminal,out var stop));
        Sql("""
            INSERT INTO mcp_connections VALUES
            ('a','a','1',1,0,1,'{"connection":{"systemIds":["local-host"]}}'),
            ('b','b','1',1,0,1,'{"connection":{"systemIds":["node"]}}'),
            ('c','c','1',1,0,1,'{"connection":{"includeFutureSystems":true}}');
            """);
        Assert.NotNull(access.Save(2,4,new(false,false,false,false),"owner"));
        Assert.True(stop.IsCancellationRequested);
        Assert.Equal("b",Sql("SELECT id FROM mcp_connections WHERE revoked=0"));
        Assert.False(new SetupAccess(store).Allowed(HostFeature.Terminal, out _));
    }
}
