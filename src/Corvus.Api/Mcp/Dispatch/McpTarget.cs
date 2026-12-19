using Corvus.Api.Services.Systems;

namespace Corvus.Api.Mcp;

// Async flows, including jobs, inherit the approved tunnel instance. A reconnect
// must not let a pending command migrate onto a replacement agent.
internal sealed class McpTarget : IDisposable
{
    private static readonly AsyncLocal<McpTarget?> Slot = new();
    private readonly McpTarget? previous = Slot.Value;
    private readonly string system;
    private readonly TunnelConnection? tunnel;
    public McpTarget(string system, TunnelConnection? tunnel)
    {
        this.system = system;
        this.tunnel = tunnel;
        Slot.Value = this;
    }
    public static bool Matches(string id, TunnelConnection? connection) =>
        Slot.Value is not { } target || (target.system == id && ReferenceEquals(target.tunnel, connection));
    public void Dispose() => Slot.Value = previous;
}
