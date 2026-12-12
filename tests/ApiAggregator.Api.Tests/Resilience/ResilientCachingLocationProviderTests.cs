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

public sealed class ResilientCachingLocationProviderTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private static readonly WeatherData Weather = new() { TempC = 12.4, Condition = "Clear" };

    private static ProviderLocationQuery Query() => new() { City = "Athens", Units = "metric", Lang = "en" };

    private sealed class FakeProvider : ILocationProvider
    {
        public int Calls { get; private set; }
        public Func<LocationSectionResult> Next { get; set; }
            = () => LocationSectionResult.Ok(SourceKeys.Weather, Weather, 5);
        public string Section => SourceKeys.Weather;

        public Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Next());
        }
    }

    private static (ResilientCachingLocationProvider sut, FakeProvider inner, InMemoryStatsStore stats, FakeTimeProvider clock)
        Build(int ttlSeconds = 60, int fallbackMaxStaleSeconds = 600)
    {
        var clock = new FakeTimeProvider(Start);
        var cache = new InMemoryCacheService(
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new CacheOptions { TtlSeconds = ttlSeconds, FallbackMaxStaleSeconds = fallbackMaxStaleSeconds }),
            clock);
        var stats = new InMemoryStatsStore(Options.Create(new StatsOptions { FastMaxMs = 100, SlowMinMs = 200 }), clock);
        var inner = new FakeProvider();
        var sut = new ResilientCachingLocationProvider(inner, cache, stats, clock);
        return (sut, inner, stats, clock);
    }

    private static long TotalRequests(InMemoryStatsStore stats) =>
        stats.Snapshot().Sources.SingleOrDefault()?.TotalRequests ?? 0;

    [Fact]
    public async Task Fresh_cache_hit_short_circuits_the_provider_and_is_not_recorded()
    {
        var (sut, inner, stats, _) = Build();

        await sut.GetAsync(Query(), CancellationToken.None);          // miss → provider called, cached
        var second = await sut.GetAsync(Query(), CancellationToken.None); // fresh hit

        Assert.Equal(1, inner.Calls);
        Assert.Equal(SourceStatus.Ok, second.Status);
        Assert.Equal(1, TotalRequests(stats));
    }

    [Fact]
    public async Task Cold_successful_call_records_stats_under_the_section_key()
    {
        var (sut, _, stats, _) = Build();

        var result = await sut.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        var stat = Assert.Single(stats.Snapshot().Sources);
        Assert.Equal(SourceKeys.Weather, stat.Source);
        Assert.Equal(1, stat.TotalRequests);
    }

    [Fact]
    public async Task Provider_error_with_a_stale_entry_serves_it_as_fallback()
    {
        var (sut, inner, _, clock) = Build(ttlSeconds: 60, fallbackMaxStaleSeconds: 600);

        await sut.GetAsync(Query(), CancellationToken.None);  // seed a success (cached at Start)
        clock.Advance(TimeSpan.FromSeconds(120));             // past fresh, within stale window
        inner.Next = () => LocationSectionResult.Failed(SourceKeys.Weather, 0, "boom");

        var result = await sut.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Fallback, result.Status);
        Assert.Equal(Weather, Assert.IsType<WeatherData>(result.Payload));  // stale payload served
        Assert.Equal(Start, result.StaleAsOf);
    }

    [Fact]
    public async Task Provider_error_with_no_cached_entry_degrades_to_error()
    {
        var (sut, inner, _, _) = Build();
        inner.Next = () => LocationSectionResult.Failed(SourceKeys.Weather, 0, "boom");

        var result = await sut.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Null(result.Payload);
    }
}
