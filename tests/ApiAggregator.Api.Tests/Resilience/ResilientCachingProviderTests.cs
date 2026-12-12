using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Resilience;

public sealed class ResilientCachingProviderTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private static readonly NormalizedItem Item = new()
    {
        Source = SourceKeys.Code,
        Title = "octocat/Hello-World",
    };

    private static ProviderSearchQuery Query() => new() { Query = "aggregator", PageSize = 10 };

    private sealed class FakeProvider : ISourceProvider
    {
        public int Calls { get; private set; }
        public Func<ProviderResult> Next { get; set; } = () => ProviderResult.Ok(SourceKeys.Code, [Item], 5);
        public string Source => SourceKeys.Code;

        public Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Next());
        }
    }

    private static (ResilientCachingProvider sut, FakeProvider inner, InMemoryStatsStore stats, FakeTimeProvider clock)
        Build(int ttlSeconds = 60, int fallbackMaxStaleSeconds = 600)
    {
        var clock = new FakeTimeProvider(Start);
        var cache = new InMemoryCacheService(
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new CacheOptions { TtlSeconds = ttlSeconds, FallbackMaxStaleSeconds = fallbackMaxStaleSeconds }),
            clock);
        var stats = new InMemoryStatsStore(Options.Create(new StatsOptions { FastMaxMs = 100, SlowMinMs = 200 }), clock);
        var inner = new FakeProvider();
        var sut = new ResilientCachingProvider(inner, cache, stats, clock);
        return (sut, inner, stats, clock);
    }

    private static long TotalRequests(InMemoryStatsStore stats) =>
        stats.Snapshot().Sources.SingleOrDefault()?.TotalRequests ?? 0;

    [Fact]
    public async Task Fresh_cache_hit_short_circuits_the_provider_and_is_not_recorded()
    {
        var (sut, inner, stats, _) = Build();

        await sut.SearchAsync(Query(), CancellationToken.None); // miss → provider called, cached
        var second = await sut.SearchAsync(Query(), CancellationToken.None); // fresh hit

        Assert.Equal(1, inner.Calls);                 // provider not called the second time
        Assert.Equal(SourceStatus.Ok, second.Status);
        Assert.Equal(1, TotalRequests(stats));        // the hit added nothing to stats
    }

    [Fact]
    public async Task Cold_successful_call_records_stats_and_reports_measured_elapsed()
    {
        var (sut, _, stats, _) = Build();

        var result = await sut.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Single(result.Items);
        var stat = Assert.Single(stats.Snapshot().Sources);
        Assert.Equal(1, stat.TotalRequests);
    }

    [Fact]
    public async Task Provider_error_with_a_stale_entry_serves_it_as_fallback()
    {
        var (sut, inner, stats, clock) = Build(ttlSeconds: 60, fallbackMaxStaleSeconds: 600);

        await sut.SearchAsync(Query(), CancellationToken.None);   // seed a success (cached at Start)
        clock.Advance(TimeSpan.FromSeconds(120));                 // past fresh, within stale window
        inner.Next = () => ProviderResult.Failed(SourceKeys.Code, 0, "boom");

        var result = await sut.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Fallback, result.Status);
        Assert.Equal("octocat/Hello-World", Assert.Single(result.Items).Title); // stale data served
        Assert.Equal(Start, result.StaleAsOf);                    // tagged with original fetch time
        Assert.Equal(2, inner.Calls);
        Assert.Equal(2, TotalRequests(stats));                    // both attempts recorded
    }

    [Fact]
    public async Task Provider_error_with_no_cached_entry_degrades_to_error()
    {
        var (sut, inner, stats, _) = Build();
        inner.Next = () => ProviderResult.Failed(SourceKeys.Code, 0, "boom");

        var result = await sut.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Empty(result.Items);
        Assert.Equal(1, TotalRequests(stats));   // the failed attempt is still recorded
    }

    [Fact]
    public async Task Provider_error_past_the_stale_window_degrades_to_error()
    {
        var (sut, inner, _, clock) = Build(ttlSeconds: 60, fallbackMaxStaleSeconds: 600);

        await sut.SearchAsync(Query(), CancellationToken.None);   // cached at Start
        clock.Advance(TimeSpan.FromSeconds(600));                 // beyond the stale window
        inner.Next = () => ProviderResult.Failed(SourceKeys.Code, 0, "boom");

        var result = await sut.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Empty(result.Items);
    }
}
