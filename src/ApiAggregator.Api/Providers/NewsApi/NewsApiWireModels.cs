using System.Text.Json.Serialization;

namespace ApiAggregator.Api.Providers.NewsApi;

// Wire models mirror NewsAPI's "/v2/everything" JSON. They are internal to this provider
// (ADR-0004): no other code references them, and they are never serialized back to a client.

internal sealed record NewsApiSearchResponse(
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("totalResults")] int TotalResults,
    [property: JsonPropertyName("articles")] IReadOnlyList<NewsApiArticle>? Articles);

internal sealed record NewsApiArticle(
    [property: JsonPropertyName("source")] NewsApiSource? Source,
    [property: JsonPropertyName("author")] string? Author,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("publishedAt")] DateTimeOffset? PublishedAt);

internal sealed record NewsApiSource(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("name")] string? Name);
