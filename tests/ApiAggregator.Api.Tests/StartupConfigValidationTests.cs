using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests;

/// <summary>
/// Proves the "no silent config fallback" rule (CLAUDE.md, traceability row 13): a required provider
/// secret that is absent makes the host fail fast at startup rather than running degraded.
/// </summary>
/// <remarks>
/// Starts from the complete valid secret set and removes exactly the OpenWeatherMap key, so the thrown
/// <see cref="OptionsValidationException"/> is attributable to that key. The host runs in a
/// non-Development environment so the developer's local user-secrets cannot supply it (see
/// <see cref="ConfigValidationHost"/>).
/// </remarks>
public sealed class StartupConfigValidationTests
{
    [Fact]
    public void Missing_openweathermap_api_key_fails_fast_at_startup()
    {
        var config = ConfigValidationHost.RequiredSecrets();
        config.Remove("OpenWeatherMap:ApiKey");

        using var factory = ConfigValidationHost.Create(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
