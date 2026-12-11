using System.Text.Json.Serialization;

namespace ApiAggregator.Api.Providers.GitHub;

// Wire models mirror GitHub's "search repositories" JSON. They are internal to this provider
// (ADR-0004): no other code references them, and they are never serialized back to a client.

internal sealed record GitHubSearchResponse(
    [property: JsonPropertyName("total_count")] int TotalCount,
    [property: JsonPropertyName("items")] IReadOnlyList<GitHubRepo>? Items);

internal sealed record GitHubRepo(
    [property: JsonPropertyName("full_name")] string FullName,
    [property: JsonPropertyName("html_url")] string? HtmlUrl,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("language")] string? Language,
    [property: JsonPropertyName("stargazers_count")] int StargazersCount,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("score")] double Score,
    [property: JsonPropertyName("owner")] GitHubOwner? Owner);

internal sealed record GitHubOwner(
    [property: JsonPropertyName("login")] string? Login);
