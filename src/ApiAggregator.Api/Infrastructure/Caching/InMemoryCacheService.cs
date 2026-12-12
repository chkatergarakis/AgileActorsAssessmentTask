using ApiAggregator.Api.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Infrastructure.Caching;

/// <summary>
/// <see cref="ICacheService"/> backed by <see cref="IMemoryCache"/> (ADR-0005). Expiry is driven
/// by the injected <see cref="TimeProvider"/> rather than the cache's own clock, so TTL behaviour
/// is deterministically testable (ADR-0005 rationale). Each entry also carries a physical
/// <see cref="MemoryCacheEntryOptions.AbsoluteExpirationRelativeToNow"/> so unused keys are
/// evicted under real time instead of lingering forever.
/// </summary>
public sealed class InMemoryCacheService : ICacheService
{
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _ttl;

    public InMemoryCacheService(IMemoryCache cache, IOptions<CacheOptions> options, TimeProvider timeProvider)
    {
        _cache = cache;
        _timeProvider = timeProvider;
        _ttl = options.Value.Ttl;
    }

    public bool TryGet<T>(string key, out T? value)
    {
        if (_cache.TryGetValue(key, out var stored) && stored is Entry<T> entry)
        {
            if (_timeProvider.GetUtcNow() < entry.ExpiresAt)
            {
                value = entry.Value;
                return true;
            }

            // Logically expired per the injected clock; drop it so it can't be served again.
            _cache.Remove(key);
        }

        value = default;
        return false;
    }

    public void Set<T>(string key, T value)
    {
        var entry = new Entry<T>(value, _timeProvider.GetUtcNow() + _ttl);
        _cache.Set(key, entry, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = _ttl });
    }

    /// <summary>Wraps the cached value with its absolute expiry (per the injected clock).</summary>
    private sealed record Entry<T>(T Value, DateTimeOffset ExpiresAt);
}
