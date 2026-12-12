using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Infrastructure.Resilience;

/// <summary>
/// The location-side counterpart of <see cref="ResilientCachingProvider"/> (ADR-0009): the same
/// cache → stats → <c>stale-if-error</c> fallback pipeline (ADR-0007), applied to every
/// <see cref="ILocationProvider"/> as a decorator so each section gets caching, stats and fallback
/// without re-implementing them. Flow per call:
/// <list type="number">
/// <item>Fresh cache hit ⇒ return it as <see cref="SourceStatus.Ok"/> (no outbound call, not recorded).</item>
/// <item>Otherwise call the inner provider, measure wall-clock latency, and record it to the stats store
/// under the section key (so OpenWeatherMap lands in a <c>weather</c> bucket and location-news folds
/// into the same <c>news</c> bucket as search — one external API, one bucket).</item>
/// <item>On success ⇒ cache the result and return it.</item>
/// <item>On <see cref="SourceStatus.Error"/> ⇒ serve a bounded-stale cached entry as
/// <see cref="SourceStatus.Fallback"/> if one exists, else return the error.</item>
/// </list>
/// The location cache key (<see cref="CacheKey.For(string, ProviderLocationQuery)"/>) is prefixed so
/// it never collides with a search entry for the same source.
/// </summary>
public sealed class ResilientCachingLocationProvider : ILocationProvider
{
    private readonly ILocationProvider _inner;
    private readonly ICacheService _cache;
    private readonly IStatsStore _stats;
    private readonly TimeProvider _timeProvider;

    public ResilientCachingLocationProvider(
        ILocationProvider inner, ICacheService cache, IStatsStore stats, TimeProvider timeProvider)
    {
        _inner = inner;
        _cache = cache;
        _stats = stats;
        _timeProvider = timeProvider;
    }

    public string Section => _inner.Section;

    public async Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
    {
        var key = CacheKey.For(Section, query);

        // 1. Fresh hit short-circuits: no outbound call, nothing recorded in stats.
        if (_cache.TryGet<LocationSectionResult>(key, out var fresh) && fresh is not null)
        {
            return fresh;
        }

        // 2. Miss: call the provider and time it. The decorator is the single source of truth for
        //    elapsed, so it records and overwrites ElapsedMs to match.
        var startedAt = _timeProvider.GetTimestamp();
        var result = await _inner.GetAsync(query, cancellationToken);
        var elapsedMs = (long)_timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;

        _stats.Record(Section, elapsedMs);
        result = result with { ElapsedMs = elapsedMs };

        // 3. Success: refresh the cache entry.
        if (result.Status == SourceStatus.Ok)
        {
            _cache.Set(key, result);
            return result;
        }

        // 4. Error: serve a bounded-stale entry as Fallback if one is still within the stale window.
        if (_cache.TryGetStale<LocationSectionResult>(key, out var stale, out var cachedAt) && stale is not null)
        {
            return stale with
            {
                Status = SourceStatus.Fallback,
                ElapsedMs = elapsedMs,
                StaleAsOf = cachedAt,
                Error = result.Error,
            };
        }

        return result;
    }
}
