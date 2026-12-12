using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests;

/// <summary>
/// Proves the "no silent config fallback" rule (CLAUDE.md, traceability row 13): a required provider
/// secret that is absent makes the host fail fast at startup rather than running degraded.
/// </summary>
public sealed class StartupConfigValidationTests
{
    [Fact]
    public void Missing_openweathermap_api_key_fails_fast_at_startup()
    {
        // Supply every required secret EXCEPT OpenWeatherMap:ApiKey, so OWM is the single failure.
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["NewsApi:ApiKey"] = "test-news-api-key",
                    ["Spotify:ClientId"] = "test-client-id",
                    ["Spotify:ClientSecret"] = "test-client-secret",
                    // OpenWeatherMap:ApiKey intentionally omitted
                })));

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
