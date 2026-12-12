using System.Collections.Concurrent;
using ApiAggregator.Api.Configuration;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>
/// In-memory <see cref="IStatsStore"/> backed by a <see cref="ConcurrentDictionary{TKey,TValue}"/>
/// of per-source <see cref="ProviderStat"/> accumulators. The dictionary handles concurrent
/// source insertion (<see cref="ConcurrentDictionary{TKey,TValue}.GetOrAdd(TKey,Func{TKey,TValue})"/>)
/// and each accumulator is itself lock-free, so the whole store is safe under the parallel fan-out.
/// Registered as a singleton so counts persist across requests.
/// </summary>
public sealed class InMemoryStatsStore : IStatsStore
{
    private readonly ConcurrentDictionary<string, ProviderStat> _stats =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly StatsOptions _options;
    private readonly TimeProvider _timeProvider;

    public InMemoryStatsStore(IOptions<StatsOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public void Record(string source, long elapsedMs)
    {
        var stat = _stats.GetOrAdd(source, static _ => new ProviderStat());
        stat.Record(elapsedMs, Classify(elapsedMs), CurrentMinute());
    }

    public StatsSnapshot Snapshot() => new()
    {
        Sources = _stats
            .Select(entry => entry.Value.ToSnapshot(entry.Key))
            .OrderBy(stat => stat.Source, StringComparer.OrdinalIgnoreCase)
            .ToList(),
    };

    public WindowStatsSnapshot WindowSnapshot(TimeSpan window)
    {
        // Whole-minute granularity (ADR-0011): a 5-minute window covers the current minute plus the
        // preceding four, i.e. minute buckets at or after (now - windowMinutes + 1).
        var windowMinutes = (long)Math.Ceiling(window.TotalMinutes);
        var fromMinute = CurrentMinute() - windowMinutes + 1;

        return new WindowStatsSnapshot
        {
            Sources = _stats
                .Select(entry => entry.Value.ToWindowSnapshot(entry.Key, fromMinute))
                .OrderBy(stat => stat.Source, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
    }

    /// <summary>The current UTC minute as a Unix-epoch minute index — the minute-bucket key.</summary>
    private long CurrentMinute() => _timeProvider.GetUtcNow().ToUnixTimeSeconds() / 60;

    private PerformanceBucket Classify(long elapsedMs)
    {
        if (elapsedMs < _options.FastMaxMs)
        {
            return PerformanceBucket.Fast;
        }

        return elapsedMs > _options.SlowMinMs
            ? PerformanceBucket.Slow
            : PerformanceBucket.Average;
    }
}
