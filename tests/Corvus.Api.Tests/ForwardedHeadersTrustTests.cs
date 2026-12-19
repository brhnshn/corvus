using System.Net;
using Corvus.Api.Data;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Corvus.Api.Services.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Corvus.Api.Tests;

// X-Forwarded-For yalnızca güvenilir eşlerden (loopback, özel ağlar veya CORVUS_KNOWN_PROXIES) kabul edilmeli
public class ForwardedHeadersTrustTests
{
    private static async Task<HttpContext> RunForwardedHeadersAsync(ForwardedHeadersOptions options, string peer, string forwardedFor)
    {
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        await middleware.Invoke(context);
        return context;
    }

    private static ForwardedHeadersOptions CreateOptions(string? configuredValue)
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
        ForwardedHeadersTrust.Apply(options, configuredValue);
        return options;
    }

    // Kök neden: iki liste de boşken ASP.NET Core her eşin X-Forwarded-For başlığını uygular (v1.6.24 yapılandırması)
    [Fact]
    public async Task Cleared_known_lists_accept_spoofed_header_from_any_peer()
    {
        var legacy = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
        legacy.KnownIPNetworks.Clear();
        legacy.KnownProxies.Clear();

        var context = await RunForwardedHeadersAsync(legacy, "203.0.113.9", "127.0.0.1");

        Assert.Equal(IPAddress.Loopback, context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Default_ignores_forwarded_for_from_public_peer()
    {
        var context = await RunForwardedHeadersAsync(CreateOptions(null), "203.0.113.9", "198.51.100.77");

        Assert.Equal(IPAddress.Parse("203.0.113.9"), context.Connection.RemoteIpAddress);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("172.18.0.5")]
    [InlineData("10.1.2.3")]
    [InlineData("192.168.1.20")]
    [InlineData("fd00::12")]
    public async Task Default_applies_forwarded_for_from_loopback_and_private_proxies(string peer)
    {
        var context = await RunForwardedHeadersAsync(CreateOptions(null), peer, "198.51.100.77");

        Assert.Equal(IPAddress.Parse("198.51.100.77"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Configured_list_replaces_private_defaults_but_keeps_loopback()
    {
        var options = CreateOptions("203.0.113.0/24, 198.51.100.10");

        var fromListedNetwork = await RunForwardedHeadersAsync(options, "203.0.113.9", "192.0.2.1");
        var fromListedProxy = await RunForwardedHeadersAsync(options, "198.51.100.10", "192.0.2.2");
        var fromLoopback = await RunForwardedHeadersAsync(options, "127.0.0.1", "192.0.2.3");
        var fromDockerNetwork = await RunForwardedHeadersAsync(options, "172.18.0.5", "192.0.2.4");

        Assert.Equal(IPAddress.Parse("192.0.2.1"), fromListedNetwork.Connection.RemoteIpAddress);
        Assert.Equal(IPAddress.Parse("192.0.2.2"), fromListedProxy.Connection.RemoteIpAddress);
        Assert.Equal(IPAddress.Parse("192.0.2.3"), fromLoopback.Connection.RemoteIpAddress);
        Assert.Equal(IPAddress.Parse("172.18.0.5"), fromDockerNetwork.Connection.RemoteIpAddress);
    }

    [Fact]
    public async Task Invalid_entries_are_reported_and_never_fall_back_to_trusting_everyone()
    {
        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
        var invalid = ForwardedHeadersTrust.Apply(options, "not-an-ip, 10.0.0.0/99, /8");

        Assert.Equal(["not-an-ip", "10.0.0.0/99", "/8"], invalid);
        Assert.True(options.KnownIPNetworks.Count + options.KnownProxies.Count > 0);

        var context = await RunForwardedHeadersAsync(options, "203.0.113.9", "127.0.0.1");
        Assert.Equal(IPAddress.Parse("203.0.113.9"), context.Connection.RemoteIpAddress);
    }

    [Fact]
    public void Network_entries_with_host_bits_are_accepted()
    {
        var options = new ForwardedHeadersOptions();
        var invalid = ForwardedHeadersTrust.Apply(options, "172.18.0.5/16");

        Assert.Empty(invalid);
        Assert.Contains(options.KnownIPNetworks, n => n.Contains(IPAddress.Parse("172.18.200.1")));
    }

    // SSO başlık güveni X-Forwarded-For sonrası adrese değil gerçek TCP eşine bakmalı:
    // özel ağdaki bir istemci "X-Forwarded-For: 127.0.0.1" göndererek Remote-User ile oturum açamamalı
    [Fact]
    public async Task Sso_header_is_rejected_when_only_the_forwarded_address_is_loopback()
    {
        var auth = CreateAuthService(trustProxyHeaders: true);
        var filter = new CorvusAuthFilter(auth);

        var httpContext = new DefaultHttpContext();
        httpContext.Items[ForwardedHeadersTrust.PeerIpItemKey] = IPAddress.Parse("192.168.1.50");
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Headers["Remote-User"] = "admin";

        bool nextCalled = false;
        await filter.InvokeAsync(EndpointFilterInvocationContext.Create(httpContext), _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>("ok");
        });

        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Sso_header_is_accepted_when_the_peer_itself_is_loopback()
    {
        var auth = CreateAuthService(trustProxyHeaders: true);
        var filter = new CorvusAuthFilter(auth);

        var httpContext = new DefaultHttpContext();
        httpContext.Items[ForwardedHeadersTrust.PeerIpItemKey] = IPAddress.Loopback;
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.77");
        httpContext.Request.Headers["Remote-User"] = "sso-user";

        bool nextCalled = false;
        await filter.InvokeAsync(EndpointFilterInvocationContext.Create(httpContext), _ =>
        {
            nextCalled = true;
            return ValueTask.FromResult<object?>("ok");
        });

        Assert.True(nextCalled);
        Assert.Equal("sso-user", httpContext.Items["Corvus_User"]);
    }

    private static AuthService CreateAuthService(bool trustProxyHeaders)
    {
        Environment.SetEnvironmentVariable("CORVUS_AUTH_ENABLED", "true");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:TrustProxyHeaders"] = trustProxyHeaders ? "true" : "false" })
            .Build();
        return new AuthService(new EmptyUserRepository(), new EmptySettingsRepository(), config);
    }

    private sealed class EmptyUserRepository : IUserRepository
    {
        public Task<User?> GetByUsernameAsync(string username) => Task.FromResult<User?>(null);
        public Task<int> GetCountAsync() => Task.FromResult(1);
        public Task CreateAsync(User user) => Task.CompletedTask;
        public Task<bool> UpdatePasswordAsync(string username, string newPasswordHash) => Task.FromResult(false);
        public Task<User?> GetByIdAsync(string id) => Task.FromResult<User?>(null);
        public Task<List<User>> GetAllAsync() => Task.FromResult(new List<User>());
        public Task<bool> UpdateRoleAsync(string id, string newRole) => Task.FromResult(false);
        public Task<bool> DeleteAsync(string id) => Task.FromResult(false);
    }

    private sealed class EmptySettingsRepository : ISettingsRepository
    {
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task SetAsync(string key, string value) => Task.CompletedTask;
        public Task<Dictionary<string, string>> GetAllAsync() => Task.FromResult(new Dictionary<string, string>());
        public Task SetBatchAsync(Dictionary<string, string> settings) => Task.CompletedTask;
    }
}
