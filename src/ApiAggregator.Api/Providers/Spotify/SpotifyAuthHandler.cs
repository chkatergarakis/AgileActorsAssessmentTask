using System.Net.Http.Headers;

namespace ApiAggregator.Api.Providers.Spotify;

/// <summary>
/// Delegating handler on the Spotify search client that attaches a bearer token (from
/// <see cref="ISpotifyTokenProvider"/>) to every outbound request. Kept as a handler rather than
/// inline in <see cref="SpotifyProvider"/> so that a resilience retry re-attaches the (cached)
/// token automatically and the provider stays credential-agnostic. If the token cannot be
/// obtained the exception propagates up into the provider's try/catch, degrading only the music
/// source to <c>Error</c> (never failing the whole request).
/// </summary>
public sealed class SpotifyAuthHandler : DelegatingHandler
{
    private readonly ISpotifyTokenProvider _tokenProvider;

    public SpotifyAuthHandler(ISpotifyTokenProvider tokenProvider) => _tokenProvider = tokenProvider;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await _tokenProvider.GetAccessTokenAsync(cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, cancellationToken);
    }
}
