using System.IdentityModel.Tokens.Jwt;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Features.Auth;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Features;

/// <summary>
/// Unit tests for <see cref="TokenService"/> — credential checking and HS256 minting, with the clock
/// injected so <c>iat</c>/<c>exp</c> are deterministic (ADR-0010, traceability row 12).
/// </summary>
public sealed class TokenServiceTests
{
    private const string Username = "alice";
    private const string Password = "s3cret-password";
    private const int LifetimeSeconds = 3600;

    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static TokenService Service() => new(
        Options.Create(new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            SigningKey = "unit-test-signing-key-at-least-32-bytes-long",
            AccessTokenLifetimeSeconds = LifetimeSeconds,
            Users = [new JwtUser { Username = Username, Password = Password }],
        }),
        new FakeTimeProvider(Now));

    [Fact]
    public void Valid_credentials_issue_a_bearer_token()
    {
        var result = Service().Authenticate(Username, Password);

        Assert.NotNull(result);
        Assert.Equal("Bearer", result!.TokenType);
        Assert.Equal(LifetimeSeconds, result.ExpiresIn);
        Assert.False(string.IsNullOrWhiteSpace(result.AccessToken));
    }

    [Fact]
    public void Issued_token_carries_sub_iat_exp_and_is_hs256()
    {
        var result = Service().Authenticate(Username, Password);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result!.AccessToken);

        Assert.Equal(Username, jwt.Subject);
        Assert.Equal("test-issuer", jwt.Issuer);
        Assert.Contains("test-audience", jwt.Audiences);
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Equal(Now.UtcDateTime, jwt.ValidFrom);
        Assert.Equal(Now.AddSeconds(LifetimeSeconds).UtcDateTime, jwt.ValidTo);
    }

    [Theory]
    [InlineData(Username, "wrong-password")]
    [InlineData("unknown-user", Password)]
    [InlineData("unknown-user", "wrong-password")]
    public void Bad_credentials_return_null(string username, string password)
    {
        Assert.Null(Service().Authenticate(username, password));
    }
}
