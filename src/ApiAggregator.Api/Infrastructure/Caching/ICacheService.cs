namespace ApiAggregator.Api.Infrastructure.Caching;

/// <summary>
/// A small key/value cache seam (ADR-0005) used to cut redundant outbound provider calls and,
/// within its TTL window, to serve as the fallback source when a provider is unavailable
/// (ADR-0007 option (b)). There is a single, TTL-bound entry per key; the TTL is a service-wide
/// setting (<c>Cache:TtlSeconds</c>), not a per-call argument. The in-memory implementation is
/// swappable for a distributed cache (e.g. Redis) without touching callers.
/// </summary>
public interface ICacheService
{
    /// <summary>
    /// Returns <c>true</c> and the cached value when a non-expired entry exists for <paramref name="key"/>;
    /// otherwise <c>false</c> with <paramref name="value"/> set to <c>default</c>.
    /// </summary>
    bool TryGet<T>(string key, out T? value);

    /// <summary>Stores <paramref name="value"/> under <paramref name="key"/> for the configured TTL.</summary>
    void Set<T>(string key, T value);
}
