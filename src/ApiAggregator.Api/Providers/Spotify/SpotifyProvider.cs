using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using ApiAggregator.Api.Models;

namespace ApiAggregator.Api.Providers.Spotify;

/// <summary>
/// Searches Spotify tracks (<c>/v1/search?type=track</c>) and normalises each track onto
/// <see cref="NormalizedItem"/>. Uses a typed <see cref="HttpClient"/> whose bearer token is
/// attached by <see cref="SpotifyAuthHandler"/>, so this class stays credential-agnostic. Never
/// throws: a token or search failure becomes a <see cref="SourceStatus.Error"/> result (degrading
/// only the music source), so the parallel fan-out stays resilient.
/// </summary>
public sealed class SpotifyProvider : ISourceProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly ILogger<SpotifyProvider> _logger;

    public SpotifyProvider(HttpClient client, ILogger<SpotifyProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public string Source => SourceKeys.Music;

    public async Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var url = $"v1/search?q={Uri.EscapeDataString(query.Query)}&type=track&limit={query.PageSize}";

            using var response = await _client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content
                .ReadFromJsonAsync<SpotifySearchResponse>(JsonOptions, cancellationToken);
            stopwatch.Stop();

            var items = (payload?.Tracks?.Items ?? []).Select(Map).ToList();
            return ProviderResult.Ok(Source, items, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "Spotify provider failed for query '{Query}'", query.Query);
            return ProviderResult.Failed(Source, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    // Spotify tracks have no reliable item date for cross-source date sorting (album.release_date
    // has mixed precision), so Date stays null; Relevance is the track popularity (0–100), the one
    // numeric signal Spotify exposes. Tracks carry no cross-source category, so Category is null.
    private static NormalizedItem Map(SpotifyTrack track) => new()
    {
        Source = SourceKeys.Music,
        Title = track.Name ?? string.Empty,
        Category = null,
        Date = null,
        Relevance = track.Popularity,
        Url = track.ExternalUrls?.Spotify,
        Extra = new Dictionary<string, object?>
        {
            ["artists"] = track.Artists is { Count: > 0 } artists
                ? string.Join(", ", artists.Select(a => a.Name).Where(name => !string.IsNullOrEmpty(name)))
                : null,
            ["album"] = track.Album?.Name,
            ["durationMs"] = track.DurationMs,
            ["previewUrl"] = track.PreviewUrl,
        },
    };
}
