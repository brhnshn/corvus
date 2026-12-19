using System.Text.Json;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;

namespace Corvus.Api.Endpoints;

public static class BackupEndpoints
{
    private static readonly SemaphoreSlim BackupLock = new(1, 1);

    public static void MapBackupEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api")
            .AddEndpointFilter<CorvusAuthFilter>();

        // Corvus Veritabanı Yedek İndirme (Dahili Sıcak Yedek Snapshot - DoS ve kilit korumalı)
        group.MapGet("/backup/download", DownloadAsync).RequireAdmin();

        // Backup event listesi
        group.MapGet("/backup-events", async (int? limit, IBackupRepository repo, HttpContext context) =>
        {
            var events = await repo.GetRecentAsync(limit ?? 10);
            string? role = context.Items["Corvus_Role"] as string;
            bool isAdmin = string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase);

            foreach (var ev in events)
            {
                if (!isAdmin && !string.IsNullOrEmpty(ev.Token))
                {
                    ev.Token = "***";
                }
            }

            return Results.Ok(events);
        });
    }

    public static async Task<IResult> DownloadAsync(HttpContext context, IDbConnectionFactory db,
        IBackupRepository repo, IEventBroadcaster broadcaster, CancellationToken ct)
    {
        if (!await BackupLock.WaitAsync(TimeSpan.FromSeconds(5), ct))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        string? directory = null;
        try
        {
            if (!File.Exists(db.DatabasePath)) return Results.NotFound();
            directory = Directory.CreateTempSubdirectory("corvus-backup-").FullName;
            string path = Path.Combine(directory, "snapshot.db");
            using (var conn = db.CreateConnection())
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT page_count * page_size FROM pragma_page_count(), pragma_page_size()";
                long required = Convert.ToInt64(cmd.ExecuteScalar());
                var drive = DriveInfo.GetDrives()
                    .Where(d => d.IsReady && directory.StartsWith(d.Name, StringComparison.Ordinal))
                    .MaxBy(d => d.Name.Length);
                if (drive != null && drive.AvailableFreeSpace < required + 16 * 1024 * 1024)
                    return Results.StatusCode(StatusCodes.Status507InsufficientStorage);
                cmd.CommandText = "VACUUM INTO $path";
                var parameter = cmd.CreateParameter();
                parameter.ParameterName = "$path";
                parameter.Value = path;
                cmd.Parameters.Add(parameter);
                cmd.ExecuteNonQuery();
            }

            await using var stream = File.OpenRead(path);
            const string token = "internal_corvus_db";
            async Task RecordAsync(string status, string message)
            {
                await repo.InsertAsync(new BackupEvent
                {
                    Token = token, ReceivedAt = DateTime.UtcNow.ToString("o"),
                    Status = status, SizeBytes = stream.Length, Message = message
                });
                broadcaster.Broadcast("push_received", JsonSerializer.Serialize(
                    new PushReceivedEventPayload(token, status), CorvusJsonSerializerContext.Default.PushReceivedEventPayload));
            }

            await RecordAsync("created", "Veritabanı görüntüsü oluşturuldu.");
            var response = context.Response;
            response.ContentType = "application/x-sqlite3";
            response.ContentLength = stream.Length;
            response.Headers.ContentDisposition = $"attachment; filename=corvus-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db";
            response.Headers.CacheControl = "no-store";
            await stream.CopyToAsync(response.Body, ct);
            await response.Body.FlushAsync(ct);
            await response.CompleteAsync();
            ct.ThrowIfCancellationRequested();
            await RecordAsync("success", "Sunucu aktarımı tamamlandı. İstemci kaydı ve geri yükleme doğrulanmadı.");
            return Results.Empty;
        }
        finally
        {
            try { if (directory != null) Directory.Delete(directory, recursive: true); }
            finally { BackupLock.Release(); }
        }
    }
}
