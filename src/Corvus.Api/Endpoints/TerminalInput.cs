using System.Net.WebSockets;
using System.Text.Json;

namespace Corvus.Api.Endpoints;

public sealed class TerminalInput : IDisposable
{
    private readonly MemoryStream _message = new();

    public Task PushAsync(ReadOnlyMemory<byte> bytes, WebSocketMessageType type, bool complete,
        Stream shell, Func<int, int, Task<bool>> resize, CancellationToken ct) =>
        PushAsync(bytes, type, complete, async (data, token) =>
        {
            await shell.WriteAsync(data, token);
            await shell.FlushAsync(token);
        }, resize, ct);

    internal async Task PushAsync(ReadOnlyMemory<byte> bytes, WebSocketMessageType type, bool complete,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task> write, Func<int, int, Task<bool>> resize, CancellationToken ct)
    {
        if (type == WebSocketMessageType.Binary)
        {
            await write(bytes, ct);
            return;
        }
        if (_message.Length + bytes.Length > 1024 * 1024)
            throw new IOException("Terminal input exceeds the message limit.");
        _message.Write(bytes.Span);
        if (!complete) return;
        var input = _message.GetBuffer().AsMemory(0, (int)_message.Length);
        _message.SetLength(0);
        if (input.Length > 0 && input.Span[0] == (byte)'{')
        {
            try
            {
                using var document = JsonDocument.Parse(input);
                var value = document.RootElement;
                if (value.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String
                    && kind.GetString() == "resize")
                {
                    if (value.TryGetProperty("cols", out var width) && width.ValueKind == JsonValueKind.Number
                        && width.TryGetInt32(out int cols) && cols is > 0 and <= 65535
                        && value.TryGetProperty("rows", out var height) && height.ValueKind == JsonValueKind.Number
                        && height.TryGetInt32(out int rows) && rows is > 0 and <= 65535)
                        await resize(cols, rows);
                    return;
                }
            }
            catch (JsonException) { /* Ordinary terminal input can start with a brace. */ }
        }
        await write(input, ct);
    }

    public void Dispose() => _message.Dispose();
}
