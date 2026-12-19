using System.Text.Json;
using System.Text.Json.Serialization;

namespace Corvus.Api.Models;

public class DockerContainerInspectInfo
{
    [JsonPropertyName("Id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("RestartCount")]
    public int RestartCount { get; set; }

    [JsonPropertyName("Created")]
    public string? Created { get; set; }

    [JsonPropertyName("Path")]
    public string? Path { get; set; }

    [JsonPropertyName("Args")]
    public List<string>? Args { get; set; }

    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    [JsonPropertyName("Image")]
    public string? Image { get; set; }

    [JsonPropertyName("Config")]
    public DockerContainerConfig? Config { get; set; }

    [JsonPropertyName("State")]
    public DockerContainerState? State { get; set; }

    [JsonPropertyName("HostConfig")]
    public DockerHostConfig? HostConfig { get; set; }

    [JsonPropertyName("NetworkSettings")]
    public DockerNetworkSettings? NetworkSettings { get; set; }

    [JsonPropertyName("Mounts")]
    public List<DockerMountInfo>? Mounts { get; set; }
}

public class DockerContainerConfig
{
    [JsonPropertyName("Healthcheck")]
    public JsonElement? Healthcheck { get; set; }

    [JsonPropertyName("ExposedPorts")]
    public JsonElement? ExposedPorts { get; set; }

    [JsonPropertyName("StopSignal")]
    public JsonElement? StopSignal { get; set; }

    [JsonPropertyName("StopTimeout")]
    public JsonElement? StopTimeout { get; set; }

    [JsonPropertyName("Tty")]
    public JsonElement? Tty { get; set; }

    [JsonPropertyName("OpenStdin")]
    public JsonElement? OpenStdin { get; set; }

    [JsonPropertyName("StdinOnce")]
    public JsonElement? StdinOnce { get; set; }

    [JsonPropertyName("AttachStdin")]
    public JsonElement? AttachStdin { get; set; }

    [JsonPropertyName("AttachStdout")]
    public JsonElement? AttachStdout { get; set; }

    [JsonPropertyName("AttachStderr")]
    public JsonElement? AttachStderr { get; set; }

    [JsonPropertyName("Image")]
    public string? Image { get; set; }

    [JsonPropertyName("Cmd")]
    public List<string>? Cmd { get; set; }

    [JsonPropertyName("Entrypoint")]
    public List<string>? Entrypoint { get; set; }

    [JsonPropertyName("WorkingDir")]
    public string? WorkingDir { get; set; }

    [JsonPropertyName("User")]
    public string? User { get; set; }

    [JsonPropertyName("Env")]
    public List<string>? Env { get; set; }

    [JsonPropertyName("Labels")]
    public Dictionary<string, string>? Labels { get; set; }
}

public class DockerContainerState
{
    [JsonPropertyName("Status")]
    public string? Status { get; set; }

    [JsonPropertyName("Running")]
    public bool Running { get; set; }

    [JsonPropertyName("Paused")]
    public bool Paused { get; set; }

    [JsonPropertyName("Restarting")]
    public bool Restarting { get; set; }

    [JsonPropertyName("OOMKilled")]
    public bool OOMKilled { get; set; }

    [JsonPropertyName("Dead")]
    public bool Dead { get; set; }

    [JsonPropertyName("Pid")]
    public int Pid { get; set; }

    [JsonPropertyName("ExitCode")]
    public int ExitCode { get; set; }

    [JsonPropertyName("Error")]
    public string? Error { get; set; }

    [JsonPropertyName("StartedAt")]
    public string? StartedAt { get; set; }

    [JsonPropertyName("FinishedAt")]
    public string? FinishedAt { get; set; }

    [JsonPropertyName("Health")]
    public DockerContainerHealth? Health { get; set; }
}

public class DockerHostConfig
{
    [JsonPropertyName("ExtraHosts")]
    public JsonElement? ExtraHosts { get; set; }

    [JsonPropertyName("Dns")]
    public JsonElement? Dns { get; set; }

    [JsonPropertyName("DnsOptions")]
    public JsonElement? DnsOptions { get; set; }

    [JsonPropertyName("DnsSearch")]
    public JsonElement? DnsSearch { get; set; }

    [JsonPropertyName("Devices")]
    public JsonElement? Devices { get; set; }

    [JsonPropertyName("DeviceRequests")]
    public JsonElement? DeviceRequests { get; set; }

    [JsonPropertyName("DeviceCgroupRules")]
    public JsonElement? DeviceCgroupRules { get; set; }

    [JsonPropertyName("ReadonlyRootfs")]
    public JsonElement? ReadonlyRootfs { get; set; }

    [JsonPropertyName("CapAdd")]
    public JsonElement? CapAdd { get; set; }

    [JsonPropertyName("CapDrop")]
    public JsonElement? CapDrop { get; set; }

    [JsonPropertyName("SecurityOpt")]
    public JsonElement? SecurityOpt { get; set; }

    [JsonPropertyName("Privileged")]
    public JsonElement? Privileged { get; set; }

    [JsonPropertyName("PidMode")]
    public JsonElement? PidMode { get; set; }

    [JsonPropertyName("IpcMode")]
    public JsonElement? IpcMode { get; set; }

    [JsonPropertyName("UsernsMode")]
    public JsonElement? UsernsMode { get; set; }

    [JsonPropertyName("UTSMode")]
    public JsonElement? UTSMode { get; set; }

    [JsonPropertyName("CgroupnsMode")]
    public JsonElement? CgroupnsMode { get; set; }

    [JsonPropertyName("Sysctls")]
    public JsonElement? Sysctls { get; set; }

    [JsonPropertyName("GroupAdd")]
    public JsonElement? GroupAdd { get; set; }

    [JsonPropertyName("ShmSize")]
    public JsonElement? ShmSize { get; set; }

    [JsonPropertyName("Init")]
    public JsonElement? Init { get; set; }

    [JsonPropertyName("Runtime")]
    public JsonElement? Runtime { get; set; }

    [JsonPropertyName("LogConfig")]
    public JsonElement? LogConfig { get; set; }

    [JsonPropertyName("Ulimits")]
    public JsonElement? Ulimits { get; set; }

    [JsonPropertyName("PidsLimit")]
    public JsonElement? PidsLimit { get; set; }

    [JsonPropertyName("CpuPeriod")]
    public JsonElement? CpuPeriod { get; set; }

    [JsonPropertyName("CpuQuota")]
    public JsonElement? CpuQuota { get; set; }

    [JsonPropertyName("CpusetCpus")]
    public JsonElement? CpusetCpus { get; set; }

    [JsonPropertyName("CpusetMems")]
    public JsonElement? CpusetMems { get; set; }

    [JsonPropertyName("PublishAllPorts")]
    public JsonElement? PublishAllPorts { get; set; }

    [JsonPropertyName("Links")]
    public JsonElement? Links { get; set; }

    [JsonPropertyName("RestartPolicy")]
    public DockerRestartPolicy? RestartPolicy { get; set; }

    [JsonPropertyName("Memory")]
    public long Memory { get; set; }

    [JsonPropertyName("NanoCpus")]
    public long NanoCpus { get; set; }

    [JsonPropertyName("CpuShares")]
    public long CpuShares { get; set; }

    [JsonPropertyName("MemorySwap")]
    public long MemorySwap { get; set; }

    [JsonPropertyName("MemoryReservation")]
    public long MemoryReservation { get; set; }

    [JsonPropertyName("CpuLimitCores")]
    public double CpuLimitCores => NanoCpus > 0 ? (double)NanoCpus / 1_000_000_000.0 : 0;

    [JsonPropertyName("MemoryLimitMb")]
    public long MemoryLimitMb => Memory > 0 ? Memory / (1024 * 1024) : 0;

    [JsonPropertyName("NetworkMode")]
    public string? NetworkMode { get; set; }

    [JsonPropertyName("AutoRemove")]
    public bool AutoRemove { get; set; }

    [JsonPropertyName("VolumesFrom")]
    public List<string>? VolumesFrom { get; set; }

    [JsonPropertyName("Tmpfs")]
    public Dictionary<string, string>? Tmpfs { get; set; }

    [JsonPropertyName("Mounts")]
    public List<JsonElement>? Mounts { get; set; }

    [JsonPropertyName("Binds")]
    public List<string>? Binds { get; set; }

    [JsonPropertyName("PortBindings")]
    public Dictionary<string, List<DockerPortBindingHost>?>? PortBindings { get; set; }
}

public class DockerPortBindingHost
{
    [JsonPropertyName("HostIp")]
    public string? HostIp { get; set; }

    [JsonPropertyName("HostPort")]
    public string? HostPort { get; set; }
}

public class DockerRestartPolicy
{
    [JsonPropertyName("Name")]
    public string Name { get; set; } = "no";

    [JsonPropertyName("MaximumRetryCount")]
    public int MaximumRetryCount { get; set; }
}

public class DockerNetworkSettings
{
    [JsonPropertyName("IPAddress")]
    public string? IPAddress { get; set; }

    [JsonPropertyName("Gateway")]
    public string? Gateway { get; set; }

    [JsonPropertyName("MacAddress")]
    public string? MacAddress { get; set; }

    [JsonPropertyName("Ports")]
    public Dictionary<string, List<DockerPortBindingHost>?>? Ports { get; set; }

    [JsonPropertyName("Networks")]
    public Dictionary<string, DockerEndpointSettings>? Networks { get; set; }
}

public class DockerEndpointSettings
{
    [JsonPropertyName("Aliases")]
    public JsonElement? Aliases { get; set; }

    [JsonPropertyName("IPAMConfig")]
    public JsonElement? IPAMConfig { get; set; }

    [JsonPropertyName("Links")]
    public JsonElement? Links { get; set; }

    [JsonPropertyName("DriverOpts")]
    public JsonElement? DriverOpts { get; set; }

    [JsonPropertyName("IPAddress")]
    public string? IPAddress { get; set; }

    [JsonPropertyName("Gateway")]
    public string? Gateway { get; set; }

    [JsonPropertyName("MacAddress")]
    public string? MacAddress { get; set; }

    [JsonPropertyName("NetworkID")]
    public string? NetworkID { get; set; }
}

public class DockerMountInfo
{
    [JsonPropertyName("Type")]
    public string? Type { get; set; }

    [JsonPropertyName("Name")]
    public string? Name { get; set; }

    [JsonPropertyName("Source")]
    public string? Source { get; set; }

    [JsonPropertyName("Destination")]
    public string? Destination { get; set; }

    [JsonPropertyName("Mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("RW")]
    public bool RW { get; set; }

    [JsonPropertyName("Propagation")]
    public string? Propagation { get; set; }
}

public class DockerContainerHealth
{
    [JsonPropertyName("Status")]
    public string? Status { get; set; }
}
