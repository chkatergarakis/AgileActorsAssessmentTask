using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ApiAggregator.Api.Domain;

namespace ApiAggregator.Api.Providers.NewsApi;

/// <summary>
/// The <c>news</c> section of the location dashboard: fetches local headlines from NewsAPI's
/// <c>/v2/everything</c> (keyed on the place) and normalises each article onto <see cref="Headline"/>.
/// The NewsAPI sibling of <see cref="NewsApiProvider"/> (search) — it reuses the same wire models
/// (ADR-0004) but implements the location seam (ADR-0009). Uses its own typed <see cref="HttpClient"/>
/// (base address and the <c>X-Api-Key</c> header configured where the client is registered, so the
/// key never appears in a logged URL). Never throws: any failure becomes a
/// <see cref="SourceStatus.Error"/> result so one section cannot fail the whole dashboard.
/// </summary>
public sealed class NewsApiLocationProvider : ILocationProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly ILogger<NewsApiLocationProvider> _logger;

    public NewsApiLocationProvider(HttpClient client, ILogger<NewsApiLocationProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public string Section => SourceKeys.News;

    public async Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var url = BuildUrl(query);

            using var response = await _client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content
                .ReadFromJsonAsync<NewsApiSearchResponse>(JsonOptions, cancellationToken);
            stopwatch.Stop();

            // pageSize already caps server-side; Take is a defensive client-side guarantee.
            var headlines = (payload?.Articles ?? [])
                .Take(query.MaxHeadlines)
                .Select(Map)
                .ToList();

            return LocationSectionResult.Ok(Section, new NewsHeadlines { Items = headlines }, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "NewsAPI location provider failed for '{Location}'", Describe(query));
            return LocationSectionResult.Failed(Section, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    // Headlines are searched by place name: "city[ country]". Coordinates-only requests have no
    // place term for NewsAPI; q is then empty and the section simply degrades to error (weather still
    // returns) — NewsAPI has no geo search. pageSize = MaxHeadlines; language maps from lang.
    private static string BuildUrl(ProviderLocationQuery query)
    {
        var term = string.IsNullOrWhiteSpace(query.Country)
            ? query.City ?? string.Empty
            : $"{query.City} {query.Country}";

        var parts = new List<string>
        {
            $"q={Uri.EscapeDataString(term)}",
            $"pageSize={query.MaxHeadlines}",
        };

        if (!string.IsNullOrWhiteSpace(query.Lang))
        {
            parts.Add($"language={Uri.EscapeDataString(query.Lang)}");
        }

        return $"v2/everything?{string.Join('&', parts)}";
    }

    private static Headline Map(NewsApiArticle article) => new()
    {
        Title = article.Title ?? string.Empty,
        Url = article.Url,
        PublishedAt = article.PublishedAt,
        Source = article.Source?.Name,
    };

    private static string Describe(ProviderLocationQuery query) =>
        !string.IsNullOrWhiteSpace(query.City) ? query.City : $"{query.Lat},{query.Lon}";
}
