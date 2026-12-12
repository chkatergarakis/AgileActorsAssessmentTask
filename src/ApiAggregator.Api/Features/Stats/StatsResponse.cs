namespace ApiAggregator.Api.Features.Stats;

/// <summary>Response of <c>GET /api/stats</c>: recorded stats per source.</summary>
public sealed record StatsResponse
{
    public required IReadOnlyList<ProviderStatsDto> Sources { get; init; }
}

/// <summary>Per-source totals, average response time, and performance-bucket breakdown.</summary>
public sealed record ProviderStatsDto
{
    public required string Source { get; init; }

    public required long TotalRequests { get; init; }

    public required double AverageResponseMs { get; init; }

    public required PerformanceBucketsDto Buckets { get; init; }
}

/// <summary>Counts of calls in each performance bucket (<c>fast</c> / <c>average</c> / <c>slow</c>).</summary>
public sealed record PerformanceBucketsDto
{
    public required long Fast { get; init; }

    public required long Average { get; init; }

    public required long Slow { get; init; }
}
