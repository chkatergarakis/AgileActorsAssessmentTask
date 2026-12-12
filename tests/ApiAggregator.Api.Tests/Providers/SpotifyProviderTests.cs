using System.Net;
using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.Spotify;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiAggregator.Api.Tests.Providers;

public sealed class SpotifyProviderTests
{
    private const string SampleJson = """
    {
      "tracks": {
        "items": [
          {
            "name": "Aggregator Anthem",
            "popularity": 73,
            "duration_ms": 210000,
            "preview_url": "https://p.scdn.co/mp3/abc",
            "external_urls": { "spotify": "https://open.spotify.com/track/1" },
            "artists": [ { "name": "The Fans" }, { "name": "DJ Merge" } ],
            "album": { "name": "Parallel Calls" }
          }
        ]
      }
    }
    """;

    private static SpotifyProvider CreateProvider(FakeHttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.spotify.com/") };
        return new SpotifyProvider(client, NullLogger<SpotifyProvider>.Instance);
    }

    private static ProviderSearchQuery Query(string query = "aggregator", int pageSize = 10)
        => new() { Query = query, PageSize = pageSize };

    [Fact]
    public async Task SearchAsync_maps_track_fields_onto_the_normalized_item()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Json(SampleJson));

        var result = await provider.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Equal(SourceKeys.Music, result.Source);
        var item = Assert.Single(result.Items);
        Assert.Equal(SourceKeys.Music, item.Source);
        Assert.Equal("Aggregator Anthem", item.Title);
        Assert.Equal(73d, item.Relevance);
        Assert.Null(item.Date);
        Assert.Null(item.Category);
        Assert.Equal("https://open.spotify.com/track/1", item.Url);
        Assert.Equal("The Fans, DJ Merge", item.Extra["artists"]);
        Assert.Equal("Parallel Calls", item.Extra["album"]);
        Assert.Equal(210000, item.Extra["durationMs"]);
    }

    [Fact]
    public async Task SearchAsync_builds_track_search_url_with_query_and_limit()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        await provider.SearchAsync(Query(query: "api aggregator", pageSize: 25), CancellationToken.None);

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("v1/search", uri);
        Assert.Contains("q=api aggregator", uri);  // RequestUri.ToString() decodes the escaped space
        Assert.Contains("type=track", uri);
        Assert.Contains("limit=25", uri);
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
