using ApiAggregator.Api.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Infrastructure.Caching;

/// <summary>
/// <see cref="ICacheService"/> backed by <see cref="IMemoryCache"/> (ADR-0005), implementing the
/// bounded <c>stale-if-error</c> policy (ADR-0007). Each entry is time-stamped with its write time;
/// freshness and staleness are evaluated against the injected <see cref="TimeProvider"/> so TTL
/// behaviour is deterministically testable. Entries are physically retained for the full
/// stale-if-error window so the fallback read can still find them after the fresh TTL lapses.
/// </summary>
public sealed class InMemoryCacheService : ICacheService
{
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ttl;
    private readonly TimeSpan _fallbackMaxStale;

    public InMemoryCacheService(IMemoryCache cache, IOptions<CacheOptions> options, TimeProvider timeProvider)
    {
        _cache = cache;
        _timeProvider = timeProvider;
        _ttl = options.Value.Ttl;
        _fallbackMaxStale = options.Value.FallbackMaxStale;
    }

    public bool TryGet<T>(string key, out T? value)
    {
        if (_cache.TryGetValue(key, out var stored) && stored is Entry<T> entry
            && _timeProvider.GetUtcNow() < entry.CachedAt + _ttl)
        {
            value = entry.Value;
            return true;
        }

        value = default;
        return false;
    }

    public bool TryGetStale<T>(string key, out T? value, out DateTimeOffset cachedAt)
    {
        if (_cache.TryGetValue(key, out var stored) && stored is Entry<T> entry
            && _timeProvider.GetUtcNow() < entry.CachedAt + _fallbackMaxStale)
        {
            value = entry.Value;
            cachedAt = entry.CachedAt;
            return true;
        }

        value = default;
        cachedAt = default;
        return false;
    }

    public void Set<T>(string key, T value)
    {
        var entry = new Entry<T>(value, _timeProvider.GetUtcNow());
        _cache.Set(key, entry, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = _fallbackMaxStale });
    }

    /// <summary>Wraps the cached value with the time it was written (per the injected clock).</summary>
    private sealed record Entry<T>(T Value, DateTimeOffset CachedAt);
}
