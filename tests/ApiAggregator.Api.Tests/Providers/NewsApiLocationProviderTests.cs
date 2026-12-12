using System.Net;
using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.NewsApi;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiAggregator.Api.Tests.Providers;

public sealed class NewsApiLocationProviderTests
{
    private const string SampleJson = """
    {
      "status": "ok",
      "totalResults": 3,
      "articles": [
        { "source": { "id": null, "name": "Reuters" }, "author": "A", "title": "First",
          "description": "d", "url": "https://r.com/1", "publishedAt": "2024-05-10T08:30:00Z" },
        { "source": { "id": null, "name": "AP" }, "author": "B", "title": "Second",
          "description": "d", "url": "https://ap.com/2", "publishedAt": "2024-05-11T09:00:00Z" },
        { "source": { "id": null, "name": "BBC" }, "author": "C", "title": "Third",
          "description": "d", "url": "https://bbc.com/3", "publishedAt": "2024-05-12T10:00:00Z" }
      ]
    }
    """;

    private static NewsApiLocationProvider CreateProvider(FakeHttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://newsapi.org/") };
        return new NewsApiLocationProvider(client, NullLogger<NewsApiLocationProvider>.Instance);
    }

    private static ProviderLocationQuery Query(
        string? city = "Athens", string? country = null, string? lang = "en", int maxHeadlines = 5)
        => new() { City = city, Country = country, Lang = lang, MaxHeadlines = maxHeadlines };

    [Fact]
    public async Task GetAsync_maps_articles_onto_headlines()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Json(SampleJson));

        var result = await provider.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Equal(SourceKeys.News, result.Section);

        var news = Assert.IsType<NewsHeadlines>(result.Payload);
        Assert.Equal(3, news.Items.Count);

        var first = news.Items[0];
        Assert.Equal("First", first.Title);
        Assert.Equal("https://r.com/1", first.Url);
        Assert.Equal("Reuters", first.Source);
        Assert.Equal(2024, first.PublishedAt!.Value.Year);
    }

    [Fact]
    public async Task GetAsync_caps_headlines_at_max_and_sends_pagesize_and_language()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        var result = await provider.GetAsync(Query(maxHeadlines: 2, lang: "el"), CancellationToken.None);

        var news = Assert.IsType<NewsHeadlines>(result.Payload);
        Assert.Equal(2, news.Items.Count);  // capped client-side even though payload had 3

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("v2/everything", uri);
        Assert.Contains("q=Athens", uri);
        Assert.Contains("pageSize=2", uri);
        Assert.Contains("language=el", uri);
        Assert.DoesNotContain("apiKey", uri);  // key goes in the X-Api-Key header, never the URL
    }

    [Fact]
    public async Task GetAsync_combines_city_and_country_into_the_search_term()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        await provider.GetAsync(Query(city: "Athens", country: "GR"), CancellationToken.None);

        var uri = Uri.UnescapeDataString(handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("q=Athens GR", uri);
    }

    [Fact]
    public async Task GetAsync_returns_error_status_on_http_error_without_throwing()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Status(HttpStatusCode.InternalServerError));

        var result = await provider.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Null(result.Payload);
        Assert.NotNull(result.Error);
    }
}
