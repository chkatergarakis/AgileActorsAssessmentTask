using System.Net.Http.Json;
using System.Text.Json;

namespace ApiAggregator.Api.Providers.Spotify;

/// <summary>
/// Obtains and caches a Spotify bearer token via the client-credentials flow
/// (<c>POST {AccountsUrl}/api/token</c>). The token is reused until <see cref="RefreshMargin"/>
/// before its <c>expires_in</c> lapses; refresh is guarded by a <see cref="SemaphoreSlim"/> so a
/// parallel fan-out on a cold/expired token causes exactly one token request (no stampede).
/// Registered as a singleton so the cached token is shared across requests; it resolves its
/// HttpClient from <see cref="IHttpClientFactory"/> (the named <see cref="AccountsClientName"/>
/// client) rather than capturing one, so factory handler rotation still works. Expiry is driven by
/// an injected <see cref="TimeProvider"/>, which keeps it deterministically testable. (ADR-0008.)
/// </summary>
public sealed class SpotifyTokenProvider : ISpotifyTokenProvider
{
    /// <summary>Name of the configured HttpClient used for token requests (base address + HTTP Basic).</summary>
    public const string AccountsClientName = "spotify-accounts";

    /// <summary>Refresh slightly before actual expiry to avoid presenting a just-expired token.</summary>
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    private string? _accessToken;
    private DateTimeOffset _expiresAt;

    public SpotifyTokenProvider(IHttpClientFactory httpClientFactory, TimeProvider timeProvider)
    {
        _httpClientFactory = httpClientFactory;
        _timeProvider = timeProvider;
    }

    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (TryGetCached(out var cached))
        {
            return cached;
        }

        await _refreshLock.WaitAsync(cancellationToken);
        try
        {
            // Double-check: another caller may have refreshed the token while we waited on the lock.
            if (TryGetCached(out cached))
            {
                return cached;
            }

            var token = await FetchTokenAsync(cancellationToken);
            _accessToken = token.AccessToken;
            _expiresAt = _timeProvider.GetUtcNow() + TimeSpan.FromSeconds(token.ExpiresIn) - RefreshMargin;
            return _accessToken!;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private bool TryGetCached(out string token)
    {
        if (_accessToken is { } cached && _timeProvider.GetUtcNow() < _expiresAt)
        {
            token = cached;
            return true;
        }

        token = string.Empty;
        return false;
    }

    private async Task<SpotifyTokenResponse> FetchTokenAsync(CancellationToken cancellationToken)
    {
        // The named client supplies the base address and the HTTP Basic (client id/secret) header.
        var client = _httpClientFactory.CreateClient(AccountsClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/token")
        {
            Content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("grant_type", "client_credentials"),
            }),
        };

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<SpotifyTokenResponse>(JsonOptions, cancellationToken);
        if (payload is null || string.IsNullOrEmpty(payload.AccessToken))
        {
            throw new InvalidOperationException("Spotify token response did not contain an access_token.");
        }

        return payload;
    }
}
