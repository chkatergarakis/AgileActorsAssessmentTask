namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>
/// Point-in-time view comparing each source's recent-window average response time against its
/// all-time average. Produced by <see cref="IStatsStore.WindowSnapshot"/> and consumed only by the
/// anomaly monitor (ADR-0011); it is deliberately separate from <see cref="StatsSnapshot"/> so the
/// <c>GET /api/stats</c> response shape is unaffected.
/// </summary>
public sealed record WindowStatsSnapshot
{
    public required IReadOnlyList<SourceWindowStats> Sources { get; init; }
}

/// <summary>Recent-window vs. overall averages for one source.</summary>
public sealed record SourceWindowStats
{
    public required string Source { get; init; }

    /// <summary>Number of calls recorded inside the window.</summary>
    public required long RecentRequests { get; init; }

    /// <summary>Average response time (ms) of the calls inside the window; 0 when there were none.</summary>
    public required double RecentAverageMs { get; init; }

    /// <summary>Average response time (ms) of all calls ever recorded for the source; 0 when there were none.</summary>
    public required double OverallAverageMs { get; init; }
}
