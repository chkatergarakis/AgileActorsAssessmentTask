using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Settings for the performance-anomaly background service, bound from the <c>AnomalyMonitor</c>
/// section and validated at startup (<c>ValidateDataAnnotations</c> + <c>ValidateOnStart</c>) — see
/// ADR-0011. The service logs a warning when a provider's average response time over the last
/// <see cref="WindowMinutes"/> minutes exceeds its overall average by more than
/// <see cref="ThresholdPercent"/> percent. The window and threshold are the brief's
/// "indicative, feel free to tweak" values; both, plus the evaluation cadence and the noise guard,
/// are configuration here.
/// </summary>
/// <remarks>
/// Per the "no silent config fallback" rule (CLAUDE.md, traceability row 13) there are no in-code
/// defaults: a missing or non-positive value fails validation and the host refuses to start. There
/// is deliberately no <c>Enabled</c> toggle — once configured, the monitor runs.
/// </remarks>
public sealed class AnomalyMonitorOptions
{
    public const string SectionName = "AnomalyMonitor";

    /// <summary>Length of the rolling window, in minutes (the brief's "last 5 minutes").</summary>
    [Range(1, int.MaxValue)]
    public int WindowMinutes { get; init; }

    /// <summary>
    /// How much bigger the recent average must be than the overall average to count as an anomaly,
    /// as a percentage (the brief's "over 50% bigger" → <c>50</c>).
    /// </summary>
    [Range(1, int.MaxValue)]
    public int ThresholdPercent { get; init; }

    /// <summary>How often the service evaluates the stats, in seconds.</summary>
    [Range(1, int.MaxValue)]
    public int IntervalSeconds { get; init; }

    /// <summary>
    /// Minimum number of calls a source must have inside the window before it can be flagged — a
    /// noise guard so a single slow call in an otherwise-idle window cannot raise a spurious anomaly
    /// (a deliberate extension to the brief; ADR-0011).
    /// </summary>
    [Range(1, int.MaxValue)]
    public int MinimumRequests { get; init; }

    /// <summary>The rolling window as a <see cref="TimeSpan"/> (derived; not bound).</summary>
    public TimeSpan Window => TimeSpan.FromMinutes(WindowMinutes);

    /// <summary>The evaluation cadence as a <see cref="TimeSpan"/> (derived; not bound).</summary>
    public TimeSpan Interval => TimeSpan.FromSeconds(IntervalSeconds);
}
