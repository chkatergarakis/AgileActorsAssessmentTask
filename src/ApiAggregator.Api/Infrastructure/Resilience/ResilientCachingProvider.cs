using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Infrastructure.Resilience;

/// <summary>
/// The shared provider execution pipeline (ADR-0007), applied to every <see cref="ISourceProvider"/>
/// as a decorator so caching, stats and fallback live in one place and no provider re-implements
/// them. Flow per call:
/// <list type="number">
/// <item>Fresh cache hit ⇒ return it as <see cref="SourceStatus.Ok"/> (no outbound call, not recorded).</item>
/// <item>Otherwise call the inner provider, measure wall-clock latency, and record it to the stats store.</item>
/// <item>On success ⇒ cache the result and return it.</item>
/// <item>On <see cref="SourceStatus.Error"/> ⇒ serve a bounded-stale cached entry as
/// <see cref="SourceStatus.Fallback"/> (<c>stale-if-error</c>) if one exists, else return the error.</item>
/// </list>
/// Transient-fault retry happens below this, inside the provider's HTTP pipeline (ADR-0007).
/// </summary>
public sealed class ResilientCachingProvider : ISourceProvider
{
    private readonly ISourceProvider _inner;
    private readonly ICacheService _cache;
    private readonly IStatsStore _stats;
    private readonly TimeProvider _timeProvider;

    public ResilientCachingProvider(
        ISourceProvider inner, ICacheService cache, IStatsStore stats, TimeProvider timeProvider)
    {
        _inner = inner;
        _cache = cache;
        _stats = stats;
        _timeProvider = timeProvider;
    }

    public string Source => _inner.Source;

    public async Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
    {
        var key = CacheKey.For(Source, query);

        // 1. Fresh hit short-circuits: no outbound call, nothing recorded in stats.
        if (_cache.TryGet<ProviderResult>(key, out var fresh) && fresh is not null)
        {
            return fresh;
        }

        // 2. Miss: call the provider (HTTP retry happens inside) and time it. The decorator is the
        //    single source of truth for elapsed, so it records and overwrites ElapsedMs to match.
        var startedAt = _timeProvider.GetTimestamp();
        var result = await _inner.SearchAsync(query, cancellationToken);
        var elapsedMs = (long)_timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;

        _stats.Record(Source, elapsedMs);
        result = result with { ElapsedMs = elapsedMs };

        // 3. Success: refresh the cache entry.
        if (result.Status == SourceStatus.Ok)
        {
            _cache.Set(key, result);
            return result;
        }

        // 4. Error: serve a bounded-stale entry as Fallback if one is still within the stale window.
        if (_cache.TryGetStale<ProviderResult>(key, out var stale, out var cachedAt) && stale is not null)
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
