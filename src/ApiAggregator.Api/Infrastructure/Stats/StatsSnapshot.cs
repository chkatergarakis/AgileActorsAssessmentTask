namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>Immutable, point-in-time view of the stats store returned by <see cref="IStatsStore.Snapshot"/>.</summary>
public sealed record StatsSnapshot
{
    public required IReadOnlyList<SourceStats> Sources { get; init; }
}

/// <summary>Recorded stats for one source, with the three performance-bucket counts.</summary>
public sealed record SourceStats
{
    public required string Source { get; init; }

    public required long TotalRequests { get; init; }

    public required double AverageResponseMs { get; init; }

    /// <summary>Calls faster than <c>FastMaxMs</c>.</summary>
    public required long Fast { get; init; }

    /// <summary>Calls between <c>FastMaxMs</c> and <c>SlowMinMs</c> (inclusive).</summary>
    public required long Average { get; init; }

    /// <summary>Calls slower than <c>SlowMinMs</c>.</summary>
    public required long Slow { get; init; }
}
