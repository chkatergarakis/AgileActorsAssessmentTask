using System.Net;
using System.Text;
using ApiAggregator.Api.Providers.Spotify;
using ApiAggregator.Api.Tests.TestHelpers;

namespace ApiAggregator.Api.Tests.Spotify;

public sealed class SpotifyTokenProviderTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static FakeHttpMessageHandler TokenHandler(int expiresIn = 3600)
    {
        var fetches = 0;
        return new FakeHttpMessageHandler(_ =>
        {
            var n = Interlocked.Increment(ref fetches);
            var body = $$"""{"access_token":"tok-{{n}}","token_type":"Bearer","expires_in":{{expiresIn}}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        });
    }

    private static SpotifyTokenProvider CreateProvider(FakeHttpMessageHandler handler, FakeTimeProvider time)
        => new(new StubHttpClientFactory(handler), time);

    [Fact]
    public async Task Fetches_token_once_and_reuses_it_within_expiry()
    {
        var handler = TokenHandler(expiresIn: 3600);
        var provider = CreateProvider(handler, new FakeTimeProvider(Start));

        var first = await provider.GetAccessTokenAsync(CancellationToken.None);
        var second = await provider.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal("tok-1", first);
        Assert.Equal("tok-1", second);
        Assert.Equal(1, handler.CallCount);  // the second call was served from the cached token
    }

    [Fact]
    public async Task Refetches_token_after_it_expires()
    {
        var handler = TokenHandler(expiresIn: 3600);
        var time = new FakeTimeProvider(Start);
        var provider = CreateProvider(handler, time);

        var first = await provider.GetAccessTokenAsync(CancellationToken.None);
        // Past expiry minus the 30s refresh margin (3600 - 30 = 3570s fresh).
        time.Advance(TimeSpan.FromSeconds(3571));
        var second = await provider.GetAccessTokenAsync(CancellationToken.None);

        Assert.Equal("tok-1", first);
        Assert.Equal("tok-2", second);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Concurrent_cold_calls_fetch_the_token_only_once()
    {
        var handler = TokenHandler(expiresIn: 3600);
        var provider = CreateProvider(handler, new FakeTimeProvider(Start));

        var tasks = Enumerable.Range(0, 50)
            .Select(_ => provider.GetAccessTokenAsync(CancellationToken.None));
        var results = await Task.WhenAll(tasks);

        Assert.All(results, token => Assert.Equal("tok-1", token));
        Assert.Equal(1, handler.CallCount);  // SemaphoreSlim guard → single fetch, no stampede
    }

    [Fact]
    public async Task Propagates_failure_when_token_endpoint_errors()
    {
        var handler = FakeHttpMessageHandler.Status(HttpStatusCode.Unauthorized);
        var provider = CreateProvider(handler, new FakeTimeProvider(Start));

        await Assert.ThrowsAsync<HttpRequestException>(
            () => provider.GetAccessTokenAsync(CancellationToken.None));
    }

    /// <summary>Returns the same fake-handler-backed client for any name, with the accounts base address.</summary>
    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public StubHttpClientFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) =>
            new(_handler, disposeHandler: false) { BaseAddress = new Uri("https://accounts.spotify.com/") };
    }
}
