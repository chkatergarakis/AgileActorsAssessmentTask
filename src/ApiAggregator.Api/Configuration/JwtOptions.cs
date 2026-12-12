using System.ComponentModel.DataAnnotations;
using System.Text;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// JWT authentication settings, bound from the <c>Jwt</c> section and validated at startup
/// (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>) — see ADR-0010. The non-secret shape
/// (<see cref="Issuer"/>, <see cref="Audience"/>, <see cref="AccessTokenLifetimeSeconds"/>) lives in
/// <c>appsettings.json</c>; the secrets — <see cref="SigningKey"/> and the <see cref="Users"/>
/// passwords — come from user-secrets / environment variables and are never committed.
/// </summary>
/// <remarks>
/// Per the "no silent config fallback" rule (CLAUDE.md, traceability row 13) there are no in-code
/// defaults and no default user: a missing signing key, a signing key too short for HS256, or an
/// empty user list fails validation and the host refuses to start (<c>BUSINESS_REQUIREMENTS.md</c>
/// §3.4). Tokens are signed HS256, which requires a key of at least 256 bits (32 bytes).
/// </remarks>
public sealed class JwtOptions : IValidatableObject
{
    public const string SectionName = "Jwt";

    /// <summary>Minimum signing-key length in bytes required by HS256 (256 bits).</summary>
    public const int MinimumSigningKeyBytes = 32;

    /// <summary>Token issuer (<c>iss</c>); validated on every request. Required.</summary>
    [Required]
    public string Issuer { get; set; } = null!;

    /// <summary>Token audience (<c>aud</c>); validated on every request. Required.</summary>
    [Required]
    public string Audience { get; set; } = null!;

    /// <summary>HS256 symmetric signing secret. Required; must be at least 32 bytes. Secret.</summary>
    [Required]
    public string SigningKey { get; set; } = null!;

    /// <summary>Access-token lifetime in seconds (the <c>expiresIn</c> returned to callers).</summary>
    [Range(1, int.MaxValue)]
    public int AccessTokenLifetimeSeconds { get; init; }

    /// <summary>
    /// The fixed set of username/password pairs that may obtain a token. Required and non-empty —
    /// there is no database and no default user.
    /// </summary>
    [MinLength(1, ErrorMessage = "At least one Jwt:Users entry must be configured.")]
    public List<JwtUser> Users { get; set; } = [];

    /// <summary>The access-token lifetime as a <see cref="TimeSpan"/> (derived; not bound).</summary>
    public TimeSpan AccessTokenLifetime => TimeSpan.FromSeconds(AccessTokenLifetimeSeconds);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrEmpty(SigningKey) &&
            Encoding.UTF8.GetByteCount(SigningKey) < MinimumSigningKeyBytes)
        {
            yield return new ValidationResult(
                $"{nameof(SigningKey)} must be at least {MinimumSigningKeyBytes} bytes for HS256 signing.",
                [nameof(SigningKey)]);
        }

        for (var i = 0; i < Users.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Users[i].Username) || string.IsNullOrWhiteSpace(Users[i].Password))
            {
                yield return new ValidationResult(
                    $"{nameof(Users)}[{i}] must have a non-empty Username and Password.",
                    [$"{nameof(Users)}[{i}]"]);
            }
        }
    }
}

/// <summary>A single configured credential pair (no database, no registration — see ADR-0010).</summary>
public sealed class JwtUser
{
    [Required]
    public string Username { get; set; } = null!;

    [Required]
    public string Password { get; set; } = null!;
}
