using Dapper;
using Corvus.Api.Models;

namespace Corvus.Api.Data;

public interface IUptimeRepository
{
    Task<UptimeSummary> GetSummaryAsync(string serviceId, string range, string? owner = null);
    Task InsertAsync(UptimeCheck check);
    Task<List<UptimeCheck>> GetByServiceAsync(string serviceId, string range = "7d", int page = 1, string? owner = null);
    Task<Dictionary<string, double>> Get24hUptimePercentagesAsync();
    Task<Dictionary<string, List<UptimeCheck>>> GetRecentChecksForServicesAsync(IEnumerable<string> serviceIds, int count = 30);
    Task CleanupOldAsync(int retentionDays);
    Task AggregateDailyStatsAsync();
    Task<List<DailyUptimeStat>> GetDailyStatsAsync(string serviceId, int days = 30, string? owner = null);
}

public class UptimeRepository : IUptimeRepository
{
    private readonly IDbConnectionFactory _db;
    private static (DateTime Expiry, Dictionary<string, double>? Dict) _uptimeCache;
    private static readonly object _cacheLock = new();

    public UptimeRepository(IDbConnectionFactory db)
    {
        _db = db;
    }

    public async Task InsertAsync(UptimeCheck check)
    {
        using var conn = _db.CreateConnection();
        var sql = @"
            INSERT INTO uptime_checks (service_id, checked_at, status, response_time_ms, error_message, is_transition)
            VALUES (@ServiceId, @CheckedAt, @Status, @ResponseTimeMs, @ErrorMessage, @IsTransition)";

        await conn.ExecuteAsync(sql, check);
    }

    public sealed record CheckCounts(int TotalChecks, int UpChecks);

    public async Task<UptimeSummary> GetSummaryAsync(string serviceId, string range, string? owner = null)
    {
        // Whole UTC days for long windows, since compacted days cannot be split exactly.
        var now = DateTime.UtcNow;
        var start = range == "24h" ? now.AddHours(-24) : now.Date.AddDays(range == "30d" ? -29 : -6);
        using var conn = _db.CreateConnection();
        const string sql = """
            WITH daily AS (
                SELECT date, total_checks, up_checks FROM uptime_daily_stats
                WHERE service_id = @serviceId AND (@owner IS NULL OR EXISTS (
                SELECT 1 FROM services WHERE id = @serviceId AND missing_since IS NULL
                  AND COALESCE(NULLIF(system_id, ''), 'local-host') = @owner)) AND date >= @day AND @useDaily = 1
            ), counts AS (
                SELECT total_checks, up_checks FROM daily
                UNION ALL
                SELECT COUNT(*), SUM(status = 'up') FROM uptime_checks
                WHERE service_id = @serviceId AND (@owner IS NULL OR EXISTS (
                SELECT 1 FROM services WHERE id = @serviceId AND missing_since IS NULL
                  AND COALESCE(NULLIF(system_id, ''), 'local-host') = @owner)) AND checked_at >= @cutoff
                  AND substr(checked_at, 1, 10) NOT IN (SELECT date FROM daily)
            )
            SELECT SUM(total_checks) AS TotalChecks, COALESCE(SUM(up_checks), 0) AS UpChecks FROM counts
            """;
        var counts = await conn.QuerySingleAsync<CheckCounts>(sql,
            new { serviceId, owner, day = start.ToString("yyyy-MM-dd"), cutoff = start.ToString("o"), useDaily = range != "24h" });
        return new UptimeSummary(counts.TotalChecks, counts.UpChecks, await GetByServiceAsync(serviceId, range, owner: owner));
    }

    public async Task<List<UptimeCheck>> GetByServiceAsync(string serviceId, string range = "7d", int page = 1, string? owner = null)
    {
        int days = range switch
        {
            "24h" => 1,
            "7d" => 7,
            "30d" => 30,
            _ => 7
        };

        string cutoff = DateTime.UtcNow.AddDays(-days).ToString("o");

        using var conn = _db.CreateConnection();
        var sql = @"
            SELECT id AS Id, service_id AS ServiceId, checked_at AS CheckedAt, 
                   status AS Status, response_time_ms AS ResponseTimeMs, error_message AS ErrorMessage,
                   is_transition AS IsTransition
            FROM uptime_checks
            WHERE service_id = @serviceId AND (@owner IS NULL OR EXISTS (
                SELECT 1 FROM services WHERE id = @serviceId AND missing_since IS NULL
                  AND COALESCE(NULLIF(system_id, ''), 'local-host') = @owner)) AND checked_at >= @cutoff
            ORDER BY checked_at DESC, id DESC LIMIT 1000 OFFSET @offset";

        var rows = (await conn.QueryAsync<UptimeCheck>(sql, new { serviceId, owner, cutoff, offset = (Math.Max(1L, page) - 1) * 1000 })).BufferedList();
        rows.Reverse();
        return rows;
    }

    public async Task<Dictionary<string, double>> Get24hUptimePercentagesAsync()
    {
        var now = DateTime.UtcNow;
        lock (_cacheLock)
        {
            if (_uptimeCache.Dict != null && now < _uptimeCache.Expiry)
            {
                return _uptimeCache.Dict;
            }
        }

        string cutoff = now.AddHours(-24).ToString("o");
        using var conn = _db.CreateConnection();
        var sql = @"
            SELECT service_id AS ServiceId, 
                   COUNT(*) AS TotalCount, 
                   SUM(CASE WHEN status = 'up' THEN 1 ELSE 0 END) AS UpCount
            FROM uptime_checks
            WHERE checked_at >= @cutoff
            GROUP BY service_id";

        var rows = await conn.QueryAsync<ServiceUptimeAggRow>(sql, new { cutoff });
        var dict = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            double pct = r.TotalCount > 0 
                ? Math.Round((double)r.UpCount / r.TotalCount * 100.0, 1) 
                : 100.0;
            dict[r.ServiceId] = pct;
        }

        lock (_cacheLock)
        {
            _uptimeCache = (DateTime.UtcNow.AddSeconds(5), dict);
        }

        return dict;
    }

    public async Task<Dictionary<string, List<UptimeCheck>>> GetRecentChecksForServicesAsync(IEnumerable<string> serviceIds, int count = 30)
    {
        var idList = serviceIds?.Distinct().ToList();
        if (idList == null || idList.Count == 0)
        {
            return new Dictionary<string, List<UptimeCheck>>(StringComparer.OrdinalIgnoreCase);
        }

        using var conn = _db.CreateConnection();
        const string sql = """
            SELECT id AS Id, service_id AS ServiceId, checked_at AS CheckedAt,
                   status AS Status, response_time_ms AS ResponseTimeMs, error_message AS ErrorMessage,
                   is_transition AS IsTransition
            FROM uptime_checks WHERE service_id = @id
            ORDER BY checked_at DESC, id DESC LIMIT @count
            """;
        var dict = new Dictionary<string, List<UptimeCheck>>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in idList)
        {
            var rows = (await conn.QueryAsync<UptimeCheck>(sql, new { id, count = Math.Clamp(count, 1, 100) })).BufferedList();
            rows.Reverse();
            dict[id] = rows;
        }
        return dict;
    }

    public async Task AggregateDailyStatsAsync()
    {
        string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        using var conn = _db.CreateConnection();
        var sql = @"
            INSERT OR REPLACE INTO uptime_daily_stats (service_id, date, total_checks, up_checks, avg_response_time_ms)
            SELECT 
                c.service_id,
                substr(c.checked_at, 1, 10) AS date,
                COUNT(*) AS total_checks,
                SUM(CASE WHEN c.status = 'up' THEN 1 ELSE 0 END) AS up_checks,
                CAST(ROUND(AVG(c.response_time_ms)) AS INTEGER) AS avg_response_time_ms
            FROM uptime_checks c
            WHERE substr(c.checked_at, 1, 10) < @today
              AND NOT EXISTS (
                  SELECT 1 FROM uptime_daily_stats s
                  WHERE s.service_id = c.service_id AND s.date = substr(c.checked_at, 1, 10)
              )
            GROUP BY c.service_id, substr(c.checked_at, 1, 10)";

        await conn.ExecuteAsync(sql, new { today });
    }

    public async Task<List<DailyUptimeStat>> GetDailyStatsAsync(string serviceId, int days = 30, string? owner = null)
    {
        int effectiveDays = days > 0 ? days : 30;
        string cutoffDate = DateTime.UtcNow.AddDays(-effectiveDays).ToString("yyyy-MM-dd");

        using var conn = _db.CreateConnection();
        var sql = @"
            SELECT service_id AS ServiceId, 
                   date AS Date, 
                   total_checks AS TotalChecks, 
                   up_checks AS UpChecks, 
                   avg_response_time_ms AS AvgResponseTimeMs
            FROM uptime_daily_stats
            WHERE service_id = @serviceId AND (@owner IS NULL OR EXISTS (
                SELECT 1 FROM services WHERE id = @serviceId AND missing_since IS NULL
                  AND COALESCE(NULLIF(system_id, ''), 'local-host') = @owner)) AND date >= @cutoffDate
            ORDER BY date ASC";

        var rows = await conn.QueryAsync<DailyUptimeStat>(sql, new { serviceId, owner, cutoffDate });
        return rows.BufferedList();
    }

    public async Task CleanupOldAsync(int retentionDays)
    {
        using var conn = _db.CreateConnection();

        // 1. 24 saatten eski ve is_transition = 0 (durum değişimi olmayan önemsiz kontroller) kayıtları sil
        string cutoff24h = DateTime.UtcNow.AddHours(-24).ToString("o");
        await conn.ExecuteAsync(
            "DELETE FROM uptime_checks WHERE checked_at < @cutoff24h AND is_transition = 0",
            new { cutoff24h });

        // 2. retentionDays > 0 ise belirlenen günden eski tüm kayıtları sil
        if (retentionDays > 0)
        {
            string cutoffRetention = DateTime.UtcNow.AddDays(-retentionDays).ToString("o");
            await conn.ExecuteAsync(
                "DELETE FROM uptime_checks WHERE checked_at < @cutoffRetention",
                new { cutoffRetention });
        }

        // 3. 365 günden eski uptime_daily_stats kayıtlarını sil
        string cutoffDaily = DateTime.UtcNow.AddDays(-365).ToString("yyyy-MM-dd");
        await conn.ExecuteAsync(
            "DELETE FROM uptime_daily_stats WHERE date < @cutoffDaily",
            new { cutoffDaily });
    }
}

public record ServiceUptimeAggRow(string ServiceId, int TotalCount, int UpCount);
