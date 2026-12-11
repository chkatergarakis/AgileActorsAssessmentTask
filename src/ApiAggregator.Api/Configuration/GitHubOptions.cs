namespace ApiAggregator.Api.Configuration;

/// <summary>
/// GitHub provider settings. GitHub's public search works unauthenticated, so none of these
/// are secrets that must be present — <see cref="Token"/> is an optional personal-access
/// token that only raises the rate limit. (This is why GitHub has no fail-fast config
/// validation, unlike providers that require a key.)
/// </summary>
public sealed class GitHubOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Base address of the GitHub REST API.</summary>
    public string BaseUrl { get; set; } = "https://api.github.com";

    /// <summary>Optional personal-access token; raises the unauthenticated rate limit when set.</summary>
    public string? Token { get; set; }

    /// <summary>Default page size when the request doesn't specify one.</summary>
    public int DefaultPageSize { get; set; } = 10;
}
