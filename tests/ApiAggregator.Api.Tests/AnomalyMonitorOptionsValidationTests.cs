using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests;

/// <summary>
/// Proves the "no silent config fallback" rule (CLAUDE.md, traceability row 13) for the anomaly
/// monitor: a non-positive <c>AnomalyMonitor</c> setting fails fast at startup via
/// <c>ValidateOnStart</c> rather than being silently defaulted (ADR-0011). Starts from the complete
/// valid secret set and breaks exactly one AnomalyMonitor value, so the override is the single failure
/// (and the non-Development host keeps the developer's user-secrets out — see
/// <see cref="ConfigValidationHost"/>).
/// </summary>
public sealed class AnomalyMonitorOptionsValidationTests
{
    [Theory]
    [InlineData("AnomalyMonitor:WindowMinutes", "0")]
    [InlineData("AnomalyMonitor:ThresholdPercent", "0")]
    [InlineData("AnomalyMonitor:IntervalSeconds", "0")]
    [InlineData("AnomalyMonitor:MinimumRequests", "0")]
    public void Non_positive_setting_fails_fast_at_startup(string key, string value)
    {
        var settings = ConfigValidationHost.RequiredSecrets();
        settings[key] = value; // overrides the valid appsettings.json value

        using var factory = ConfigValidationHost.Create(settings);

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }
}
