using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Stats;

public sealed class InMemoryStatsStoreTests
{
    private static InMemoryStatsStore CreateStore(int fastMaxMs = 100, int slowMinMs = 200) =>
        new(Options.Create(new StatsOptions { FastMaxMs = fastMaxMs, SlowMinMs = slowMinMs }));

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
}
