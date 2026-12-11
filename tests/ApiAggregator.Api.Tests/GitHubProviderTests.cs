using System.Net;
using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.GitHub;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace ApiAggregator.Api.Tests;

public sealed class GitHubProviderTests
{
    private const string SampleJson = """
    {
      "total_count": 1,
      "items": [
        {
          "full_name": "octocat/Hello-World",
          "html_url": "https://github.com/octocat/Hello-World",
          "description": "My first repo",
          "language": "C#",
          "stargazers_count": 42,
          "created_at": "2020-01-15T00:00:00Z",
          "score": 1.5,
          "owner": { "login": "octocat" }
        }
      ]
    }
    """;

    private static GitHubProvider CreateProvider(FakeHttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.github.com/") };
        return new GitHubProvider(client, NullLogger<GitHubProvider>.Instance);
    }

    private static ProviderSearchQuery Query(
        string query = "aggregator", string? language = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int pageSize = 10)
        => new() { Query = query, Language = language, From = from, To = to, PageSize = pageSize };

    [Fact]
    public async Task SearchAsync_maps_repo_fields_onto_the_normalized_item()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Json(SampleJson));

        var result = await provider.SearchAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Equal(SourceKeys.Code, result.Source);
        var item = Assert.Single(result.Items);
        Assert.Equal(SourceKeys.Code, item.Source);
        Assert.Equal("octocat/Hello-World", item.Title);
        Assert.Equal("C#", item.Category);
        Assert.Equal(42d, item.Relevance);
        Assert.Equal("https://github.com/octocat/Hello-World", item.Url);
        Assert.Equal(2020, item.Date!.Value.Year);
        Assert.Equal("octocat", item.Extra["owner"]);
        Assert.Equal(42, item.Extra["stars"]);
    }

    [Fact]
    public async Task SearchAsync_builds_query_with_language_and_date_qualifiers()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        await provider.SearchAsync(
            Query(language: "csharp",
                  from: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
                  to: new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero),
                  pageSize: 25),
            CancellationToken.None);

        var uri = Uri.UnescapeDataString(handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("language:csharp", uri);
        Assert.Contains("created:>=2020-01-01", uri);
        Assert.Contains("created:<=2021-01-01", uri);
        Assert.Contains("per_page=25", uri);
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
