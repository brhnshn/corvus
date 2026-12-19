using System.Text.Json;
using Corvus.Api.Models;
using Corvus.Api.Models.Systems;

namespace Corvus.Api.Endpoints;

public sealed class TelemetryAssembly
{
    private MemoryStream? _buffer;
    private string? _id;
    private int _next;
    private int _count;

    public AgentTunnelMessage? Read(ReadOnlyMemory<byte> bytes)
    {
        var type = CorvusJsonSerializerContext.Default.AgentTunnelMessage;
        var frame = JsonSerializer.Deserialize(bytes.Span, type);
        if (frame?.Type != "telemetry_part") return frame;
        if (frame.Part == 0)
        {
            _buffer = new MemoryStream();
            _id = frame.CorrelationId;
            _next = 0;
            _count = frame.Parts ?? 0;
        }
        if (_buffer == null || _count is < 2 or > 24 || frame.Parts != _count || frame.Part != _next
            || string.IsNullOrEmpty(_id) || frame.CorrelationId != _id
            || frame.Chunk is not { Length: > 0 and <= 716800 } chunk)
        {
            _buffer = null;
            throw new JsonException("Invalid inventory sequence.");
        }
        _buffer.Write(chunk);
        if (++_next != _count) return null;
        using var complete = _buffer;
        _buffer = null;
        var message = JsonSerializer.Deserialize(complete.GetBuffer().AsSpan(0, checked((int)complete.Length)), type);
        return message?.Type == "telemetry" ? message : throw new JsonException("Invalid inventory payload.");
    }
}
