namespace ApiAggregator.Api.Features.Auth;

/// <summary>
/// The issued JWT returned by <c>POST /api/auth/token</c> (<c>BUSINESS_REQUIREMENTS.md</c> §3.4).
/// </summary>
public sealed class TokenResponse
{
    /// <summary>The signed HS256 JWT bearer token.</summary>
    public required string AccessToken { get; init; }

    /// <summary>Always <c>"Bearer"</c>.</summary>
    public string TokenType { get; init; } = "Bearer";

    /// <summary>Token lifetime in seconds (the configured <c>AccessTokenLifetimeSeconds</c>).</summary>
    public int ExpiresIn { get; init; }
}
