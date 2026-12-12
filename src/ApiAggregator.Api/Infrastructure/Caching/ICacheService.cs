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
    /// Fresh read: returns <c>true</c> and the value when an entry exists and is still within its
    /// fresh TTL (used to short-circuit the provider call); otherwise <c>false</c> with
    /// <paramref name="value"/> set to <c>default</c>.
    /// </summary>
    bool TryGet<T>(string key, out T? value);

    /// <summary>
    /// Stale read (fallback only): returns <c>true</c> and the value when an entry exists within
    /// the stale-if-error window — fresh <i>or</i> stale — along with <paramref name="cachedAt"/>,
    /// the time it was originally written. Used on the provider-error branch (ADR-0007).
    /// </summary>
    bool TryGetStale<T>(string key, out T? value, out DateTimeOffset cachedAt);

    /// <summary>Stores <paramref name="value"/> under <paramref name="key"/>, time-stamped now.</summary>
    void Set<T>(string key, T value);
}
