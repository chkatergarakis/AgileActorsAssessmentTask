using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ApiAggregator.Api.Models;

namespace ApiAggregator.Api.Providers.GitHub;

/// <summary>
/// Searches public GitHub repositories and normalises each repo onto <see cref="NormalizedItem"/>.
/// Uses a typed <see cref="HttpClient"/> (base address, User-Agent and optional token are
/// configured where the client is registered). Never throws: any failure becomes a
/// <see cref="SourceStatus.Error"/> result so the parallel fan-out stays resilient.
/// </summary>
public sealed class GitHubProvider : ISourceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly ILogger<GitHubProvider> _logger;

    public GitHubProvider(HttpClient client, ILogger<GitHubProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public string Source => SourceKeys.Code;

    public async Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var q = BuildQualifiedQuery(query);
            var url = $"search/repositories?q={Uri.EscapeDataString(q)}&per_page={query.PageSize}";

            using var response = await _client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content
                .ReadFromJsonAsync<GitHubSearchResponse>(JsonOptions, cancellationToken);
            stopwatch.Stop();

            var items = (payload?.Items ?? []).Select(Map).ToList();
            return ProviderResult.Ok(Source, items, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "GitHub provider failed for query '{Query}'", query.Query);
            return ProviderResult.Failed(Source, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    /// <summary>Builds the GitHub <c>q</c> string from the normalised query + supported qualifiers.</summary>
    private static string BuildQualifiedQuery(ProviderSearchQuery query)
    {
        var parts = new List<string> { query.Query };

        if (!string.IsNullOrWhiteSpace(query.Language))
        {
            parts.Add($"language:{query.Language}");
        }

        if (query.From is { } from)
        {
            parts.Add($"created:>={from:yyyy-MM-dd}");
        }

        if (query.To is { } to)
        {
            parts.Add($"created:<={to:yyyy-MM-dd}");
        }

        return string.Join(' ', parts);
    }

    private static NormalizedItem Map(GitHubRepo repo) => new()
    {
        Source = SourceKeys.Code,
        Title = repo.FullName,
        Category = repo.Language,
        Date = repo.CreatedAt,
        Relevance = repo.StargazersCount,
        Url = repo.HtmlUrl,
        Extra = new Dictionary<string, object?>
        {
            ["stars"] = repo.StargazersCount,
            ["owner"] = repo.Owner?.Login,
            ["description"] = repo.Description,
            ["score"] = repo.Score,
        },
    };
}
