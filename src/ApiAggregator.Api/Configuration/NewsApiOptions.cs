using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// NewsAPI provider settings, bound from the <c>NewsApi</c> section and validated at startup
/// (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>). Per the project's "no silent config
/// fallback" rule there are no in-code defaults. Unlike GitHub's optional token, <see cref="ApiKey"/>
/// is mandatory — NewsAPI is unusable without it — so a missing key fails the host at startup.
/// The key is a secret: supply it via user-secrets or environment variables, never commit it.
/// </summary>
public sealed class NewsApiOptions : IValidatableObject
{
    public const string SectionName = "NewsApi";

    /// <summary>Base address of the NewsAPI REST API. Required; must be an absolute URI.</summary>
    [Required]
    public string BaseUrl { get; set; } = null!;

    /// <summary>NewsAPI key, sent as the <c>X-Api-Key</c> header (kept out of request URLs). Required.</summary>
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
