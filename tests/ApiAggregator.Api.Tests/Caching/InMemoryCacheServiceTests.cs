using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Caching;

public sealed class InMemoryCacheServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private static (InMemoryCacheService cache, FakeTimeProvider clock) Create(
        int ttlSeconds = 60, int fallbackMaxStaleSeconds = 600)
    {
        var clock = new FakeTimeProvider(Start);
        var cache = new InMemoryCacheService(
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new CacheOptions
            {
                TtlSeconds = ttlSeconds,
                FallbackMaxStaleSeconds = fallbackMaxStaleSeconds,
            }),
            clock);
        return (cache, clock);
    }

    [Fact]
    public void TryGet_misses_when_key_was_never_set()
    {
        var (cache, _) = Create();

        var hit = cache.TryGet<string>("missing", out var value);

        Assert.False(hit);
        Assert.Null(value);
    }

    [Fact]
    public void TryGet_returns_the_value_within_the_ttl_window()
    {
        var (cache, clock) = Create(ttlSeconds: 60);
        cache.Set("k", "v");

        clock.Advance(TimeSpan.FromSeconds(59));
        var hit = cache.TryGet<string>("k", out var value);

        Assert.True(hit);
        Assert.Equal("v", value);
    }

    [Fact]
    public void TryGet_misses_once_the_ttl_has_elapsed()
    {
        var (cache, clock) = Create(ttlSeconds: 60);
        cache.Set("k", "v");

        clock.Advance(TimeSpan.FromSeconds(60)); // expiry is exclusive: now == ExpiresAt ⇒ expired
        var hit = cache.TryGet<string>("k", out var value);

        Assert.False(hit);
        Assert.Null(value);
    }

    [Fact]
    public void TryGetStale_serves_a_past_fresh_entry_within_the_stale_window()
    {
        var (cache, clock) = Create(ttlSeconds: 60, fallbackMaxStaleSeconds: 600);
        cache.Set("k", "v");

        clock.Advance(TimeSpan.FromSeconds(120)); // past fresh TTL, within stale window

        Assert.False(cache.TryGet<string>("k", out _));                    // not served proactively
        Assert.True(cache.TryGetStale<string>("k", out var value, out var cachedAt));
        Assert.Equal("v", value);
        Assert.Equal(Start, cachedAt);                                     // original fetch time
    }

    [Fact]
    public void TryGetStale_misses_once_the_stale_window_has_elapsed()
    {
        var (cache, clock) = Create(ttlSeconds: 60, fallbackMaxStaleSeconds: 600);
        cache.Set("k", "v");

        clock.Advance(TimeSpan.FromSeconds(600)); // stale window is exclusive at the boundary

        Assert.False(cache.TryGetStale<string>("k", out var value, out _));
        Assert.Null(value);
    }

    [Fact]
    public void Entries_under_different_keys_do_not_collide()
    {
        var (cache, _) = Create();

        cache.Set("a", 1);
        cache.Set("b", 2);

        Assert.True(cache.TryGet<int>("a", out var a));
        Assert.True(cache.TryGet<int>("b", out var b));
        Assert.Equal(1, a);
        Assert.Equal(2, b);
    }
}
