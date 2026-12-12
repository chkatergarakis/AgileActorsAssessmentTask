using ApiAggregator.Api.Domain;

namespace ApiAggregator.Api.Features.Search;

/// <summary>Response envelope for the unified keyword search (merged, cross-source list).</summary>
public sealed record SearchResponse
{
    public required string Query { get; init; }

    public DateTimeOffset GeneratedAt { get; init; }

    /// <summary>Per-source outcome, keyed by source key (<c>news</c>/<c>music</c>/<c>code</c>).</summary>
    public required IReadOnlyDictionary<string, SourceSummary> Sources { get; init; }

    /// <summary>Total merged items matching the filters, before paging.</summary>
    public int TotalCount { get; init; }

    public required IReadOnlyList<NormalizedItem> Items { get; init; }
}

/// <summary>Per-source status block inside <see cref="SearchResponse.Sources"/>.</summary>
public sealed record SourceSummary
{
    /// <summary>One of <c>ok</c> | <c>fallback</c> | <c>error</c>.</summary>
    public required string Status { get; init; }

    public int Count { get; init; }

    public long ElapsedMs { get; init; }

    /// <summary>
    /// When <see cref="Status"/> is <c>fallback</c>, the time the served (stale) data was originally
    /// fetched, so a consumer can judge its age. Omitted otherwise.
    /// </summary>
    public DateTimeOffset? StaleAsOf { get; init; }
}
