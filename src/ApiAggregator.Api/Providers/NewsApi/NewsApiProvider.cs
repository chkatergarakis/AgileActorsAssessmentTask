using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ApiAggregator.Api.Domain;

namespace ApiAggregator.Api.Providers.NewsApi;

/// <summary>
/// Searches NewsAPI's <c>/v2/everything</c> endpoint and normalises each article onto
/// <see cref="NormalizedItem"/>. Uses a typed <see cref="HttpClient"/> (base address and the
/// <c>X-Api-Key</c> header are configured where the client is registered, so the key never
/// appears in a logged request URL). Never throws: any failure becomes a
/// <see cref="SourceStatus.Error"/> result so the parallel fan-out stays resilient.
/// </summary>
public sealed class NewsApiProvider : ISourceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly ILogger<NewsApiProvider> _logger;

    public NewsApiProvider(HttpClient client, ILogger<NewsApiProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public string Source => SourceKeys.News;

    public async Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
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

            var items = (payload?.Articles ?? []).Select(Map).ToList();
            return ProviderResult.Ok(Source, items, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "NewsAPI provider failed for query '{Query}'", query.Query);
            return ProviderResult.Failed(Source, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    /// <summary>Builds the <c>/v2/everything</c> URL from the normalised query (q + date bounds + page size).</summary>
    private static string BuildUrl(ProviderSearchQuery query)
    {
        var parts = new List<string>
        {
            $"q={Uri.EscapeDataString(query.Query)}",
            $"pageSize={query.PageSize}",
        };

        if (query.From is { } from)
        {
            parts.Add($"from={from:yyyy-MM-dd}");
        }

        if (query.To is { } to)
        {
            parts.Add($"to={to:yyyy-MM-dd}");
        }

        return $"v2/everything?{string.Join('&', parts)}";
    }

    // NewsAPI has no numeric relevance score on /everything, so Relevance stays 0 (the merged
    // relevance sort is driven by the providers that do expose a score). Category = the article's
    // source name, giving the cross-source category filter something meaningful for news.
    private static NormalizedItem Map(NewsApiArticle article) => new()
    {
        Source = SourceKeys.News,
        Title = article.Title ?? string.Empty,
        Category = article.Source?.Name,
        Date = article.PublishedAt,
        Relevance = 0d,
        Url = article.Url,
        Extra = new Dictionary<string, object?>
        {
            ["author"] = article.Author,
            ["description"] = article.Description,
            ["sourceName"] = article.Source?.Name,
        },
    };
}
