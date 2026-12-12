using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests;

/// <summary>
/// Extends the "no silent config fallback" rule (CLAUDE.md, traceability row 13) to JWT: a missing
/// signing key, a signing key too short for HS256, or an empty user list makes the host fail fast at
/// startup rather than issuing tokens no one can validate or falling back to a default user
/// (<c>BUSINESS_REQUIREMENTS.md</c> §3.4, ADR-0010).
/// </summary>
public sealed class JwtOptionsValidationTests
{
    // Every provider secret present so the single JWT setting under test is the only failure.
    // Jwt:Issuer / Jwt:Audience / Jwt:AccessTokenLifetimeSeconds come from the app's appsettings.json.
    private static Dictionary<string, string?> ProviderSecrets() => new()
    {
        ["NewsApi:ApiKey"] = "test-news-api-key",
        ["Spotify:ClientId"] = "test-client-id",
        ["Spotify:ClientSecret"] = "test-client-secret",
        ["OpenWeatherMap:ApiKey"] = "test-owm-api-key",
    };

    private static WebApplicationFactory<Program> FactoryWith(Dictionary<string, string?> config) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(config)));

    [Fact]
    public void Missing_signing_key_fails_fast_at_startup()
    {
        var config = ProviderSecrets();
        config["Jwt:Users:0:Username"] = "u";
        config["Jwt:Users:0:Password"] = "p";
        // Jwt:SigningKey intentionally omitted.

        using var factory = FactoryWith(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public void No_configured_users_fails_fast_at_startup()
    {
        var config = ProviderSecrets();
        config["Jwt:SigningKey"] = "a-valid-signing-key-at-least-32-bytes-long";
        // No Jwt:Users entries.

        using var factory = FactoryWith(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Signing_key_too_short_for_hs256_fails_fast_at_startup()
    {
        var config = ProviderSecrets();
        config["Jwt:SigningKey"] = "too-short";
        config["Jwt:Users:0:Username"] = "u";
        config["Jwt:Users:0:Password"] = "p";

        using var factory = FactoryWith(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
