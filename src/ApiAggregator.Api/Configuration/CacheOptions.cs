using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Caching settings, bound from the <c>Cache</c> section and validated at startup. Like
/// <see cref="StatsOptions"/> there is no in-code default (per the "no silent config fallback"
/// rule): a missing or non-positive value fails validation and the host refuses to start.
/// </summary>
/// <remarks>
/// A cached entry is governed by two ages measured from when it was written (bounded
/// <c>stale-if-error</c>, ADR-0007): within <see cref="TtlSeconds"/> it is served proactively
/// (a fresh hit short-circuits the provider call); between <see cref="TtlSeconds"/> and
/// <see cref="FallbackMaxStaleSeconds"/> it is served only as a fallback when the provider fails;
/// beyond that it is evicted.
/// </remarks>
public sealed class CacheOptions : IValidatableObject
{
    public const string SectionName = "Cache";

    /// <summary>Fresh window, in seconds: how long an entry short-circuits the provider call.</summary>
    [Range(1, int.MaxValue)]
    public int TtlSeconds { get; init; }

    /// <summary>
    /// Maximum age, in seconds, at which a stale entry may still be served as a fallback on
    /// provider failure. Must be <c>&gt;= TtlSeconds</c>.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int FallbackMaxStaleSeconds { get; init; }

    /// <summary>The fresh TTL as a <see cref="TimeSpan"/> (derived; not bound from config).</summary>
    public TimeSpan Ttl => TimeSpan.FromSeconds(TtlSeconds);

    /// <summary>The stale-if-error retention as a <see cref="TimeSpan"/> (derived; not bound).</summary>
    public TimeSpan FallbackMaxStale => TimeSpan.FromSeconds(FallbackMaxStaleSeconds);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FallbackMaxStaleSeconds < TtlSeconds)
        {
            yield return new ValidationResult(
                $"{nameof(FallbackMaxStaleSeconds)} ({FallbackMaxStaleSeconds}) must be greater than or equal to {nameof(TtlSeconds)} ({TtlSeconds}).",
                [nameof(FallbackMaxStaleSeconds), nameof(TtlSeconds)]);
        }
    }
}
