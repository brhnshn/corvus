using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Corvus.Shared;

// Each invocation is a bounded read. No follower, server-side session or shell survives the request.
internal static class JournalReader
{
    internal const string MissingCursor = "Journal cursor unavailable.";
    internal const int MaxLines = 500;
    internal const int MaxChars = 128 * 1024;
    private const int MaxRow = 64 * 1024;
    private static readonly Regex Unit = new(@"\A[A-Za-z0-9@_.-]+\.service\z", RegexOptions.CultureInvariant);
    private static readonly Regex Cursor = new(@"\A[A-Za-z0-9_]+=[A-Za-z0-9_-]+(?:;[A-Za-z0-9_]+=[A-Za-z0-9_-]+)*\z", RegexOptions.CultureInvariant);

    internal static bool Valid(string? unit, string? cursor) =>
        unit is { Length: <= 255 } && Unit.IsMatch(unit)
        && (cursor is null || (cursor.Length <= 1024 && Cursor.IsMatch(cursor)));

    internal static async Task<(List<string> Logs, string? Cursor)> ReadAsync(
        string unit, string? cursor, int lines, CancellationToken ct)
    {
        if (!Valid(unit, cursor)) throw new ArgumentException("Invalid journal request.");
        ct.ThrowIfCancellationRequested();
        lines = Math.Clamp(lines, 1, MaxLines);
        var info = new ProcessStartInfo("journalctl")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--no-pager", "--quiet", "--output=json", "--output-fields=MESSAGE", "--unit=" + unit }
        };
        // -n takes the newest entries. After the first page read forward from the exact cursor instead.
        info.ArgumentList.Add(cursor is null ? "--lines=" + lines.ToString(CultureInfo.InvariantCulture)
            : "--cursor=" + cursor);
        // A removed or unrelated cursor can seek to a nearby entry. Verify and skip the anchor.
        bool verifyAnchor = cursor is not null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var process = Process.Start(info) ?? throw new IOException("journalctl unavailable.");
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
        try
        {
            var output = process.StandardOutput.BaseStream;
            var data = new byte[MaxRow];
            int used = 0, chars = 0;
            var logs = new List<string>();
            while (true)
            {
                int n = await output.ReadAsync(data.AsMemory(used), timeout.Token);
                if (n == 0) break;
                used += n;
                int offset = 0;
                int end;
                while ((end = Array.IndexOf(data, (byte)'\n', offset, used - offset)) >= 0)
                {
                    var row = Parse(data.AsMemory(offset, end - offset));
                    offset = end + 1;
                    if (verifyAnchor)
                    {
                        if (row.Cursor != cursor) throw new InvalidDataException(MissingCursor);
                        verifyAnchor = false;
                        continue;
                    }
                    if (row.Cursor == cursor) throw new InvalidDataException("Journal cursor did not advance.");
                    if (chars + row.Line.Length > MaxChars) return (logs, cursor);
                    cursor = row.Cursor;
                    logs.Add(row.Line);
                    chars += row.Line.Length;
                    if (logs.Count == lines) return (logs, cursor);
                }
                used -= offset;
                if (used == MaxRow) throw new InvalidDataException("Journal entry too large.");
                if (offset > 0) Buffer.BlockCopy(data, offset, data, 0, used);
            }
            await process.WaitForExitAsync(timeout.Token);
            await stderr;
            if (used != 0 || process.ExitCode != 0) throw new IOException("Journal read failed.");
            if (verifyAnchor) throw new InvalidDataException(MissingCursor);
            return (logs, cursor);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(1));
            }
            try { await stderr; } catch (OperationCanceledException) { }
        }
    }

    internal static (string Line, string Cursor) Parse(ReadOnlyMemory<byte> bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var cursor = root.GetProperty("__CURSOR").GetString();
        if (cursor is not { Length: > 0 and <= 1024 } || !Cursor.IsMatch(cursor))
            throw new InvalidDataException("Invalid journal cursor.");
        long micros = long.Parse(root.GetProperty("__REALTIME_TIMESTAMP").GetString()!, CultureInfo.InvariantCulture);
        string timestamp = DateTimeOffset.FromUnixTimeMilliseconds(micros / 1000)
            .ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        string text = root.TryGetProperty("MESSAGE", out var msg) && msg.ValueKind == JsonValueKind.String
            ? msg.GetString()! : "[binary or unavailable]";
        return ($"{timestamp} {text}", cursor);
    }
}
