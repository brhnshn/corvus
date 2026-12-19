using System.Diagnostics;

namespace Corvus.Agent.Services;

public sealed record ProcessOutput(string StdOut, string StdErr, bool TimedOut);

// Corvus.Api/Utils/ProcessOutputReader.cs ile aynı mantık (ajan ayrı bir derlemedir, ortak kütüphane yoktur).
/// <summary>
/// Yönlendirilmiş stdout ve stderr akışlarını eşzamanlı okuyup sürecin bitmesini bekler.
/// Akışlar sırayla okunursa (önce stdout EOF'a kadar) ve süreç stderr'e boru tamponundan (Linux'ta 64 KB) fazla yazarsa,
/// süreç stderr yazımında bloklanır, stdout hiç kapanmaz ve iki taraf da sonsuza dek bekler (docker compose ilerlemeyi stderr'e yazar).
/// Süre aşımında süreç ağacı sonlandırılır; çağıranın iptali ise önceki davranıştaki gibi OperationCanceledException olarak yayılır.
/// </summary>
public static class ProcessOutputReader
{
    private static readonly TimeSpan DrainAfterKillTimeout = TimeSpan.FromSeconds(5);

    private static async Task<string> DrainAsync(StreamReader reader)
    {
        const int maxChars = 1024 * 1024;
        var output = new System.Text.StringBuilder();
        var buffer = new char[8192];
        bool truncated = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory())) != 0)
        {
            int keep = Math.Min(count, maxChars - output.Length);
            output.Append(buffer, 0, keep);
            truncated |= keep != count;
        }
        if (truncated) output.Append("\n[output truncated]");
        return output.ToString();
    }

    public static async Task<ProcessOutput> ReadToEndAsync(Process process, TimeSpan timeout, CancellationToken ct)
    {
        // Okumalar çağıranın token'ına bağlanmaz: süreç bitince veya öldürülünce borular kapanır ve okumalar kendiliğinden tamamlanır
        Task<string> stdOutTask = DrainAsync(process.StandardOutput);
        Task<string> stdErrTask = DrainAsync(process.StandardError);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            await Task.WhenAll(stdOutTask, stdErrTask).WaitAsync(timeoutCts.Token);
            return new ProcessOutput(stdOutTask.Result, stdErrTask.Result, TimedOut: false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
        }

        try
        {
            await Task.WhenAll(stdOutTask, stdErrTask, process.WaitForExitAsync()).WaitAsync(DrainAfterKillTimeout, CancellationToken.None);
        }
        catch
        {
            // Torun süreçler boruyu açık tutuyorsa elde olan çıktıyla devam edilir
        }

        ct.ThrowIfCancellationRequested();
        return new ProcessOutput(
            stdOutTask.IsCompletedSuccessfully ? stdOutTask.Result : string.Empty,
            stdErrTask.IsCompletedSuccessfully ? stdErrTask.Result : string.Empty,
            TimedOut: true);
    }
}
