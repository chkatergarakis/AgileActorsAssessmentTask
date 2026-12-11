using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Logging;

namespace ApiAggregator.Api.Tests.Logging;

public sealed class BodyLoggingPolicyTests
{
    [Theory]
    [InlineData(null, true, true)]    // unset → default to environment (Development)
    [InlineData(null, false, false)]  // unset → default to environment (Production)
    [InlineData(true, false, true)]   // explicit on wins in Production
    [InlineData(false, true, false)]  // explicit off wins in Development
    public void IncludeApiBodies_resolves_flag_then_environment(bool? configured, bool isDevelopment, bool expected)
    {
        var policy = new BodyLoggingPolicy(new RequestLoggingOptions { IncludeApiBodies = configured }, isDevelopment);

        Assert.Equal(expected, policy.IncludeApiBodies);
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    public void IncludeProviderBodies_resolves_flag_then_environment(bool? configured, bool isDevelopment, bool expected)
    {
        var policy = new BodyLoggingPolicy(new RequestLoggingOptions { IncludeProviderBodies = configured }, isDevelopment);

        Assert.Equal(expected, policy.IncludeProviderBodies);
    }

    [Fact]
    public void Truncate_leaves_short_body_unchanged()
    {
        var policy = new BodyLoggingPolicy(new RequestLoggingOptions { MaxBodyChars = 10 }, isDevelopment: true);

        Assert.Equal("short", policy.Truncate("short"));
    }

    [Fact]
    public void Truncate_caps_long_body_and_marks_it()
    {
        var policy = new BodyLoggingPolicy(new RequestLoggingOptions { MaxBodyChars = 5 }, isDevelopment: true);

        var result = policy.Truncate("0123456789");

        Assert.StartsWith("01234", result);
        Assert.Contains("truncated", result);
        Assert.DoesNotContain("56789", result);
    }
}
