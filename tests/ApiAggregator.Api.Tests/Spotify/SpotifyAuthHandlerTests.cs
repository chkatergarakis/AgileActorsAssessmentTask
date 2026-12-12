using ApiAggregator.Api.Providers.Spotify;
using ApiAggregator.Api.Tests.TestHelpers;

namespace ApiAggregator.Api.Tests.Spotify;

public sealed class SpotifyAuthHandlerTests
{
    [Fact]
    public async Task Attaches_bearer_token_to_the_outgoing_request()
    {
        var inner = FakeHttpMessageHandler.Json("{}");
        using var handler = new SpotifyAuthHandler(new StubTokenProvider("abc123")) { InnerHandler = inner };
        using var invoker = new HttpMessageInvoker(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/search?q=x&type=track");

        await invoker.SendAsync(request, CancellationToken.None);

        var auth = inner.LastRequest!.Headers.Authorization;
        Assert.NotNull(auth);
        Assert.Equal("Bearer", auth!.Scheme);
        Assert.Equal("abc123", auth.Parameter);
    }

    [Fact]
    public async Task Propagates_token_failure_so_the_provider_can_degrade()
    {
        var inner = FakeHttpMessageHandler.Json("{}");
        using var handler = new SpotifyAuthHandler(new FailingTokenProvider()) { InnerHandler = inner };
        using var invoker = new HttpMessageInvoker(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/search");

        await Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(request, CancellationToken.None));
    }

    private sealed class StubTokenProvider : ISpotifyTokenProvider
    {
        private readonly string _token;

        public StubTokenProvider(string token) => _token = token;

        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult(_token);
    }

    private sealed class FailingTokenProvider : ISpotifyTokenProvider
    {
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) =>
            Task.FromException<string>(new HttpRequestException("token endpoint unavailable"));
    }
}
