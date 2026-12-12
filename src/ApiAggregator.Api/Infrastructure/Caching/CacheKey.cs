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

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToLowerInvariant();
}
