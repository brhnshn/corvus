using Corvus.Api.Endpoints;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Corvus.Api.Tests;

public class LocalDockerFilterTests
{
    [Theory]
    [InlineData(null, "", true)]
    [InlineData("local-host", "", true)]
    [InlineData("remote", "", false)]
    [InlineData(null, "?systemId=remote", false)]
    [InlineData("local-host", "?systemId=remote", false)]
    [InlineData("remote", "?systemId=local-host", false)]
    public async Task OnlyLocalTargetsCanReachDocker(string? header, string query, bool allowed)
    {
        var http = new DefaultHttpContext();
        if (header != null) http.Request.Headers["X-System-Id"] = header;
        http.Request.QueryString = new QueryString(query);
        var invoked = false;
        var result = await new LocalDockerFilter().InvokeAsync(
            new DefaultEndpointFilterInvocationContext(http), _ =>
            {
                invoked = true;
                return ValueTask.FromResult<object?>(null);
            });
        Assert.Equal(allowed, invoked);
        if (!allowed) Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }
}
