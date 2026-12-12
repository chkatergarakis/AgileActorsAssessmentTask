namespace ApiAggregator.Api.Features.Auth;

/// <summary>
/// Authenticates a credential pair against the configured user set and mints a signed JWT. Keeps all
/// credential-checking and token-signing out of the controller so both are unit-testable (ADR-0005).
/// </summary>
public interface ITokenService
{
    /// <summary>
    /// Returns a freshly signed token when the credentials match a configured user, or <c>null</c>
    /// when they do not. A single opaque <c>null</c> is returned for both an unknown username and a
    /// wrong password so the caller cannot reveal which field was wrong (<c>BUSINESS_REQUIREMENTS.md</c>
    /// §3.4).
    /// </summary>
    TokenResponse? Authenticate(string username, string password);
}
