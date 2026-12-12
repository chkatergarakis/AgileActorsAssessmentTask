namespace ApiAggregator.Api.Features.Location;

/// <summary>
/// Orchestrates the location dashboard: fan out to the location providers in parallel, then shape
/// each returned section into the composite response (ADR-0009). Interface exists so the controller
/// can be unit-tested against a mock (ADR-0005).
/// </summary>
public interface ILocationAggregator
{
    Task<LocationResponse> AggregateAsync(LocationRequest request, CancellationToken cancellationToken);
}
