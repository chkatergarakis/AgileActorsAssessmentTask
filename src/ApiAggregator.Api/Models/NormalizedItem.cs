namespace ApiAggregator.Api.Models;

/// <summary>
/// The common shape every provider normalises its results onto, so heterogeneous items
/// (repos, articles, tracks, …) can be merged, filtered and sorted in one list.
/// Source-specific fields that don't fit the common shape go into <see cref="Extra"/>.
/// </summary>
public sealed record NormalizedItem
{
    /// <summary>Originating source key (see <see cref="SourceKeys"/>).</summary>
    public required string Source { get; init; }

    public required string Title { get; init; }

    /// <summary>Optional classifier used by the post-merge <c>category</c> filter.</summary>
    public string? Category { get; init; }

    /// <summary>Item date (publish/created), used by date sorting and date-bound filters.</summary>
    public DateTimeOffset? Date { get; init; }

    /// <summary>Numeric relevance/popularity signal used by relevance sorting.</summary>
    public double Relevance { get; init; }

    public string? Url { get; init; }

    /// <summary>Source-specific extras (author, artist/album, stars, …).</summary>
    public IReadOnlyDictionary<string, object?> Extra { get; init; }
        = new Dictionary<string, object?>();
}
