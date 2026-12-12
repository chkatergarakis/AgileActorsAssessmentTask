using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Stats;

public sealed class InMemoryStatsStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static InMemoryStatsStore CreateStore(
        int fastMaxMs = 100, int slowMinMs = 200, TimeProvider? timeProvider = null) =>
        new(
            Options.Create(new StatsOptions { FastMaxMs = fastMaxMs, SlowMinMs = slowMinMs }),
            timeProvider ?? TimeProvider.System);

    [Fact]
    public void Records_total_requests_and_average_response_time()
    {
        var store = CreateStore();

        store.Record("news", 100);
        store.Record("news", 200);
        store.Record("news", 300);

        var stat = Assert.Single(store.Snapshot().Sources);
        Assert.Equal("news", stat.Source);
        Assert.Equal(3, stat.TotalRequests);
        Assert.Equal(200d, stat.AverageResponseMs);
    }

    [Fact]
    public void Classifies_calls_into_buckets_at_the_threshold_boundaries()
    {
        var store = CreateStore(fastMaxMs: 100, slowMinMs: 200);

        // fast: <100 ; average: 100..200 inclusive ; slow: >200
        foreach (var elapsed in new long[] { 99, 100, 150, 200, 201 })
        {
            store.Record("code", elapsed);
        }

        var stat = Assert.Single(store.Snapshot().Sources);
        Assert.Equal(5, stat.TotalRequests);
        Assert.Equal(1, stat.Fast);     // 99
        Assert.Equal(3, stat.Average);  // 100, 150, 200
        Assert.Equal(1, stat.Slow);     // 201
    }

    [Fact]
    public void Unknown_source_has_no_entry_until_recorded()
    {
        var store = CreateStore();

        Assert.Empty(store.Snapshot().Sources);
    }

    [Fact]
    public void Concurrent_writes_do_not_lose_updates()
    {
        var store = CreateStore();
        const int workers = 16;
        const int perWorker = 1_000;

        // Two sources written from every worker simultaneously: proves both the per-accumulator
        // Interlocked path and the ConcurrentDictionary insertion are race-free.
        Parallel.For(0, workers, _ =>
        {
            for (var i = 0; i < perWorker; i++)
            {
                store.Record("code", 50);   // fast
                store.Record("news", 250);  // slow
            }
        });

        var snapshot = store.Snapshot();
        const long expected = workers * perWorker;

        var code = Assert.Single(snapshot.Sources, s => s.Source == "code");
        Assert.Equal(expected, code.TotalRequests);
        Assert.Equal(expected, code.Fast);
        Assert.Equal(50d, code.AverageResponseMs);

        var news = Assert.Single(snapshot.Sources, s => s.Source == "news");
        Assert.Equal(expected, news.TotalRequests);
        Assert.Equal(expected, news.Slow);
        Assert.Equal(250d, news.AverageResponseMs);
    }

    [Fact]
    public void WindowSnapshot_separates_recent_calls_from_the_overall_average()
    {
        var clock = new FakeTimeProvider(Start);
        var store = CreateStore(timeProvider: clock);

        // Two slow calls now...
        store.Record("news", 1000);
        store.Record("news", 1000);
        // ...then two fast calls ten minutes later (outside a 5-minute window).
        clock.Advance(TimeSpan.FromMinutes(10));
        store.Record("news", 100);
        store.Record("news", 100);

        var news = Assert.Single(store.WindowSnapshot(TimeSpan.FromMinutes(5)).Sources);
        Assert.Equal("news", news.Source);
        Assert.Equal(2, news.RecentRequests);        // only the two recent fast calls
        Assert.Equal(100d, news.RecentAverageMs);
        Assert.Equal(550d, news.OverallAverageMs);    // (1000+1000+100+100)/4 — all calls
    }

    [Fact]
    public void WindowSnapshot_excludes_calls_older_than_the_window_but_keeps_them_in_overall()
    {
        var clock = new FakeTimeProvider(Start);
        var store = CreateStore(timeProvider: clock);

        store.Record("code", 500);
        clock.Advance(TimeSpan.FromMinutes(30));

        var code = Assert.Single(store.WindowSnapshot(TimeSpan.FromMinutes(5)).Sources);
        Assert.Equal(0, code.RecentRequests);
        Assert.Equal(0d, code.RecentAverageMs);
        Assert.Equal(500d, code.OverallAverageMs);
    }

    [Fact]
    public void WindowSnapshot_includes_the_current_minute_and_the_preceding_window()
    {
        var clock = new FakeTimeProvider(Start);
        var store = CreateStore(timeProvider: clock);

        // One call per minute for five consecutive minutes; a 5-minute window covers all five.
        for (var minute = 0; minute < 5; minute++)
        {
            store.Record("code", 200);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        // Clock is now at minute 5; window [minute 1 .. minute 5] should still hold the last four.
        var code = Assert.Single(store.WindowSnapshot(TimeSpan.FromMinutes(5)).Sources);
        Assert.Equal(4, code.RecentRequests);
        Assert.Equal(200d, code.RecentAverageMs);
        Assert.Equal(200d, code.OverallAverageMs);
    }

    [Fact]
    public void WindowSnapshot_concurrent_writes_within_the_window_are_not_lost()
    {
        var clock = new FakeTimeProvider(Start);
        var store = CreateStore(timeProvider: clock);
        const int workers = 16;
        const int perWorker = 1_000;

        Parallel.For(0, workers, _ =>
        {
            for (var i = 0; i < perWorker; i++)
            {
                store.Record("code", 100);
            }
        });

        var code = Assert.Single(store.WindowSnapshot(TimeSpan.FromMinutes(5)).Sources);
        Assert.Equal(workers * perWorker, code.RecentRequests);
        Assert.Equal(100d, code.RecentAverageMs);
    }
}
