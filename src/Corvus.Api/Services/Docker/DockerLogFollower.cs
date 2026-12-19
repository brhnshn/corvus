using System.Buffers.Binary;
using System.Text;

namespace Corvus.Api.Services.Docker;

public static class DockerLogFollower
{
    public const int MaxFrameBytes = 1024 * 1024;
    public const int MaxLineBytes = 64 * 1024;

    public static async Task FollowAsync(HttpClient http, string id, bool tty, int tail,
        Func<Task> ready, Func<string, Task> emit, CancellationToken ct)
    {
        var path = $"/containers/{Uri.EscapeDataString(id)}/logs?follow=1&stdout=1&stderr=1&tail={Math.Clamp(tail, 0, 1000)}";
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        await ready();
        byte[] block = new byte[8192];
        byte[] header = new byte[8];
        // stdout and stderr can each split one UTF-8 line over several frames.
        var stdout = new Lines();
        var stderr = new Lines();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var channel = stdout;
            int remaining = block.Length;
            if (!tty)
            {
                if (await stream.ReadAsync(header.AsMemory(0, 1), ct) == 0) break;
                await stream.ReadExactlyAsync(header.AsMemory(1), ct);
                remaining = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
                if (header[0] is not (1 or 2) || header[1] != 0 || header[2] != 0 || header[3] != 0
                    || remaining is < 0 or > MaxFrameBytes)
                    throw new InvalidDataException("Invalid Docker log frame.");
                if (header[0] == 2) channel = stderr;
            }

            int count;
            do
            {
                if (remaining == 0) { count = 0; break; }
                count = await stream.ReadAsync(block.AsMemory(0, Math.Min(block.Length, remaining)), ct);
                if (count == 0 && !tty) throw new EndOfStreamException("Incomplete Docker log frame.");
                for (int i = 0; i < count; i++)
                {
                    if (channel.Push(block[i]) is { } line) await emit(line);
                }
                remaining -= count;
            } while (!tty && remaining > 0);
            if (tty && count == 0) break;
        }
        if (stdout.Pending) await emit(stdout.Take());
        if (stderr.Pending) await emit(stderr.Take());
    }

    private sealed class Lines
    {
        private readonly byte[] _bytes = new byte[MaxLineBytes];
        private int _size;
        private bool _cr;
        public bool Pending => _size > 0;

        public string? Push(byte value)
        {
            bool skip = _cr && value == 10;
            _cr = value == 13;
            if (skip) return null;
            if (value is 10 or 13) return Take();
            if (_size >= MaxLineBytes) throw new InvalidDataException("Docker log line exceeds the limit.");
            _bytes[_size++] = value;
            return null;
        }

        public string Take()
        {
            var text = Encoding.UTF8.GetString(_bytes, 0, _size);
            _size = 0;
            return text;
        }
    }
}
