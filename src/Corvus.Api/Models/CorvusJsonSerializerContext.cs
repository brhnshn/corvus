using System.Text.Json.Serialization;

namespace Corvus.Api.Models;

public record DashboardSummaryDto(
    int TotalServices,
    int HealthyServices,
    int DegradedServices,
    int DownServices,
    int TotalContainers,
    int RunningContainers,
    BackupEvent? LastBackup,
    SystemMetric? LatestMetrics
);

public record CreateServiceRequest(
    string Name,
    string? Description,
    string? Url,
    string? Icon,
    string? Category,
    string? HealthCheckUrl = null,
    string? CheckType = "http",
    int? Port = null,
    bool? IsPublic = false,
    bool? IsUptimeEnabled = null,
    int? CheckInterval = 60,
    int? MaxRetries = 1,
    int? RetryInterval = 30,
    int? TimeoutSeconds = 5,
    bool? IgnoreTls = false,
    string? AcceptedStatusCodes = "200-299",
    string? HttpMethod = "GET",
    string? ExpectedBody = null,
    List<string>? Tags = null,
    string? SystemId = null
);

public record UpdateServiceRequest(
    string Name,
    string? Description,
    string? Url,
    string? Icon,
    string? Category,
    string? HealthCheckUrl,
    string? CheckType = null,
    int? Port = null,
    bool? IsPublic = null,
    bool? IsUptimeEnabled = null,
    int? CheckInterval = null,
    int? MaxRetries = null,
    int? RetryInterval = null,
    int? TimeoutSeconds = null,
    bool? IgnoreTls = null,
    string? AcceptedStatusCodes = null,
    string? HttpMethod = null,
    string? ExpectedBody = null,
    List<string>? Tags = null
);

public record UpdateContainerTagsRequest(
    List<string> Tags
);

public record TestConnectionRequest(
    string? CheckType = "http",
    string? Url = null,
    int? Port = null,
    int? TimeoutSeconds = 5,
    bool? IgnoreTls = false,
    string? ExpectedBody = null
);

public record TestConnectionResponse(
    bool Success,
    int? StatusCode,
    long ResponseTimeMs,
    string Message
);

public record ContainerStatsDto(
    string ContainerId,
    double CpuPercent,
    long MemoryUsageBytes,
    long MemoryLimitBytes,
    double MemoryPercent,
    long NetworkRxBytes,
    long NetworkTxBytes
);

public record CreatePushMonitorRequest(
    string Name,
    string? Token,
    int ExpectedIntervalMinutes = 1440,
    int GracePeriodMinutes = 60
);

public record UpdatePushMonitorRequest(
    string Name,
    int ExpectedIntervalMinutes,
    int GracePeriodMinutes
);

public record ReorderServicesRequest(
    List<string> ServiceIds
);

public record PublicServiceDto(
    string Id,
    string Name,
    string? Description,
    string? Url,
    string? Icon,
    string? Category,
    string Status,
    int? SslExpiryDays,
    double? UptimePercentage,
    List<UptimeCheck> RecentChecks
);

public record PublicStatusPageDto(
    string SystemStatus,
    List<PublicServiceDto> Services,
    string GeneratedAt,
    bool Enabled = true,
    string? Message = null,
    List<ServiceIncidentDto>? Incidents = null
);

public record ServerEventDto(
    string EventType,
    string PayloadJson,
    string Timestamp,
    long Sequence = 0
);

public record PushBackupRequest(
    string Status,
    long? SizeBytes,
    string? Message
);

public record AuthLoginRequest(
    string Username,
    string Password
);

public record PushReceivedEventPayload(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("status")] string Status
);

public record ContainerTagsUpdatedEventPayload(
    [property: JsonPropertyName("containerId")] string ContainerId,
    [property: JsonPropertyName("tags")] List<string> Tags
);

public record ContainerDeletedEventPayload(
    [property: JsonPropertyName("containerId")] string ContainerId
);

public record ContainerResourcesUpdatedEventPayload(
    [property: JsonPropertyName("containerId")] string ContainerId,
    [property: JsonPropertyName("cpuCores")] double? CpuCores,
    [property: JsonPropertyName("memoryMb")] long? MemoryMb,
    [property: JsonPropertyName("restartPolicy")] string? RestartPolicy,
    [property: JsonPropertyName("maximumRetryCount")] int? MaximumRetryCount,
    [property: JsonPropertyName("systemId")] string? SystemId = null
);

public record AuthRegisterRequest(
    string Username,
    string Password
);

public record ToggleRegistrationRequest(
    bool Enabled
);

public record AuthStatusResponse(
    bool AuthEnabled,
    bool IsAuthenticated,
    string? Username,
    string? Role,
    bool HasUsers,
    bool RegistrationEnabled
);

public record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword
);

public record CreateUserRequest(
    string Username,
    string Password,
    string Role
);

public record UpdateUserRoleRequest(
    string Role
);

public record UserDto(
    string Id,
    string Username,
    string Role,
    string CreatedAt
);

public record GenericApiResponse(bool Success, string? Message)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("revision")]
    public string? Revision { get; init; }
}

public record ContainerLogsDto(
    string ContainerId,
    List<string> Lines
);

public record TestNotificationRequest(
    string Channel,
    string? WebhookUrl = null,
    string? BotToken = null,
    string? ChatId = null,
    string? SmtpHost = null,
    int? SmtpPort = null,
    string? SmtpUser = null,
    string? SmtpPass = null,
    string? SmtpFrom = null,
    string? SmtpFromName = null,
    string? SmtpTo = null,
    bool? SmtpTls = null
);

public record NotificationResult(
    bool Success,
    string Message
);

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Corvus.Api.Services.Backups.SnapshotInfo))]
[JsonSerializable(typeof(Corvus.Api.Services.Backups.BackupPolicy))]
[JsonSerializable(typeof(Corvus.Api.Services.Backups.RestoreRequest))]
[JsonSerializable(typeof(Corvus.Api.Services.Backups.BackupView))]
[JsonSerializable(typeof(AutomationPage))]
[JsonSerializable(typeof(AutomationSpec))]
[JsonSerializable(typeof(AutomationRun))]
[JsonSerializable(typeof(AutomationChange))]
[JsonSerializable(typeof(DockerContainerInfo))]
[JsonSerializable(typeof(List<DockerContainerInfo>))]
[JsonSerializable(typeof(DockerPortInfo))]
[JsonSerializable(typeof(List<DockerPortInfo>))]
[JsonSerializable(typeof(DockerVersionInfo))]
[JsonSerializable(typeof(DockerContainerInspectInfo))]
[JsonSerializable(typeof(DockerContainerConfig))]
[JsonSerializable(typeof(DockerContainerState))]
[JsonSerializable(typeof(DockerContainerHealth))]
[JsonSerializable(typeof(Service))]
[JsonSerializable(typeof(List<Service>))]
[JsonSerializable(typeof(ServiceOverride))]
[JsonSerializable(typeof(List<ServiceOverride>))]
[JsonSerializable(typeof(SystemMetric))]
[JsonSerializable(typeof(List<SystemMetric>))]
[JsonSerializable(typeof(UptimeSummary))]
[JsonSerializable(typeof(UptimeCheck))]
[JsonSerializable(typeof(List<UptimeCheck>))]
[JsonSerializable(typeof(BackupEvent))]
[JsonSerializable(typeof(List<BackupEvent>))]
[JsonSerializable(typeof(PushMonitor))]
[JsonSerializable(typeof(List<PushMonitor>))]
[JsonSerializable(typeof(DashboardSummaryDto))]
[JsonSerializable(typeof(CreateServiceRequest))]
[JsonSerializable(typeof(UpdateServiceRequest))]
[JsonSerializable(typeof(PushBackupRequest))]
[JsonSerializable(typeof(AuthLoginRequest))]
[JsonSerializable(typeof(AuthRegisterRequest))]
[JsonSerializable(typeof(ToggleRegistrationRequest))]
[JsonSerializable(typeof(SetupStatus))]
[JsonSerializable(typeof(SetupClaim))]
[JsonSerializable(typeof(SetupUpdate))]
[JsonSerializable(typeof(SetupComplete))]
[JsonSerializable(typeof(SetupChecks))]
[JsonSerializable(typeof(AuthStatusResponse))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(CreateUserRequest))]
[JsonSerializable(typeof(UpdateUserRoleRequest))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(List<UserDto>))]
[JsonSerializable(typeof(GenericApiResponse))]
[JsonSerializable(typeof(Corvus.Api.Endpoints.DockerAssetInventory))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.HostInventory))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.HostControl))]
[JsonSerializable(typeof(Corvus.Shared.DockerAssetCommand))]
[JsonSerializable(typeof(Corvus.Api.Endpoints.TargetCapabilities))]
[JsonSerializable(typeof(Corvus.Api.Endpoints.HubCapabilities))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(ContainerLogsDto))]
[JsonSerializable(typeof(TestNotificationRequest))]
[JsonSerializable(typeof(NotificationResult))]
[JsonSerializable(typeof(ContainerStatsDto))]
[JsonSerializable(typeof(Dictionary<string, ContainerStatsDto>))]
[JsonSerializable(typeof(CreatePushMonitorRequest))]
[JsonSerializable(typeof(UpdatePushMonitorRequest))]
[JsonSerializable(typeof(ReorderServicesRequest))]
[JsonSerializable(typeof(PublicServiceDto))]
[JsonSerializable(typeof(PublicStatusPageDto))]
[JsonSerializable(typeof(ServerEventDto))]
[JsonSerializable(typeof(PushReceivedEventPayload))]
[JsonSerializable(typeof(ContainerTagsUpdatedEventPayload))]
[JsonSerializable(typeof(ContainerDeletedEventPayload))]
[JsonSerializable(typeof(VersionInfoDto))]
[JsonSerializable(typeof(GitHubReleaseDto))]
[JsonSerializable(typeof(DbStatsResponse))]
[JsonSerializable(typeof(TestConnectionRequest))]
[JsonSerializable(typeof(TestConnectionResponse))]
[JsonSerializable(typeof(ServiceIncident))]
[JsonSerializable(typeof(List<ServiceIncident>))]
[JsonSerializable(typeof(CreateIncidentRequest))]
[JsonSerializable(typeof(UpdateIncidentRequest))]
[JsonSerializable(typeof(ServiceIncidentDto))]
[JsonSerializable(typeof(List<ServiceIncidentDto>))]
[JsonSerializable(typeof(DailyUptimeStat))]
[JsonSerializable(typeof(List<DailyUptimeStat>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(DockerExecCreateResponse))]
[JsonSerializable(typeof(DockerPruneRequest))]
[JsonSerializable(typeof(DockerPruneResult))]
[JsonSerializable(typeof(DockerContainersPruneResponse))]
[JsonSerializable(typeof(DockerImagesPruneResponse))]
[JsonSerializable(typeof(DockerVolumesPruneResponse))]
[JsonSerializable(typeof(DockerNetworksPruneResponse))]
[JsonSerializable(typeof(DockerBuildCachePruneResponse))]
[JsonSerializable(typeof(UpdateContainerTagsRequest))]
[JsonSerializable(typeof(DockerSystemDfResponse))]
[JsonSerializable(typeof(DockerDfImageInfo))]
[JsonSerializable(typeof(List<DockerDfImageInfo>))]
[JsonSerializable(typeof(DockerDfContainerInfo))]
[JsonSerializable(typeof(List<DockerDfContainerInfo>))]
[JsonSerializable(typeof(DockerDfVolumeInfo))]
[JsonSerializable(typeof(List<DockerDfVolumeInfo>))]
[JsonSerializable(typeof(DockerDfVolumeUsage))]
[JsonSerializable(typeof(DockerDfBuildCacheInfo))]
[JsonSerializable(typeof(List<DockerDfBuildCacheInfo>))]
[JsonSerializable(typeof(DockerSelectivePruneRequest))]
[JsonSerializable(typeof(DockerSelectivePruneResult))]
[JsonSerializable(typeof(DockerHostConfig))]
[JsonSerializable(typeof(DockerPortBindingHost))]
[JsonSerializable(typeof(List<DockerPortBindingHost>))]
[JsonSerializable(typeof(DockerRestartPolicy))]
[JsonSerializable(typeof(DockerNetworkSettings))]
[JsonSerializable(typeof(DockerEndpointSettings))]
[JsonSerializable(typeof(Dictionary<string, DockerEndpointSettings>))]
[JsonSerializable(typeof(DockerMountInfo))]
[JsonSerializable(typeof(List<DockerMountInfo>))]
[JsonSerializable(typeof(DockerContainerUpdateRequest))]
[JsonSerializable(typeof(DockerActionResult))]
[JsonSerializable(typeof(DockerImageInspectInfo))]
[JsonSerializable(typeof(ContainerImageUpdateInfo))]
[JsonSerializable(typeof(List<ContainerImageUpdateInfo>))]
[JsonSerializable(typeof(ContainerImageRecreateRequest))]
[JsonSerializable(typeof(ComposeInventoryDto))]
[JsonSerializable(typeof(ComposeFileDto))]
[JsonSerializable(typeof(SaveComposeFileRequest))]
[JsonSerializable(typeof(ComposeDeployResult))]
[JsonSerializable(typeof(DockerContainerCreateRequest))]
[JsonSerializable(typeof(DockerNetworkingConfigRequest))]
[JsonSerializable(typeof(DockerContainerCreateResponse))]
[JsonSerializable(typeof(DeployWebhookRequest))]
[JsonSerializable(typeof(DeployWebhookResult))]
[JsonSerializable(typeof(AlertRule))]
[JsonSerializable(typeof(List<AlertRule>))]
[JsonSerializable(typeof(IEnumerable<AlertRule>))]
[JsonSerializable(typeof(AlertRule[]))]
[JsonSerializable(typeof(CreateAlertRuleRequest))]
[JsonSerializable(typeof(UpdateAlertRuleRequest))]
[JsonSerializable(typeof(ActivityLogEntry))]
[JsonSerializable(typeof(List<ActivityLogEntry>))]
[JsonSerializable(typeof(ActivityLogPagedResult))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemStatusDto))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemEntity))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemEntity>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemTokenEntity))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemMetric1mEntity))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemMetric1mEntity>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemMetric1hEntity))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemMetric1hEntity>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemContainerCacheEntity))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemContainerCacheEntity>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.CreateSystemRequest))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.UpdateSystemRequest))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.CreateSystemResponse))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemSummaryDto))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemSummaryDto>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemDetailDto))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.AgentTunnelMessage))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.AgentTelemetryPayload))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.DockerRpcRequest))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.DockerRpcResponse))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemDownsampledPoint))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemDownsampledPoint>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemTelemetryStreamDto))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemTelemetryPoint))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemdUnitDto))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Systems.SystemdUnitDto>))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemdActionRequest))]
[JsonSerializable(typeof(Corvus.Api.Models.Systems.SystemdLogsDto))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentRecord))]
[JsonSerializable(typeof(List<Corvus.Api.Models.Deployments.DeploymentRecord>))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentTriggerResponse))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentStepChangedEventPayload))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentLogChunkEventPayload))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentCompletedEventPayload))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentStartedGlobalPayload))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeploymentErrorResponse))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.ScratchDeploymentRequest))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.ContainerConnectionTestResult))]
[JsonSerializable(typeof(Corvus.Api.Models.Deployments.DeployWebhookInfoResponse))]
[JsonSerializable(typeof(ContainerResourceUpdateRequest))]
[JsonSerializable(typeof(ContainerResourcesUpdatedEventPayload))]
public partial class CorvusJsonSerializerContext : JsonSerializerContext
{
}
