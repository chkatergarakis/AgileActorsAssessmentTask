namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>Which performance bucket a single call falls into.</summary>
internal enum PerformanceBucket
{
    Fast,
    Average,
    Slow,
}

/// <summary>
/// Mutable, concurrency-safe accumulator for one source. All counters are plain <see cref="long"/>
/// fields mutated only through <see cref="Interlocked"/>, so concurrent <see cref="Record"/> calls
/// from the parallel fan-out cannot lose updates and no lock is needed. <see cref="ToSnapshot"/>
/// takes a lock-free, eventually-consistent read; once writers quiesce it is exact.
/// </summary>
internal sealed class ProviderStat
{
    private long _count;
    private long _totalElapsedMs;
    private long _fast;
    private long _average;
    private long _slow;

    public void Record(long elapsedMs, PerformanceBucket bucket)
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
}
