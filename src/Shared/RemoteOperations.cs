#if CORVUS_AGENT
namespace Corvus.Agent.Models;
#else
namespace Corvus.Api.Models.Systems;
#endif

// No command strings, host paths, Docker credentials or raw inspect documents in this protocol.
public sealed record TerminalFrame(string Session, string Kind, byte[]? Data = null,
    int Cols = 0, int Rows = 0, string? ContainerId = null, string? Shell = null)
{
    public const int MaxBytes = 65536;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    public static bool FullId(string? value) => value is { Length: 64 } && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
    public static bool AllowedShell(string? value) => value is "auto" or "/bin/sh" or "/bin/bash" or "/bin/ash" or "/bin/zsh";
    public bool Valid()
    {
        if (!Guid.TryParseExact(Session, "N", out _) || (Kind != "data" && Data != null)
            || (Kind != "open" && (ContainerId != null || Shell != null))
            || (Kind != "resize" && (Cols != 0 || Rows != 0))) return false;
        return Kind switch
        {
            "open" => FullId(ContainerId) && AllowedShell(Shell),
            "resize" => Cols is > 0 and <= 65535 && Rows is > 0 and <= 65535,
            "data" => Data is { Length: > 0 and <= MaxBytes },
            "ready" or "close" => true,
            _ => false
        };
    }
}

public sealed record ResourceLimits(double? CpuCores, long? MemoryMb, long? MemorySwapMb,
    string? RestartPolicy, int? MaximumRetryCount)
{
    public const long MiB = 1024 * 1024;
    private const long MaxMiB = long.MaxValue / MiB;
    public bool Valid(bool snapshot = false)
    {
        if (snapshot && (CpuCores == null || MemoryMb == null || RestartPolicy == null || MaximumRetryCount == null))
            return false;
        if (CpuCores is double cpu && (!double.IsFinite(cpu) || cpu < 0 || cpu > 1_000_000)) return false;
        if (MemoryMb is < 0 or > MaxMiB || (!snapshot && MemoryMb is > 0 and < 6)) return false;
        if (MemorySwapMb is < -1 or > MaxMiB ||
            (MemorySwapMb != null && (MemoryMb == null || (MemorySwapMb > 0 && MemorySwapMb < MemoryMb)))) return false;
        if (RestartPolicy is not (null or "no" or "always" or "unless-stopped" or "on-failure")
            || MaximumRetryCount < 0 || (MaximumRetryCount != null && RestartPolicy == null)) return false;
        return CpuCores != null || MemoryMb != null || RestartPolicy != null;
    }
}
