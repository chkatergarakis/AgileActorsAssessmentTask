using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// An <see cref="ILocationProvider"/> that returns a fixed section result, so the location
/// aggregator can be tested (composite shaping, partial failure, parallel fan-out) without any
/// HTTP. Records the last query it received so tests can assert normalisation (e.g. clamping).
/// </summary>
public sealed class StubLocationProvider : ILocationProvider
{
    private readonly LocationSectionResult _result;

    public StubLocationProvider(
        string section,
        object? payload,
        SourceStatus status = SourceStatus.Ok,
        long elapsedMs = 1,
        string? error = null)
    {
        _result = new LocationSectionResult
        {
            Section = section,
            Status = status,
            Payload = payload,
            ElapsedMs = elapsedMs,
            Error = error,
        };
    }

    public string Section => _result.Section;

    public ProviderLocationQuery? LastQuery { get; private set; }

    public Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
    {
        LastQuery = query;
        return Task.FromResult(_result);
    }
}
