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

    public static async Task<ProcessOutput> ReadToEndAsync(Process process, TimeSpan timeout, CancellationToken ct)
    {
        // Okumalar çağıranın token'ına bağlanmaz: süreç bitince veya öldürülünce borular kapanır ve okumalar kendiliğinden tamamlanır
        Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> stdErrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            await Task.WhenAll(stdOutTask, stdErrTask).WaitAsync(timeoutCts.Token);
            return new ProcessOutput(stdOutTask.Result, stdErrTask.Result, TimedOut: false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
        }

        try
        {
            await Task.WhenAll(stdOutTask, stdErrTask).WaitAsync(DrainAfterKillTimeout, CancellationToken.None);
        }
        catch
        {
            // Torun süreçler boruyu açık tutuyorsa elde olan çıktıyla devam edilir
        }

        return new ProcessOutput(
            stdOutTask.IsCompletedSuccessfully ? stdOutTask.Result : string.Empty,
            stdErrTask.IsCompletedSuccessfully ? stdErrTask.Result : string.Empty,
            TimedOut: true);
    }
}
