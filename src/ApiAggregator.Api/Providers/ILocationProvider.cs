namespace ApiAggregator.Api.Providers;

/// <summary>
/// The extension point for the <c>location</c> endpoint — the location-side sibling of
/// <see cref="ISourceProvider"/> (ADR-0009). A location provider contributes one named
/// <see cref="Section"/> (e.g. <c>weather</c>, <c>news</c>) of the composite dashboard rather
/// than items for a merged list, so each returns a typed section payload instead of
/// <see cref="Models.NormalizedItem"/>s. Adding a location section = implement this interface and
/// register it in DI. Implementations must never throw: a failure is reported as a
/// <see cref="Models.SourceStatus.Error"/> result so one section cannot fail the whole dashboard.
/// </summary>
public interface ILocationProvider
{
    /// <summary>Canonical section key this provider fills (see <see cref="Models.SourceKeys"/>).</summary>
    string Section { get; }

    /// <summary>Fetches this provider's section for the place and returns its payload plus metadata.</summary>
    Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken);
}
