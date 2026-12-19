using Dapper;

namespace Corvus.Api.Data;

public sealed class DeploymentCheckpoint
{
    public string Id { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string CurrentStep { get; set; } = "";
    public string? OldDigest { get; set; }
    public string? NewDigest { get; set; }
    public bool WasRunning { get; set; }
    public string? ReplacementId { get; set; }
}

public interface IDeploymentJournal
{
    Task CheckpointAsync(string id, bool wasRunning, string? replacementId, string? newDigest = null);
    Task<List<DeploymentCheckpoint>> InterruptedAsync();
}

public partial class DeploymentRepository : IDeploymentJournal
{
    public async Task CheckpointAsync(string id, bool wasRunning, string? replacementId, string? newDigest = null)
    {
        using var conn = _db.CreateConnection();
        var changed = await conn.ExecuteAsync("""
            UPDATE deployments SET was_running = @wasRunning, replacement_id = @replacementId,
                new_digest = COALESCE(@newDigest, new_digest)
            WHERE id = @id AND status = 'in_progress'
            """, new { id, wasRunning, replacementId, newDigest });
        if (changed != 1) throw new InvalidOperationException("Devir kaydı yazılamadı.");
    }

    public async Task<List<DeploymentCheckpoint>> InterruptedAsync()
    {
        using var conn = _db.CreateConnection();
        var rows = await conn.QueryAsync<DeploymentCheckpoint>("""
            SELECT id AS Id, target_id AS TargetId, target_name AS TargetName,
                   current_step AS CurrentStep, old_digest AS OldDigest, new_digest AS NewDigest,
                   was_running AS WasRunning, replacement_id AS ReplacementId
            FROM deployments WHERE status = 'in_progress' AND was_running IS NOT NULL
            """);
        return rows.BufferedList();
    }
}
