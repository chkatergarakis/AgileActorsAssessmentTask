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

    public InMemoryStatsStore(IOptions<StatsOptions> options) => _options = options.Value;

    public void Record(string source, long elapsedMs)
    {
        var stat = _stats.GetOrAdd(source, static _ => new ProviderStat());
        stat.Record(elapsedMs, Classify(elapsedMs));
    }

    public StatsSnapshot Snapshot() => new()
    {
        Sources = _stats
            .Select(entry => entry.Value.ToSnapshot(entry.Key))
            .OrderBy(stat => stat.Source, StringComparer.OrdinalIgnoreCase)
            .ToList(),
    };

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
