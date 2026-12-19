using Corvus.Api.Endpoints;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Corvus.Api.Tests;

public sealed class HostTerminalTests
{
    [Theory]
    [InlineData("/tmp")]
    [InlineData("..")]
    [InlineData("")]
    [InlineData("a/../b")]
    public void RefusesNonIds(string id) =>
        Assert.False(HostTerminalEndpoints.ValidTarget(new DefaultHttpContext().Request, id));

    [Fact]
    public void ConflictingTargetsFailBeforeProfileIsOpened()
    {
        var request = new DefaultHttpContext().Request;
        request.Headers["X-System-Id"] = "node-a";
        Assert.True(HostTerminalEndpoints.ValidTarget(request, "node-a"));
        request.QueryString = new QueryString("?systemId=node-a&systemId=node-b");
        Assert.False(HostTerminalEndpoints.ValidTarget(request, "node-a"));
        Assert.Null(HostTerminalEndpoints.Profile(null, "local-host"));
    }

    [Fact]
    public void HostKeyAndClientIdentityArePinnedToProvisionedProfile()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/ssh")) return;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var profile = dir.CreateSubdirectory("test-a").FullName;
            var path = Path.Combine(profile, "target.json");
            File.WriteAllText(path, """{"host":"lab.local","port":2201,"user":"test"}""");
            var key = Path.Combine(profile, "key");
            File.WriteAllText(key, "fixture");
            File.WriteAllText(Path.Combine(profile, "known_hosts"), "fixture");
            File.SetUnixFileMode(key, UnixFileMode.GroupRead | UnixFileMode.UserRead);
            Assert.Null(HostTerminalEndpoints.Profile(dir.FullName, "test-a"));
            File.SetUnixFileMode(key, UnixFileMode.UserRead);
            var ssh = HostTerminalEndpoints.Profile(dir.FullName, "test-a")!;
            Assert.False(ssh.UseShellExecute);
            Assert.Contains("-oStrictHostKeyChecking=yes", ssh.ArgumentList);
            Assert.Contains("-oHostKeyAlias=corvus-test-a", ssh.ArgumentList);
            Assert.Contains("-oClearAllForwardings=yes", ssh.ArgumentList);
            Assert.Equal("lab.local", ssh.ArgumentList.Last());
            Assert.Null(HostTerminalEndpoints.Profile(dir.FullName, "test-b"));
            File.WriteAllText(path, """{"host":"-V","port":22,"user":"test"}""");
            Assert.Null(HostTerminalEndpoints.Profile(dir.FullName, "test-a"));
        }
        finally { dir.Delete(true); }
    }
}
