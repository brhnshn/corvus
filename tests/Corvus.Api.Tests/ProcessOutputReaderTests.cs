using System.Diagnostics;
using Xunit;
using AgentReader = Corvus.Agent.Services.ProcessOutputReader;
using ApiReader = Corvus.Api.Utils.ProcessOutputReader;

namespace Corvus.Api.Tests;

// docker compose ilerlemeyi stderr'e yazar; stdout EOF'a kadar okunmadan stderr okunmazsa boru tamponu dolar ve süreç kilitlenir
public class ProcessOutputReaderTests
{
    private const int LineCount = 5000; // ~300 KB stderr; Linux/macOS boru tamponu 64 KB, Windows varsayılanı 4 KB

    private static ProcessStartInfo LargeStderrThenStdout()
    {
        const string line = "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";
        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows())
        {
            // cmd /c ilk ve son tırnağı atar: "(for ... ) 1>&2 & echo done"
            psi = new ProcessStartInfo("cmd.exe", $"/d /c \"(for /L %i in (1,1,{LineCount}) do @echo {line}) 1>&2 & echo done\"");
        }
        else
        {
            psi = new ProcessStartInfo("/bin/sh");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add($"yes {line} | head -n {LineCount} 1>&2; echo done");
        }
        return Redirected(psi);
    }

    private static ProcessStartInfo LongRunning()
    {
        ProcessStartInfo psi;
        if (OperatingSystem.IsWindows())
        {
            psi = new ProcessStartInfo("ping", "-n 60 127.0.0.1");
        }
        else
        {
            psi = new ProcessStartInfo("/bin/sh");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("sleep 60");
        }
        return Redirected(psi);
    }

    private static ProcessStartInfo Redirected(ProcessStartInfo psi)
    {
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        return psi;
    }

    // Kök neden kanıtı: v1.6.24'teki sıralı okuma deseni (önce stdout, sonra stderr) bu süreçte kilitlenir
    [Fact]
    public async Task Sequential_stdout_then_stderr_read_deadlocks_on_large_stderr()
    {
        using var proc = Process.Start(LargeStderrThenStdout())!;
        try
        {
            var sequential = Task.Run(async () =>
            {
                string stdOut = await proc.StandardOutput.ReadToEndAsync();
                string stdErr = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                return (stdOut, stdErr);
            });

            var finished = await Task.WhenAny(sequential, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.NotSame(sequential, finished);
        }
        finally
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        }
    }

    [Fact]
    public async Task Api_reader_drains_both_streams_without_deadlock()
    {
        using var proc = Process.Start(LargeStderrThenStdout())!;

        var output = await ApiReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(60), CancellationToken.None);

        Assert.False(output.TimedOut);
        Assert.Contains("done", output.StdOut);
        Assert.True(output.StdErr.Length > 64 * 1024);
        Assert.Equal(0, proc.ExitCode);
    }

    [Fact]
    public async Task Agent_reader_drains_both_streams_without_deadlock()
    {
        using var proc = Process.Start(LargeStderrThenStdout())!;

        var output = await AgentReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(60), CancellationToken.None);

        Assert.False(output.TimedOut);
        Assert.Contains("done", output.StdOut);
        Assert.True(output.StdErr.Length > 64 * 1024);
    }

    [Fact]
    public async Task Api_reader_kills_process_when_timeout_elapses()
    {
        using var proc = Process.Start(LongRunning())!;
        var sw = Stopwatch.StartNew();

        var output = await ApiReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.True(output.TimedOut);
        Assert.True(proc.HasExited);
        Assert.InRange(sw.Elapsed.TotalSeconds, 0, 20);
    }

    [Fact]
    public async Task Agent_reader_kills_process_when_timeout_elapses()
    {
        using var proc = Process.Start(LongRunning())!;

        var output = await AgentReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.True(output.TimedOut);
        Assert.True(proc.HasExited);
    }

    [Fact]
    public async Task Caller_cancellation_still_propagates()
    {
        using var proc = Process.Start(LongRunning())!;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                ApiReader.ReadToEndAsync(proc, TimeSpan.FromSeconds(60), cts.Token));
        }
        finally
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
        }
    }
}
