using ApiAggregator.Api.Models;

namespace ApiAggregator.Api.Features.Search;

/// <summary>
/// Query parameters for <c>GET /api/aggregate/search</c>, bound from the query string.
/// </summary>
public sealed class SearchRequest
{
    /// <summary>Search term fanned out to every selected source. Required.</summary>
    public string Query { get; set; } = string.Empty;

    /// <summary>CSV subset of source keys (e.g. <c>news,music,code</c>); empty = all available.</summary>
    public string? Sources { get; set; }

    public SortBy SortBy { get; set; } = SortBy.Relevance;

    public SortOrder Order { get; set; } = SortOrder.Desc;

    /// <summary>Lower date bound (maps to NewsAPI <c>from</c> / GitHub <c>created:&gt;=</c>).</summary>
    public DateTimeOffset? From { get; set; }

    /// <summary>Upper date bound (maps to NewsAPI <c>to</c> / GitHub <c>created:&lt;=</c>).</summary>
    public DateTimeOffset? To { get; set; }

    /// <summary>Repo language filter (code source only).</summary>
    public string? Language { get; set; }

    /// <summary>Post-merge filter on the normalised <c>category</c> field.</summary>
    public string? Category { get; set; }

    public int Page { get; set; } = 1;

    /// <summary>Max items per source before merge, and the merged page size.</summary>
    public int PageSize { get; set; } = 10;
}
