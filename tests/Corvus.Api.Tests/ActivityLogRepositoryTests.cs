using Corvus.Api.Data;
using Corvus.Api.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Corvus.Api.Tests;

public class ActivityLogRepositoryTests
{
    private class TempDbScope : IDisposable
    {
        public string TempDir { get; }
        public IDbConnectionFactory DbFactory { get; }

        public TempDbScope()
        {
            TempDir = Path.Combine(Path.GetTempPath(), "corvus_activity_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(TempDir);

            DbFactory = new TemporaryDatabase(Path.Combine(TempDir, "corvus.db"));
            DatabaseMigrator.Migrate(DbFactory, NullLogger.Instance);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(TempDir))
                {
                    Directory.Delete(TempDir, true);
                }
            }
            catch { }
        }
    }

    [Fact]
    public async Task BatchRollsBackOnConstraintFailureAndReplayIsIdempotent()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);
        var first = new ActivityLogEntry { ActionType = "start", TargetResource = "lab-a" };
        var second = new ActivityLogEntry { ActionType = "stop", TargetResource = "lab-b" };
        var invalid = new ActivityLogEntry { ActionType = null! };

        var error = await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            repo.InsertBatchAsync([first, invalid, second]));
        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Empty((await repo.GetPagedAsync()).Items);

        await repo.InsertBatchAsync([first, second]);
        await repo.InsertBatchAsync([first, second]);
        await repo.InsertAsync(first);
        var all = await repo.GetPagedAsync();
        Assert.Equal(2, all.TotalCount);
        Assert.Equal(new[] { first.Id, second.Id }.Order(), all.Items.Select(e => e.Id).Order());
    }

    [Fact]
    public async Task GetPagedAsync_CombinesFiltersWithLiteralSearchAndLargeOffset()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);
        var time = DateTime.UtcNow;
        const string term = @"100%_disk\";
        async Task Add(string system, string category, string target, int seconds) =>
            await repo.InsertAsync(new ActivityLogEntry
            {
                ActorUsername = "admin", ActionType = "check", SystemId = system,
                Category = category, TargetResource = target, CreatedAt = time.AddSeconds(seconds)
            });

        await Add("edge", "system", term + "first", 1);
        await Add("edge", "system", term + "second", 2);
        await Add("other", "system", term, 3);
        await Add("edge", "container", term, 4);
        await Add("edge", "system", @"100XXdisk\", 5);

        var second = await repo.GetPagedAsync(2, 1, " SYSTEM ", term, " edge ");
        Assert.Equal(2, second.TotalCount);
        Assert.Equal(2, second.TotalPages);
        var entry = Assert.Single(second.Items);
        Assert.Equal(term + "first", entry.TargetResource);
        Assert.Equal("edge", entry.SystemId);
        Assert.Equal(time.AddSeconds(1), entry.CreatedAt.ToUniversalTime());

        var beyond = await repo.GetPagedAsync(int.MaxValue, 100, "system", term, "edge");
        Assert.Equal(2, beyond.TotalCount);
        Assert.Empty(beyond.Items);
    }

    [Fact]
    public async Task InsertAsync_And_GetPagedAsync_WorksCorrectly()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);

        var entry1 = new ActivityLogEntry
        {
            Category = "container",
            ActionType = "container.restart",
            ActorUsername = "user:admin",
            TargetResource = "web-nginx",
            DetailsJson = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        };

        var entry2 = new ActivityLogEntry
        {
            Category = "alert",
            ActionType = "alert.firing",
            ActorUsername = "system",
            TargetResource = "High CPU Usage",
            DetailsJson = "{}",
            CreatedAt = DateTime.UtcNow
        };

        await repo.InsertAsync(entry1);
        await repo.InsertAsync(entry2);

        var all = await repo.GetPagedAsync(page: 1, limit: 10);
        Assert.Equal(2, all.TotalCount);
        Assert.Equal(2, all.Items.Count);
        Assert.Equal("alert", all.Items[0].Category); // Descending by CreatedAt

        var containerOnly = await repo.GetPagedAsync(page: 1, limit: 10, category: "container");
        Assert.Equal(1, containerOnly.TotalCount);
        Assert.Equal("web-nginx", containerOnly.Items[0].TargetResource);

        var searchResult = await repo.GetPagedAsync(page: 1, limit: 10, search: "nginx");
        Assert.Equal(1, searchResult.TotalCount);
        Assert.Equal("container.restart", searchResult.Items[0].ActionType);
    }

    [Fact]
    public async Task CleanupOldLogsAsync_RemovesOldLogs()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);

        var oldEntry = new ActivityLogEntry
        {
            Category = "system",
            ActionType = "system.startup",
            ActorUsername = "system",
            TargetResource = "system",
            CreatedAt = DateTime.UtcNow.AddDays(-40)
        };

        var recentEntry = new ActivityLogEntry
        {
            Category = "system",
            ActionType = "system.heartbeat",
            ActorUsername = "system",
            TargetResource = "system",
            CreatedAt = DateTime.UtcNow.AddHours(-1)
        };

        await repo.InsertAsync(oldEntry);
        await repo.InsertAsync(recentEntry);

        await repo.CleanupOldLogsAsync(30);

        var remaining = await repo.GetPagedAsync(page: 1, limit: 10);
        Assert.Equal(1, remaining.TotalCount);
        Assert.Equal("system.heartbeat", remaining.Items[0].ActionType);
    }

    [Fact]
    public async Task GetPagedAsync_WithSystemId_FiltersCorrectly()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);

        await repo.InsertAsync(new ActivityLogEntry
        {
            ActionType = "host.action",
            Category = "system",
            TargetResource = "host",
            SystemId = "local-host",
            CreatedAt = DateTime.UtcNow.AddMinutes(-2)
        });

        await repo.InsertAsync(new ActivityLogEntry
        {
            ActionType = "edge.action",
            Category = "system",
            TargetResource = "deneme",
            SystemId = "node-wsl-deneme",
            CreatedAt = DateTime.UtcNow.AddMinutes(-1)
        });

        // 1. Filter by specific node: node-wsl-deneme
        var edgeLogs = await repo.GetPagedAsync(systemId: "node-wsl-deneme");
        Assert.Equal(1, edgeLogs.TotalCount);
        Assert.Equal("edge.action", edgeLogs.Items[0].ActionType);

        // 2. Filter by host: local-host
        var hostLogs = await repo.GetPagedAsync(systemId: "local-host");
        Assert.Equal(1, hostLogs.TotalCount);
        Assert.Equal("host.action", hostLogs.Items[0].ActionType);

        // 3. Filter by all fleet: all
        var allLogs = await repo.GetPagedAsync(systemId: "all");
        Assert.Equal(2, allLogs.TotalCount);
    }

    [Fact]
    public async Task GetPagedAsync_EscapesLikeWildcards_InSearch()
    {
        using var scope = new TempDbScope();
        var repo = new ActivityLogRepository(scope.DbFactory);

        await repo.InsertAsync(new ActivityLogEntry
        {
            Category = "system",
            ActionType = "system.normal",
            ActorUsername = "admin",
            TargetResource = "web-app",
            CreatedAt = DateTime.UtcNow.AddMinutes(-1)
        });

        await repo.InsertAsync(new ActivityLogEntry
        {
            Category = "system",
            ActionType = "system.percent",
            ActorUsername = "admin",
            TargetResource = "100%_disk_alert",
            CreatedAt = DateTime.UtcNow
        });

        var percentOnly = await repo.GetPagedAsync(search: "%");
        Assert.Equal(1, percentOnly.TotalCount);
        Assert.Equal("100%_disk_alert", percentOnly.Items[0].TargetResource);

        var underscoreOnly = await repo.GetPagedAsync(search: "_");
        Assert.Equal(1, underscoreOnly.TotalCount);
        Assert.Equal("100%_disk_alert", underscoreOnly.Items[0].TargetResource);
    }
}
