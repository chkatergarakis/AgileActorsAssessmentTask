using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Transient-fault handling for outbound provider HTTP calls, bound from the <c>Resilience</c>
/// section and validated at startup (no in-code defaults — fail fast if missing). Applied as an
/// HTTP resilience handler on each provider's typed client (ADR-0007).
/// </summary>
public sealed class ResilienceOptions
{
    public const string SectionName = "Resilience";

    /// <summary>Number of retry attempts after the first failure (exponential backoff + jitter).</summary>
    [Range(0, 10)]
    public int RetryCount { get; init; }

    /// <summary>Base delay before the first retry, in milliseconds (grows exponentially).</summary>
    [Range(1, int.MaxValue)]
    public int BaseDelayMs { get; init; }

    /// <summary>Total timeout per outbound call, in seconds.</summary>
    [Range(1, int.MaxValue)]
    public int TimeoutSeconds { get; init; }
}
