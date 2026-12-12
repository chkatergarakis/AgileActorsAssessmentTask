using System.Net.Http.Headers;
using ApiAggregator.Api.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Boots the real app for integration tests while supplying the required provider credentials and
/// JWT secrets that are intentionally absent from the committed <c>appsettings.json</c> (secrets live
/// in user-secrets / environment variables). Without these, the fail-fast options validation
/// (<c>ValidateOnStart</c>) would abort host startup. Add further required secrets here as new
/// providers land.
/// </summary>
public sealed class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    // The factory fully owns the JWT config used by integration tests (overriding appsettings), so
    // tests can mint matching tokens — see CreateAuthenticatedClient / the expired/forged-token tests.
    public const string JwtIssuer = "test-issuer";
    public const string JwtAudience = "test-audience";
    public const string JwtSigningKey = "test-signing-key-which-is-at-least-32-bytes-long";
    public const string TestUsername = "test-user";
    public const string TestPassword = "test-password";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NewsApi:ApiKey"] = "test-news-api-key",
                ["Spotify:ClientId"] = "test-client-id",
                ["Spotify:ClientSecret"] = "test-client-secret",
                ["OpenWeatherMap:ApiKey"] = "test-owm-api-key",
                ["Jwt:Issuer"] = JwtIssuer,
                ["Jwt:Audience"] = JwtAudience,
                ["Jwt:SigningKey"] = JwtSigningKey,
                ["Jwt:Users:0:Username"] = TestUsername,
                ["Jwt:Users:0:Password"] = TestPassword,
            });
        });
    }

    /// <summary>Mints a valid bearer for the configured test user via the real <see cref="ITokenService"/>.</summary>
    public string CreateBearerToken()
    {
        using var scope = Services.CreateScope();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var token = tokenService.Authenticate(TestUsername, TestPassword)
            ?? throw new InvalidOperationException("Test credentials failed to authenticate.");
        return token.AccessToken;
    }

    /// <summary>A client whose default <c>Authorization</c> header carries a valid bearer token.</summary>
    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", CreateBearerToken());
        return client;
    }
}
