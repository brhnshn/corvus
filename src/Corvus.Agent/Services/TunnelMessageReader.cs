using System.Net.WebSockets;
using System.Text;

namespace Corvus.Agent.Services;

public enum TunnelReceiveStatus
{
    Text,
    Ignored,
    Closed,
    TooBig
}

public sealed record TunnelReceiveResult(TunnelReceiveStatus Status, string? Text = null);

/// <summary>
/// Tek bir WebSocket mesajını, tampon boyutundan büyük olsa bile EndOfMessage gelene kadar parçaları birleştirerek okur.
/// Hub tarafı (AgentTunnelEndpoints) da aynı 1 MiB sınırını uygular.
/// </summary>
public static class TunnelMessageReader
{
    public const int MaxMessageBytes = 1024 * 1024;

    public static async Task<TunnelReceiveResult> ReceiveAsync(WebSocket ws, byte[] buffer, MemoryStream assembly, CancellationToken ct, int maxMessageBytes = MaxMessageBytes)
    {
        assembly.SetLength(0);

        while (true)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return new TunnelReceiveResult(TunnelReceiveStatus.Closed);
            }

            // Ajan ikili (binary) mesaj işlemez: parçaları biriktirmeden mesaj sonuna kadar tüketilir
            if (result.MessageType == WebSocketMessageType.Text)
            {
                if (assembly.Length + result.Count > maxMessageBytes)
                {
                    return new TunnelReceiveResult(TunnelReceiveStatus.TooBig);
                }

                assembly.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                if (result.MessageType != WebSocketMessageType.Text)
                {
                    return new TunnelReceiveResult(TunnelReceiveStatus.Ignored);
                }

                string text = Encoding.UTF8.GetString(assembly.GetBuffer(), 0, (int)assembly.Length);
                return new TunnelReceiveResult(TunnelReceiveStatus.Text, text);
            }
        }
    }
}
