using System.Diagnostics;

namespace Corvus.Api.Tests;

// Keep destructive fixtures off default daemons, even if a developer sets
// CORVUS_LAB_SOCKET in a shell that still has access to the host socket.
[CollectionDefinition("Docker deployment lab", DisableParallelization = true)]
public sealed class DockerDeploymentCollection { }

public sealed class LabTheoryAttribute : TheoryAttribute
{
    public LabTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CORVUS_LAB_SOCKET")))
            Skip = "Run in a private Docker lab with CORVUS_LAB_SOCKET and CORVUS_LAB_ROOT.";
    }
}

internal static class DockerLab
{
    internal static async Task<string> VerifyAsync()
    {
        var socket = Environment.GetEnvironmentVariable("CORVUS_LAB_SOCKET")!;
        var root = Environment.GetEnvironmentVariable("CORVUS_LAB_ROOT");
        Assert.True(OperatingSystem.IsLinux() && Path.IsPathFullyQualified(socket)
            && Path.GetFullPath(socket) == socket && socket.Trim() == socket
            && !File.Exists("/run/docker.sock") && !File.Exists("/var/run/docker.sock")
            && File.Exists(socket) && new FileInfo(socket).LinkTarget == null);
        foreach (var key in new[] { "DOCKER_HOST", "DOCKER_SOCKET", "DOCKER_CONTEXT", "CORVUS_DATA_DIR" })
            Assert.Null(Environment.GetEnvironmentVariable(key));
        Assert.True(!string.IsNullOrWhiteSpace(root) && Path.IsPathFullyQualified(root)
            && Path.GetFullPath(root) == root && root is not ("/" or "/var/lib/docker"));
        var info = new ProcessStartInfo("docker")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--host", $"unix://{socket}", "info", "--format", "{{.DockerRootDir}}" }
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { process.Kill(true); throw; }
        Assert.True(process.ExitCode == 0, await error);
        Assert.Equal(root, (await output).Trim());
        return socket;
    }
}
