using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Features.Auth;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Features;

/// <summary>
/// End-to-end JWT behaviour: boots the real app and exercises token issuance plus the
/// authenticated/anonymous boundary across the four endpoints (ADR-0010, traceability row 12).
/// </summary>
public sealed class AuthEndpointTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public AuthEndpointTests(TestWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task Token_endpoint_issues_a_jwt_for_valid_credentials()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/token", new
        {
            username = TestWebApplicationFactory.TestUsername,
            password = TestWebApplicationFactory.TestPassword,
        });

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<TokenResponse>();
        Assert.NotNull(body);
        Assert.Equal("Bearer", body!.TokenType);
        Assert.False(string.IsNullOrWhiteSpace(body.AccessToken));
    }

    [Fact]
    public async Task Bad_credentials_return_401_without_revealing_which_field_was_wrong()
    {
        var client = _factory.CreateClient();

        var unknownUser = await client.PostAsJsonAsync("/api/auth/token", new
        {
            username = "nobody",
            password = TestWebApplicationFactory.TestPassword,
        });
        var wrongPassword = await client.PostAsJsonAsync("/api/auth/token", new
        {
            username = TestWebApplicationFactory.TestUsername,
            password = "wrong-password",
        });

        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        // Identical generic body for both cases — no leak of which field was wrong.
        Assert.Equal(
            await unknownUser.Content.ReadAsStringAsync(),
            await wrongPassword.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/aggregate/search?query=x")]
    [InlineData("/api/aggregate/location?city=Athens")]
    [InlineData("/api/stats")]
    public async Task Protected_endpoints_return_401_without_a_token(string url)
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Protected_endpoint_returns_200_with_a_valid_token()
    {
        var client = _factory.CreateAuthenticatedClient();

        var response = await client.GetAsync("/api/stats");

        response.EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    public async Task Public_endpoints_are_reachable_without_a_token(string url)
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync(url);

        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Expired_token_is_rejected_with_401()
    {
        // Valid signature (same key), but issued 2h ago with a 60s lifetime → long expired.
        var expired = MintToken(
            TestWebApplicationFactory.JwtSigningKey,
            issuedAt: DateTimeOffset.UtcNow.AddHours(-2),
            lifetimeSeconds: 60);

        var response = await GetStatsWith(expired);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_a_different_key_is_rejected_with_401()
    {
        var forged = MintToken(
            "a-totally-different-signing-key-also-32-bytes",
            issuedAt: DateTimeOffset.UtcNow,
            lifetimeSeconds: 3600);

        var response = await GetStatsWith(forged);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<HttpResponseMessage> GetStatsWith(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/api/stats");
    }

    // Reuses the production TokenService with bespoke key/time so the test exercises the real token
    // shape rather than a hand-rolled JWT. Issuer/audience match the factory's configured values.
    private static string MintToken(string signingKey, DateTimeOffset issuedAt, int lifetimeSeconds)
    {
        var options = Options.Create(new JwtOptions
        {
            Issuer = TestWebApplicationFactory.JwtIssuer,
            Audience = TestWebApplicationFactory.JwtAudience,
            SigningKey = signingKey,
            AccessTokenLifetimeSeconds = lifetimeSeconds,
            Users = [new JwtUser { Username = "u", Password = "p" }],
        });
        var service = new TokenService(options, new FakeTimeProvider(issuedAt));
        return service.Authenticate("u", "p")!.AccessToken;
    }
}
