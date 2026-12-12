using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Boots the real app for integration tests while supplying the required provider credentials that
/// are intentionally absent from the committed <c>appsettings.json</c> (secrets live in
/// user-secrets / environment variables). Without these, the fail-fast options validation
/// (<c>ValidateOnStart</c>) would abort host startup. Add further required secrets here as new
/// providers land (e.g. Spotify client id/secret).
/// </summary>
public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NewsApi:ApiKey"] = "test-news-api-key",
                ["Spotify:ClientId"] = "test-client-id",
                ["Spotify:ClientSecret"] = "test-client-secret",
                ["OpenWeatherMap:ApiKey"] = "test-owm-api-key",
            });
        });
    }
}
