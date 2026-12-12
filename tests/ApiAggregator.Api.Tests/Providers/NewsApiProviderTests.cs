using System.Net;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.NewsApi;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiAggregator.Api.Tests.Providers;

public sealed class NewsApiProviderTests
{
    private const string SampleJson = """
    {
      "status": "ok",
      "totalResults": 2,
      "articles": [
        {
          "source": { "id": "wired", "name": "Wired" },
          "author": "Jane Doe",
          "title": "Aggregators on the rise",
          "description": "A story about API aggregation.",
          "url": "https://wired.com/aggregators",
          "publishedAt": "2024-05-10T08:30:00Z"
        },
        {
          "source": { "id": null, "name": "The Verge" },
          "author": null,
          "title": "Second article",
          "description": "Another story.",
          "url": "https://theverge.com/second",
          "publishedAt": "2024-05-11T09:00:00Z"
        }
      ]
    }
    """;

    private static NewsApiProvider CreateProvider(FakeHttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://newsapi.org/") };
        return new NewsApiProvider(client, NullLogger<NewsApiProvider>.Instance);
    }

    private static ProviderSearchQuery Query(
        string query = "aggregator",
        DateTimeOffset? from = null, DateTimeOffset? to = null, int pageSize = 10)
        => new() { Query = query, From = from, To = to, PageSize = pageSize };

    [Fact]
    public async Task SearchAsync_maps_article_fields_onto_the_normalized_item()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Json(SampleJson));

        var result = await provider.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Equal(SourceKeys.News, result.Source);
        Assert.Equal(2, result.Items.Count);

        var first = result.Items[0];
        Assert.Equal(SourceKeys.News, first.Source);
        Assert.Equal("Aggregators on the rise", first.Title);
        Assert.Equal("Wired", first.Category);
        Assert.Equal(0d, first.Relevance);
        Assert.Equal("https://wired.com/aggregators", first.Url);
        Assert.Equal(2024, first.Date!.Value.Year);
        Assert.Equal("Jane Doe", first.Extra["author"]);
        Assert.Equal("Wired", first.Extra["sourceName"]);
    }

    [Fact]
    public async Task SearchAsync_builds_everything_url_with_query_date_bounds_and_page_size()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        await provider.SearchAsync(
            Query(query: "api aggregator",
                  from: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
                  to: new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero),
                  pageSize: 25),
            CancellationToken.None);

        // RequestUri.ToString() decodes percent-encoding, so the space shows literally here;
        // the on-the-wire value is still escaped (q=api%20aggregator) by BuildUrl.
        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("v2/everything", uri);
        Assert.Contains("q=api aggregator", uri);
        Assert.Contains("from=2024-01-01", uri);
        Assert.Contains("to=2024-06-01", uri);
        Assert.Contains("pageSize=25", uri);
        Assert.DoesNotContain("apiKey", uri);        // key goes in the X-Api-Key header, never the URL
    }

    [Fact]
    public async Task SearchAsync_returns_error_status_on_http_error_without_throwing()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Status(HttpStatusCode.InternalServerError));

        var result = await provider.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Empty(result.Items);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task SearchAsync_returns_error_status_on_transport_exception()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Throws(new HttpRequestException("boom")));

        var result = await provider.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Empty(result.Items);
    }
}
