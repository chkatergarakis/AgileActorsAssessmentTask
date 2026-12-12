using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Spotify provider settings, bound from the <c>Spotify</c> section and validated at startup
/// (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>). Spotify uses the OAuth
/// client-credentials flow, so both <see cref="ClientId"/> and <see cref="ClientSecret"/> are
/// mandatory — the music source is unusable without them — and a missing value fails the host at
/// startup (no silent fallback). The two secrets live in user-secrets / environment variables,
/// never committed.
/// </summary>
public sealed class SpotifyOptions : IValidatableObject
{
    public const string SectionName = "Spotify";

    /// <summary>Base address of the Spotify Web API (e.g. https://api.spotify.com). Required; absolute URI.</summary>
    [Required]
    public string BaseUrl { get; set; } = null!;

    /// <summary>Base address of the Spotify accounts/token service (e.g. https://accounts.spotify.com). Required; absolute URI.</summary>
    [Required]
    public string AccountsUrl { get; set; } = null!;

    /// <summary>OAuth client id (client-credentials flow). Required.</summary>
    [Required]
    public string ClientId { get; set; } = null!;

    /// <summary>OAuth client secret (client-credentials flow). Required.</summary>
    [Required]
    public string ClientSecret { get; set; } = null!;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !Uri.TryCreate(BaseUrl, UriKind.Absolute, out _))
        {
            yield return new ValidationResult(
                $"{nameof(BaseUrl)} ('{BaseUrl}') must be an absolute URI.", [nameof(BaseUrl)]);
        }

        if (!string.IsNullOrWhiteSpace(AccountsUrl) && !Uri.TryCreate(AccountsUrl, UriKind.Absolute, out _))
        {
            yield return new ValidationResult(
                $"{nameof(AccountsUrl)} ('{AccountsUrl}') must be an absolute URI.", [nameof(AccountsUrl)]);
        }
    }
}
