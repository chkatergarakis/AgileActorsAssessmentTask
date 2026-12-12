using System.Collections.Concurrent;

namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>Which performance bucket a single call falls into.</summary>
internal enum PerformanceBucket
{
    Fast,
    Average,
    Slow,
}

/// <summary>
/// Mutable, concurrency-safe accumulator for one source. The cumulative counters are plain
/// <see cref="long"/> fields mutated only through <see cref="Interlocked"/>, and the rolling window
/// is a <see cref="ConcurrentDictionary{TKey,TValue}"/> of per-minute <see cref="MinuteBucket"/>s
/// (keyed by minute epoch) whose counters are likewise <see cref="Interlocked"/>-only — so concurrent
/// <see cref="Record"/> calls from the parallel fan-out cannot lose updates and no lock is needed
/// (ADR-0011). <see cref="ToSnapshot"/>/<see cref="ToWindowSnapshot"/> take lock-free,
/// eventually-consistent reads; once writers quiesce they are exact.
/// </summary>
internal sealed class ProviderStat
{
    /// <summary>
    /// Write-side memory backstop: minute buckets older than this many minutes are evicted on
    /// <see cref="Record"/>. It only bounds memory when nobody is reading the window — it never
    /// changes a computed average, so it is not a config fallback (ADR-0011). The window read prunes
    /// to the (shorter) requested window anyway.
    /// </summary>
    private const long RetentionMinutes = 60;

    private long _count;
    private long _totalElapsedMs;
    private long _fast;
    private long _average;
    private long _slow;

    private readonly ConcurrentDictionary<long, MinuteBucket> _minuteBuckets = new();

    public void Record(long elapsedMs, PerformanceBucket bucket, long minute)
    {
        Interlocked.Increment(ref _count);
        Interlocked.Add(ref _totalElapsedMs, elapsedMs);

        switch (bucket)
        {
            case PerformanceBucket.Fast:
                Interlocked.Increment(ref _fast);
                break;
            case PerformanceBucket.Average:
                Interlocked.Increment(ref _average);
                break;
            case PerformanceBucket.Slow:
                Interlocked.Increment(ref _slow);
                break;
        }

        // Same lock-free pattern as the store's source dictionary: GetOrAdd handles concurrent
        // creation of a minute's bucket, the bucket's own Interlocked adds handle the rest.
        _minuteBuckets.GetOrAdd(minute, static _ => new MinuteBucket()).Record(elapsedMs);
        PruneOlderThan(minute - RetentionMinutes);
    }

    public SourceStats ToSnapshot(string source)
    {
        var count = Volatile.Read(ref _count);
        var totalElapsedMs = Volatile.Read(ref _totalElapsedMs);

        return new SourceStats
        {
            Source = source,
            TotalRequests = count,
            AverageResponseMs = count == 0 ? 0 : (double)totalElapsedMs / count,
            Fast = Volatile.Read(ref _fast),
            Average = Volatile.Read(ref _average),
            Slow = Volatile.Read(ref _slow),
        };
    }

    /// <summary>
    /// Compares the recent-window averages (summed over the minute buckets at or after
    /// <paramref name="fromMinuteInclusive"/>) against the all-time average. Buckets older than the
    /// window are pruned as a side effect of the read, so memory tracks the window.
    /// </summary>
    public SourceWindowStats ToWindowSnapshot(string source, long fromMinuteInclusive)
    {
        var overallCount = Volatile.Read(ref _count);
        var overallTotal = Volatile.Read(ref _totalElapsedMs);

        long recentCount = 0;
        long recentTotal = 0;
        foreach (var entry in _minuteBuckets)
        {
            if (entry.Key >= fromMinuteInclusive)
            {
                var (count, totalMs) = entry.Value.Read();
                recentCount += count;
                recentTotal += totalMs;
            }
            else
            {
                _minuteBuckets.TryRemove(entry.Key, out _);
            }
        }

        return new SourceWindowStats
        {
            Source = source,
            RecentRequests = recentCount,
            RecentAverageMs = recentCount == 0 ? 0 : (double)recentTotal / recentCount,
            OverallAverageMs = overallCount == 0 ? 0 : (double)overallTotal / overallCount,
        };
    }

    private void PruneOlderThan(long cutoffExclusive)
    {
        foreach (var key in _minuteBuckets.Keys)
        {
            if (key < cutoffExclusive)
            {
                _minuteBuckets.TryRemove(key, out _);
            }
        }
    }
}

/// <summary>
/// Concurrency-safe accumulator for the calls recorded in a single clock-minute. Both counters are
/// mutated only through <see cref="Interlocked"/>, so it is safe under the parallel fan-out without a
/// lock; <see cref="Read"/> is a lock-free, eventually-consistent snapshot (ADR-0011).
/// </summary>
internal sealed class MinuteBucket
{
    private long _count;
    private long _totalMs;

    public void Record(long elapsedMs)
    {
        Interlocked.Increment(ref _count);
        Interlocked.Add(ref _totalMs, elapsedMs);
    }

    public (long Count, long TotalMs) Read() =>
        (Volatile.Read(ref _count), Volatile.Read(ref _totalMs));
}
