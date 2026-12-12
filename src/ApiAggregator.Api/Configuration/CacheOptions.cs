using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Caching settings, bound from the <c>Cache</c> section and validated at startup. Like
/// <see cref="StatsOptions"/> there is no in-code default (per the "no silent config fallback"
/// rule): a missing or non-positive <see cref="TtlSeconds"/> fails the range check and the host
/// refuses to start.
/// </summary>
public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    /// <summary>Time-to-live for each cache entry, in seconds.</summary>
    [Range(1, int.MaxValue)]
    public int TtlSeconds { get; init; }

    /// <summary>The TTL as a <see cref="TimeSpan"/> (derived; not bound from config).</summary>
    public TimeSpan Ttl => TimeSpan.FromSeconds(TtlSeconds);
}
