using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Mcp.Catalog;
using Corvus.Api.Models;
using Microsoft.Extensions.Logging.Abstractions;

namespace Corvus.Api.Tests;

public sealed class McpServiceScopeTests
{
    [Fact]
    public async Task Ownership_is_checked_on_every_read_write_and_daily_query()
    {
        var dir = Directory.CreateTempSubdirectory("mcp-scope-");
        try
        {
            var db = new TemporaryDatabase(Path.Combine(dir.FullName, "test.db"));
            DatabaseMigrator.Migrate(db, NullLogger.Instance);
            var services = new ServicesRepository(db);
            var uptime = new UptimeRepository(db);
            var service = await services.CreateManualAsync(new("shared", null, null, null, null), "A");
            string id = service.Id;
            await uptime.InsertAsync(new UptimeCheck { ServiceId = id });
            await uptime.InsertAsync(new UptimeCheck { ServiceId = id, CheckedAt = DateTime.UtcNow.AddDays(-1).ToString("o") });
            await uptime.AggregateDailyStatsAsync();
            Assert.Null(await services.GetByIdAsync(id, "B"));
            Assert.Null(await services.UpdateAsync(id, new("wrong", null, null, null, null, null), "B"));
            Assert.False(await services.DeleteAsync(id, "B"));
            Assert.Empty(await uptime.GetByServiceAsync(id, owner: "B"));
            Assert.Empty(await uptime.GetDailyStatsAsync(id, owner: "B"));
            var denied = await uptime.GetSummaryAsync(id, "7d", "B");
            Assert.Empty(denied.Checks);
            Assert.Equal(0, denied.TotalChecks);
            Assert.Equal(2, (await uptime.GetSummaryAsync(id, "7d", "A")).TotalChecks);
            Assert.Single(await uptime.GetDailyStatsAsync(id, owner: "A"));
            Assert.Equal("shared", (await services.GetByIdAsync(id, "A"))!.Name);
            Assert.Equal("updated", (await services.UpdateAsync(id, new("updated", null, null, null, null, null), "A"))!.Name);
            Assert.True(await services.DeleteAsync(id, "A"));
            Assert.Null(await services.GetByIdAsync(id));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Compose_deploy_binds_revision_to_exact_target()
    {
        var op = McpCatalog.Find("compose_deploy")!;
        var hash = new string('a', 64);
        McpInvocation Call(string id, string revision) => op.Bind(JsonElement.Parse(
            $$"""{"systemId":"{{id}}","projectName":"web","revision":"{{revision}}"}"""));
        Assert.Equal("node:" + hash, Call("node", "node:" + hash).IfMatch);
        Assert.Equal(hash, Call("local-host", hash).IfMatch);
        Assert.Throws<ArgumentException>(() => Call("node", "other:" + hash));
        Assert.Throws<ArgumentException>(() => Call("node", hash));
        Assert.Throws<ArgumentException>(() => Call("local-host", "node:" + hash));
    }
}
