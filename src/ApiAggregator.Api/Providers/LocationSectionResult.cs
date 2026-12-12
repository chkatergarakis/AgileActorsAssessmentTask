using ApiAggregator.Api.Domain;

namespace ApiAggregator.Api.Providers;

/// <summary>
/// Internal result of one <see cref="ILocationProvider"/> call: the typed section
/// <see cref="Payload"/> plus the per-section metadata (status, elapsed time) the aggregator needs
/// to build the composite response. The location-side counterpart of <see cref="ProviderResult"/>.
/// A failing provider returns this with <see cref="SourceStatus.Error"/> and a null payload rather
/// than throwing, so one section can never fail the whole dashboard. <see cref="Payload"/> is one
/// of the section records in <c>Models/LocationPayloads.cs</c> (e.g. <see cref="WeatherData"/>);
/// the aggregator shapes it into the typed response field for <see cref="Section"/>.
/// </summary>
public sealed record LocationSectionResult
{
    public required string Section { get; init; }

    public SourceStatus Status { get; init; }

    /// <summary>Typed section payload (e.g. <see cref="WeatherData"/>); null when not <see cref="SourceStatus.Ok"/>.</summary>
    public object? Payload { get; init; }

    public long ElapsedMs { get; init; }

    /// <summary>Error detail when <see cref="Status"/> is not <see cref="SourceStatus.Ok"/>.</summary>
    public string? Error { get; init; }

    /// <summary>
    /// When <see cref="Status"/> is <see cref="SourceStatus.Fallback"/>, the time the served (stale)
    /// payload was originally fetched, so a consumer can judge its age. Null otherwise.
    /// </summary>
    public DateTimeOffset? StaleAsOf { get; init; }

    public static LocationSectionResult Ok(string section, object? payload, long elapsedMs) =>
        new() { Section = section, Status = SourceStatus.Ok, Payload = payload, ElapsedMs = elapsedMs };

    public static LocationSectionResult Failed(string section, long elapsedMs, string error) =>
        new() { Section = section, Status = SourceStatus.Error, ElapsedMs = elapsedMs, Error = error };
}
