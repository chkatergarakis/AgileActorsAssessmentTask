using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests;

/// <summary>
/// Extends the "no silent config fallback" rule (CLAUDE.md, traceability row 13) to JWT: a missing
/// signing key, a signing key too short for HS256, or an empty user list makes the host fail fast at
/// startup rather than issuing tokens no one can validate or falling back to a default user
/// (<c>BUSINESS_REQUIREMENTS.md</c> §3.4, ADR-0010).
/// </summary>
/// <remarks>
/// Each test starts from the complete valid secret set (<see cref="ConfigValidationHost"/>) and then
/// removes or breaks exactly the JWT setting under test, so the thrown
/// <see cref="OptionsValidationException"/> is attributable to that setting. The host runs in a
/// non-Development environment so the developer's local user-secrets cannot supply the omitted key
/// (see <see cref="ConfigValidationHost"/>).
/// </remarks>
public sealed class JwtOptionsValidationTests
{
    [Fact]
    public void Missing_signing_key_fails_fast_at_startup()
    {
        var config = ConfigValidationHost.RequiredSecrets();
        config.Remove("Jwt:SigningKey");

        using var factory = ConfigValidationHost.Create(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public void No_configured_users_fails_fast_at_startup()
    {
        var config = ConfigValidationHost.RequiredSecrets();
        config.Remove("Jwt:Users:0:Username");
        config.Remove("Jwt:Users:0:Password");

        using var factory = ConfigValidationHost.Create(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Signing_key_too_short_for_hs256_fails_fast_at_startup()
    {
        var config = ConfigValidationHost.RequiredSecrets();
        config["Jwt:SigningKey"] = "too-short";

        using var factory = ConfigValidationHost.Create(config);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
