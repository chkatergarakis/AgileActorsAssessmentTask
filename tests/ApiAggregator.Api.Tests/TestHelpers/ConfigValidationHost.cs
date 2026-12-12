using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Builds a <see cref="WebApplicationFactory{TEntryPoint}"/> for the startup config-validation tests
/// (traceability row 13). Two things make these tests hermetic and meaningful:
/// <list type="number">
/// <item><description>
/// The host runs in a <b>non-Development</b> environment, so <c>WebApplication.CreateBuilder</c> does
/// <b>not</b> add the project's user-secrets layer. Without this, a developer who has the provider
/// keys / JWT secret in their local user-secrets would have the "omitted" key silently supplied, so
/// the host would not fail fast and the negative tests would spuriously fail on that machine (while
/// still passing in CI). <c>appsettings.json</c> still loads, so the non-secret shape is intact.
/// </description></item>
/// <item><description>
/// <see cref="RequiredSecrets"/> provides a <b>complete</b> valid secret set; a test removes or breaks
/// exactly one key, so the resulting <c>OptionsValidationException</c> is attributable to that key
/// rather than to some other missing secret.
/// </description></item>
/// </list>
/// </summary>
public static class ConfigValidationHost
{
    /// <summary>Environment name that is deliberately not "Development" (so user-secrets stay out).</summary>
    public const string EnvironmentName = "Testing";

    /// <summary>
    /// Every required secret, all valid. <c>Jwt:Issuer</c> / <c>Jwt:Audience</c> /
    /// <c>Jwt:AccessTokenLifetimeSeconds</c> and the <c>AnomalyMonitor</c> section come from the app's
    /// <c>appsettings.json</c>, which still loads in the non-Development environment.
    /// </summary>
    public static Dictionary<string, string?> RequiredSecrets() => new()
    {
        ["NewsApi:ApiKey"] = "test-news-api-key",
        ["Spotify:ClientId"] = "test-client-id",
        ["Spotify:ClientSecret"] = "test-client-secret",
        ["OpenWeatherMap:ApiKey"] = "test-owm-api-key",
        ["Jwt:SigningKey"] = "test-signing-key-which-is-at-least-32-bytes-long",
        ["Jwt:Users:0:Username"] = "test-user",
        ["Jwt:Users:0:Password"] = "test-password",
    };

    /// <summary>
    /// A factory whose configuration is <c>appsettings.json</c> plus the supplied overrides only — no
    /// user-secrets — running in the <see cref="EnvironmentName"/> environment.
    /// </summary>
    public static WebApplicationFactory<Program> Create(Dictionary<string, string?> config) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(EnvironmentName);
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(config));
        });
}
