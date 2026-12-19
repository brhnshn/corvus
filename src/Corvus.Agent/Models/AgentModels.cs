using System.Text.Json.Serialization;

namespace Corvus.Agent.Models;

public class SystemContainerCacheEntity
{
    public string SystemId { get; set; } = string.Empty;
    public string ContainerId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Image { get; set; }
    public string State { get; set; } = "unknown";
    public string? Status { get; set; }
    public double? CpuPercent { get; set; }
    public long? MemoryBytes { get; set; }
    public string? ComposeProject { get; set; }
    public string PortsJson { get; set; } = "[]";
    public string UpdatedAt { get; set; } = string.Empty;
}

public record AgentTelemetryPayload(
    float CpuPercent,
    ushort CpuCores,
    long RamUsedBytes,
    long RamTotalBytes,
    long DiskUsedBytes,
    long DiskTotalBytes,
    long NetRxBytesSec,
    long NetTxBytesSec,
    float LoadAvg1m,
    float LoadAvg5m,
    float LoadAvg15m,
    List<SystemContainerCacheEntity>? Containers = null
);

public record DockerRpcRequest(
    string Action,
    string? ContainerId = null,
    int? TailLines = 100,
    string? ProjectName = null,
    string? FileContent = null,
    string? EnvContent = null,
    long? ExpiresAtUnixMs = null,
    string? JournalCursor = null,
    string? ComposeRevision = null,
    ResourceLimits? Limits = null,
    bool HasAdminSession = false,
    HostControl? Control = null,
    Corvus.Shared.DockerAssetCommand? AssetCommand = null
);

public record ContainerStatsDto(string ContainerId, double CpuPercent, long MemoryUsageBytes,
    long MemoryLimitBytes, double MemoryPercent, long NetworkRxBytes, long NetworkTxBytes);

public record AgentCapabilities(bool Docker, bool Compose, bool Systemd, bool Journal, bool ComposeFiles,
    bool Terminal = false, bool Resources = false, bool AssetManagement = false, bool DockerReadOnly = false);

public record DockerRpcResponse(
    bool Success,
    string? Message = null,
    List<string>? Logs = null,
    ContainerStatsDto? Stats = null,
    string? JournalCursor = null,
    string? ComposeRevision = null,
    string? FileContent = null,
    string? EnvContent = null,
    AgentCapabilities? Capabilities = null,
    ResourceLimits? Limits = null,
    Corvus.Shared.ComposeProjectSummary[]? Projects = null,
    string[]? ComposeFiles = null,
    Corvus.Shared.DockerAsset[]? Assets = null,
    HostInventory? Inventory = null
);

public record AgentTunnelMessage(
    string Type,
    string? CorrelationId,
    AgentTelemetryPayload? Telemetry,
    DockerRpcRequest? DockerReq = null,
    DockerRpcResponse? DockerRes = null,
    string? Error = null,
    byte[]? Chunk = null,
    int? Part = null,
    int? Parts = null,
    TerminalFrame? Terminal = null
);

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AgentTunnelMessage))]
[JsonSerializable(typeof(AgentTelemetryPayload))]
[JsonSerializable(typeof(DockerRpcRequest))]
[JsonSerializable(typeof(DockerRpcResponse))]
[JsonSerializable(typeof(SystemContainerCacheEntity))]
[JsonSerializable(typeof(List<SystemContainerCacheEntity>))]
public partial class AgentJsonSerializerContext : JsonSerializerContext
{
}
