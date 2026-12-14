using System.Net;
using Corvus.Api.Models;
using Corvus.Api.Services.Uptime;
using Corvus.Api.Services.Uptime.Checkers;
using Xunit;

namespace Corvus.Api.Tests;

// Hatalı yapılandırılmış tek bir HTTP servisi istisna fırlatıp tüm uptime turunu düşürmemeli
public class UptimeCheckIsolationTests
{
    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    [Theory]
    [InlineData("GE T")]
    [InlineData("GET\r\nX-Injected: 1")]
    public async Task Http_check_with_invalid_method_reports_down_instead_of_throwing(string method)
    {
        using var client = new HttpClient(new OkHandler());
        var service = new Service { Id = "svc", Name = "svc", AcceptedStatusCodes = "200-299", HttpMethod = method };

        var result = await HttpProtocolChecker.CheckAsync(client, service, "https://corvus.example.test/health",
            timeoutSeconds: 5, maxRetries: 0, retryIntervalSec: 1, CancellationToken.None);

        Assert.False(result.IsUp);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("http://my service")]
    [InlineData("http://[::1")]
    public async Task Http_check_with_unparseable_url_reports_down_instead_of_throwing(string url)
    {
        using var client = new HttpClient(new OkHandler());
        var service = new Service { Id = "svc", Name = "svc", AcceptedStatusCodes = "200-299", HttpMethod = "GET" };

        var result = await HttpProtocolChecker.CheckAsync(client, service, url,
            timeoutSeconds: 5, maxRetries: 0, retryIntervalSec: 1, CancellationToken.None);

        Assert.False(result.IsUp);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData("http", "https://example.com/health", null, "GET")]
    [InlineData("http", "localhost:8080", null, "HEAD")]
    [InlineData("http", "https://example.com", "http://10.0.0.5:9000/healthz", "post")]
    [InlineData(null, "192.168.1.10", null, null)]
    [InlineData("http", null, null, "GET")]
    [InlineData("tcp", "db.internal:5432", null, "GET")]
    [InlineData("ping", "ping://my nas", null, "GET")]
    [InlineData("docker", null, null, null)]
    [InlineData("none", "not a url", null, "GET")]
    public void Validator_accepts_valid_or_non_http_targets(string? checkType, string? url, string? healthCheckUrl, string? method)
    {
        Assert.Null(ServiceCheckConfigValidator.Validate(checkType, url, healthCheckUrl, method));
    }

    [Theory]
    [InlineData("http", "http://my service", null, "GET", ServiceCheckConfigValidator.InvalidUrlMessage)]
    [InlineData("http", "https://ok.example.com", "http://[::1", "GET", ServiceCheckConfigValidator.InvalidUrlMessage)]
    [InlineData(null, "http://exa mple.com", null, null, ServiceCheckConfigValidator.InvalidUrlMessage)]
    [InlineData("http", "https://example.com", null, "GE T", ServiceCheckConfigValidator.InvalidMethodMessage)]
    [InlineData("http", "https://example.com", null, "GET\r\nX: 1", ServiceCheckConfigValidator.InvalidMethodMessage)]
    public void Validator_rejects_targets_that_would_throw_in_the_checker(string? checkType, string? url, string? healthCheckUrl, string? method, string expected)
    {
        Assert.Equal(expected, ServiceCheckConfigValidator.Validate(checkType, url, healthCheckUrl, method));
    }
}
