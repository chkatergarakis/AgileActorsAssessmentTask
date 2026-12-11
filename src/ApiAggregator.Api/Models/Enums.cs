namespace ApiAggregator.Api.Models;

/// <summary>Outcome of a single provider call, surfaced per source in the response.</summary>
public enum SourceStatus
{
    /// <summary>The provider returned data normally.</summary>
    Ok,

    /// <summary>The provider failed but a degraded/cached result was served (used from Plan 02).</summary>
    Fallback,

    /// <summary>The provider failed and contributed no items; the overall request still succeeds.</summary>
    Error,
}

/// <summary>Field the merged result list is sorted by.</summary>
public enum SortBy
{
    Relevance,
    Date,
    Title,
}

/// <summary>Sort direction applied to the merged result list.</summary>
public enum SortOrder
{
    Asc,
    Desc,
}

/// <summary>
/// Canonical source keys used in the <c>source</c> field of a normalised item and as the
/// keys of the per-source status block. String keys (not an enum) keep adding a provider a
/// single-file change — no central enum to edit (the "easy to add an API" requirement).
/// </summary>
public static class SourceKeys
{
    public const string Code = "code";       // GitHub
    public const string News = "news";       // NewsAPI
    public const string Music = "music";     // Spotify
    public const string Weather = "weather"; // OpenWeatherMap
}
