using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ApiAggregator.Api.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ApiAggregator.Api.Features.Auth;

/// <summary>
/// Issues HS256-signed JWTs for configured users (ADR-0010). Stateless: no token is stored, and
/// validation on subsequent requests is handled by the JWT bearer middleware. The clock is injected
/// as a <see cref="TimeProvider"/> so <c>iat</c>/<c>exp</c> are deterministic in tests.
/// </summary>
public sealed class TokenService : ITokenService
{
    private readonly JwtOptions _options;
    private readonly TimeProvider _timeProvider;

    public TokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
    {
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    public TokenResponse? Authenticate(string username, string password)
    {
        var user = FindMatchingUser(username, password);
        return user is null ? null : Issue(user.Username);
    }

    /// <summary>
    /// Scans every configured user without short-circuiting and compares the password in fixed time,
    /// so neither which-field-was-wrong nor whether the username exists leaks through timing.
    /// </summary>
    private JwtUser? FindMatchingUser(string username, string password)
    {
        JwtUser? match = null;
        foreach (var candidate in _options.Users)
        {
            // Non-short-circuiting '&' so the (constant-time) password compare always runs.
            var isMatch = string.Equals(candidate.Username, username, StringComparison.Ordinal)
                          & FixedTimeEquals(candidate.Password, password);
            if (isMatch)
            {
                match = candidate;
            }
        }

        return match;
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private TokenResponse Issue(string username)
    {
        var issuedAt = _timeProvider.GetUtcNow();
        var expires = issuedAt.Add(_options.AccessTokenLifetime);

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, username)]),
            IssuedAt = issuedAt.UtcDateTime,
            NotBefore = issuedAt.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = credentials,
        };

        var handler = new JwtSecurityTokenHandler();
        var token = handler.CreateToken(descriptor);

        return new TokenResponse
        {
            AccessToken = handler.WriteToken(token),
            TokenType = "Bearer",
            ExpiresIn = _options.AccessTokenLifetimeSeconds,
        };
    }
}
