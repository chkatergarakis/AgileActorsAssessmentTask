using System.Globalization;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Infrastructure.Caching;

/// <summary>
/// Builds the stable cache key for one provider call. The key is the source plus the normalised
/// query parts a provider actually varies on (query text, language, date bounds, page size), so
/// identical searches share an entry while any meaningful difference gets its own. Query text and
/// language are trimmed and lower-cased so trivial casing/whitespace differences still hit.
/// </summary>
public static class CacheKey
{
    public static string For(string source, ProviderSearchQuery query) =>
        string.Join('|',
            source,
            Normalize(query.Query),
            Normalize(query.Language),
            query.From?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            query.To?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            query.PageSize.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Builds the stable cache key for one location-section call. Carries the normalised location
    /// parts a provider varies on (city/coords/country/units/lang/maxHeadlines). The <c>loc</c>
    /// prefix guarantees a location entry never collides with a search entry for the same source
    /// (e.g. a <c>news</c> search vs. a <c>news</c> location lookup) — see ADR-0009.
    /// </summary>
    public static string For(string section, ProviderLocationQuery query) =>
        string.Join('|',
            "loc",
            section,
            Normalize(query.City),
            query.Lat?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            query.Lon?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Normalize(query.Country),
            Normalize(query.Units),
            Normalize(query.Lang),
            query.MaxHeadlines.ToString(CultureInfo.InvariantCulture));

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();
}
