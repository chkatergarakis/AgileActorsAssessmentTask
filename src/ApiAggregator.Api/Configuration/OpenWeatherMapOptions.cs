using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// OpenWeatherMap provider settings, bound from the <c>OpenWeatherMap</c> section and validated at
/// startup (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>). Per the project's "no silent
/// config fallback" rule there are no in-code defaults. Like NewsAPI's key, <see cref="ApiKey"/> is
/// mandatory — OpenWeatherMap is unusable without it — so a missing key fails the host at startup.
/// The key is a secret: supply it via user-secrets or environment variables, never commit it.
/// OpenWeatherMap only accepts the key as the <c>appid</c> query parameter (there is no header
/// option), so unlike NewsAPI it is appended to the request URL by the provider — see ADR-0009.
/// </summary>
public sealed class OpenWeatherMapOptions : IValidatableObject
{
    public const string SectionName = "OpenWeatherMap";

    /// <summary>Base address of the OpenWeatherMap REST API. Required; must be an absolute URI.</summary>
    [Required]
    public string BaseUrl { get; set; } = null!;

    /// <summary>OpenWeatherMap API key, sent as the <c>appid</c> query parameter. Required.</summary>
    [Required]
    public string ApiKey { get; set; } = null!;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !Uri.TryCreate(BaseUrl, UriKind.Absolute, out _))
        {
            yield return new ValidationResult(
                $"{nameof(BaseUrl)} ('{BaseUrl}') must be an absolute URI.", [nameof(BaseUrl)]);
        }
    }
}
