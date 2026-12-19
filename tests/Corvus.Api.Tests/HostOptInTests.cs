using Corvus.Api.Services;
using Xunit;

namespace Corvus.Api.Tests;

public class HostOptInTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("1", false)]
    [InlineData("true", true)]
    public void SystemdNeedsExplicitOptIn(string? value, bool expected) =>
        Assert.Equal(expected, HostTools.IsEnabled(value));
}
