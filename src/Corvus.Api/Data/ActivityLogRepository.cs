using Dapper;
using Corvus.Api.Models;

namespace Corvus.Api.Data;

public interface IActivityLogRepository
{
    Task InsertAsync(ActivityLogEntry entry);
    Task InsertBatchAsync(IEnumerable<ActivityLogEntry> entries);
    Task<ActivityLogPagedResult> GetPagedAsync(int page = 1, int limit = 50, string? category = null, string? search = null, string? systemId = null);
    Task CleanupOldLogsAsync(int retentionDays = 90);
}

public class ActivityLogRepository : IActivityLogRepository
{
    private readonly IDbConnectionFactory _db;

    public ActivityLogRepository(IDbConnectionFactory db)
    {
        _db = db;
    }

    public record ActivityLogDbRow(
        string id,
        string actor_username,
        string action_type,
        string category,
        string target_resource,
        string? details_json,
        string? ip_address,
        string created_at,
        string? system_id);

    private static ActivityLogEntry MapToModel(ActivityLogDbRow r) => new()
    {
        Id = r.id,
        ActorUsername = r.actor_username,
        ActionType = r.action_type,
        Category = r.category,
        TargetResource = r.target_resource,
        DetailsJson = r.details_json,
        IpAddress = r.ip_address,
        SystemId = r.system_id ?? "local-host",
        CreatedAt = DateTime.TryParse(r.created_at, out var dt) ? dt : DateTime.UtcNow
    };

    public async Task InsertAsync(ActivityLogEntry entry)
    {
        using var conn = _db.CreateConnection();
        const string sql = @"
            INSERT INTO activity_logs (id, actor_username, action_type, category, target_resource, details_json, ip_address, system_id, created_at)
            VALUES (@Id, @ActorUsername, @ActionType, @Category, @TargetResource, @DetailsJson, @IpAddress, @SystemId, @CreatedAt) ON CONFLICT(id) DO NOTHING;";

        await conn.ExecuteAsync(sql, new
        {
            entry.Id,
            entry.ActorUsername,
            entry.ActionType,
            entry.Category,
            entry.TargetResource,
            entry.DetailsJson,
            entry.IpAddress,
            SystemId = string.IsNullOrWhiteSpace(entry.SystemId) ? "local-host" : entry.SystemId,
            CreatedAt = entry.CreatedAt.ToString("o")
        });
    }

    public async Task InsertBatchAsync(IEnumerable<ActivityLogEntry> entries)
    {
        using var conn = _db.CreateConnection();
        const string sql = @"
            INSERT INTO activity_logs (id, actor_username, action_type, category, target_resource, details_json, ip_address, system_id, created_at)
            VALUES (@Id, @ActorUsername, @ActionType, @Category, @TargetResource, @DetailsJson, @IpAddress, @SystemId, @CreatedAt) ON CONFLICT(id) DO NOTHING;";

        var paramsList = entries.Select(e => new
        {
            e.Id,
            e.ActorUsername,
            e.ActionType,
            e.Category,
            e.TargetResource,
            e.DetailsJson,
            e.IpAddress,
            SystemId = string.IsNullOrWhiteSpace(e.SystemId) ? "local-host" : e.SystemId,
            CreatedAt = e.CreatedAt.ToString("o")
        });

        using var tx = conn.BeginTransaction();
        await conn.ExecuteAsync(sql, paramsList, tx);
        tx.Commit();
    }

    public async Task<ActivityLogPagedResult> GetPagedAsync(int page = 1, int limit = 50, string? category = null, string? search = null, string? systemId = null)
    {
        if (page < 1) page = 1;
        if (limit < 1) limit = 10;
        if (limit > 100) limit = 100;
        long offset = (page - 1L) * limit;

        using var conn = _db.CreateConnection();

        var whereClauses = new List<string>();
        string? searchPattern = null;

        if (!string.IsNullOrWhiteSpace(category) && category.ToLowerInvariant() != "all")
        {
            whereClauses.Add("category = @Category");
            category = category.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(systemId) && systemId.ToLowerInvariant() != "all")
        {
            whereClauses.Add("(system_id = @SystemId OR (@SystemId = 'local-host' AND (system_id IS NULL OR system_id = '' OR system_id = 'local-host')))");
            systemId = systemId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string escapedSearch = search.Trim()
                .Replace("\\", "\\\\")
                .Replace("%", "\\%")
                .Replace("_", "\\_");
            whereClauses.Add("(target_resource LIKE @Search ESCAPE '\\' OR actor_username LIKE @Search ESCAPE '\\' OR action_type LIKE @Search ESCAPE '\\')");
            searchPattern = $"%{escapedSearch}%";
        }

        string whereSql = whereClauses.Count > 0 ? "WHERE " + string.Join(" AND ", whereClauses) : "";

        string countSql = $"SELECT COUNT(*) FROM activity_logs {whereSql};";
        var filters = new { Category = category, SystemId = systemId, Search = searchPattern };
        int totalCount = await conn.ExecuteScalarAsync<int>(countSql, filters);

        string querySql = $@"
            SELECT id, actor_username, action_type, category, target_resource, details_json, ip_address, created_at, system_id
            FROM activity_logs 
            {whereSql} 
            ORDER BY created_at DESC 
            LIMIT @Limit OFFSET @Offset;";

        var rows = await conn.QueryAsync<ActivityLogDbRow>(querySql, new
        {
            filters.Category, filters.SystemId, filters.Search, Limit = limit, Offset = offset
        });
        var items = rows.Select(MapToModel).ToList();

        return new ActivityLogPagedResult
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = limit,
            TotalPages = (int)Math.Ceiling((double)totalCount / limit)
        };
    }

    public async Task CleanupOldLogsAsync(int retentionDays = 90)
    {
        if (retentionDays <= 0) return;
        using var conn = _db.CreateConnection();
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays).ToString("o");
        const string sql = "DELETE FROM activity_logs WHERE created_at < @Cutoff;";
        await conn.ExecuteAsync(sql, new { Cutoff = cutoff });
    }
}
