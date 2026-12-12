using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Performance-bucket thresholds for the stats endpoint, bound from the <c>Stats</c> section.
/// A call is <c>fast</c> when its elapsed time is <c>&lt; FastMaxMs</c>, <c>slow</c> when
/// <c>&gt; SlowMinMs</c>, and <c>average</c> in between (inclusive). The brief calls these
/// thresholds "indicative, tweakable".
/// </summary>
/// <remarks>
/// There are deliberately no in-code defaults (per the project's "no silent config fallback"
/// rule): the values live in <c>appsettings.json</c> and are validated at startup
/// (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>). A missing/zero threshold fails
/// the <see cref="RangeAttribute"/> and the host refuses to start, rather than being silently
/// defaulted.
/// </remarks>
public sealed class StatsOptions : IValidatableObject
{
    public const string SectionName = "Stats";

    /// <summary>Upper bound (exclusive) of the <c>fast</c> bucket, in milliseconds.</summary>
    [Range(1, int.MaxValue)]
    public int FastMaxMs { get; init; }

    /// <summary>Lower bound (exclusive) of the <c>slow</c> bucket, in milliseconds.</summary>
    [Range(1, int.MaxValue)]
    public int SlowMinMs { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (SlowMinMs < FastMaxMs)
        {
            yield return new ValidationResult(
                $"{nameof(SlowMinMs)} ({SlowMinMs}) must be greater than or equal to {nameof(FastMaxMs)} ({FastMaxMs}).",
                [nameof(SlowMinMs), nameof(FastMaxMs)]);
        }
    }
}
