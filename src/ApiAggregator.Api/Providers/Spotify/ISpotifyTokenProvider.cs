namespace ApiAggregator.Api.Providers.Spotify;

/// <summary>
/// Supplies a valid Spotify bearer access token for outbound Web API calls, obtained via the OAuth
/// client-credentials flow and cached until shortly before it expires. Implementations must be
/// concurrency-safe: a burst of parallel calls on a cold or expired token triggers a single token
/// request, not one per caller.
/// </summary>
public interface ISpotifyTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);
}
