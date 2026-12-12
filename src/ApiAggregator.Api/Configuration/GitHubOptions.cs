using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// GitHub provider settings, bound from the <c>GitHub</c> section and validated at startup
/// (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>). Per the project's "no silent
/// config fallback" rule there are no in-code defaults: <see cref="BaseUrl"/> must be supplied
/// by configuration or the host fails to start. <see cref="Token"/> is the one genuinely
/// optional value (GitHub public search works unauthenticated; the token only raises the rate
/// limit), so it is nullable and not validated — absence means "no token", not a missing default.
/// </summary>
public sealed class GitHubOptions : IValidatableObject
{
    public const string SectionName = "GitHub";

    /// <summary>Base address of the GitHub REST API. Required; must be an absolute URI.</summary>
    [Required]
    public string BaseUrl { get; set; } = null!;

    /// <summary>Optional personal-access token; raises the unauthenticated rate limit when set.</summary>
    public string? Token { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !Uri.TryCreate(BaseUrl, UriKind.Absolute, out _))
        {
            yield return new ValidationResult(
                $"{nameof(BaseUrl)} ('{BaseUrl}') must be an absolute URI.", [nameof(BaseUrl)]);
        }
    }
}
