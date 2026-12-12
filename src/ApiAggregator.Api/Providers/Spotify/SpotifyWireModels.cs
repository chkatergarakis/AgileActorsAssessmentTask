using System.Text.Json.Serialization;

namespace ApiAggregator.Api.Providers.Spotify;

// Wire models mirror Spotify's token + "search" JSON. They are internal to this provider
// (ADR-0004): no other code references them, and they are never serialized back to a client.

internal sealed record SpotifyTokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("token_type")] string? TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

internal sealed record SpotifySearchResponse(
    [property: JsonPropertyName("tracks")] SpotifyTracks? Tracks);

internal sealed record SpotifyTracks(
    [property: JsonPropertyName("items")] IReadOnlyList<SpotifyTrack>? Items);

internal sealed record SpotifyTrack(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("popularity")] int Popularity,
    [property: JsonPropertyName("duration_ms")] int DurationMs,
    [property: JsonPropertyName("preview_url")] string? PreviewUrl,
    [property: JsonPropertyName("external_urls")] SpotifyExternalUrls? ExternalUrls,
    [property: JsonPropertyName("artists")] IReadOnlyList<SpotifyArtist>? Artists,
    [property: JsonPropertyName("album")] SpotifyAlbum? Album);

internal sealed record SpotifyExternalUrls(
    [property: JsonPropertyName("spotify")] string? Spotify);

internal sealed record SpotifyArtist(
    [property: JsonPropertyName("name")] string? Name);

internal sealed record SpotifyAlbum(
    [property: JsonPropertyName("name")] string? Name);
