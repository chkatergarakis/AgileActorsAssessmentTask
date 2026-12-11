using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// An <see cref="ISourceProvider"/> that returns a fixed result, so the aggregator can be
/// tested (merge/sort/filter/page, parallel fan-out) without any HTTP.
/// </summary>
public sealed class StubProvider : ISourceProvider
{
    private readonly ProviderResult _result;

    public StubProvider(
        string source,
        IReadOnlyList<NormalizedItem> items,
        SourceStatus status = SourceStatus.Ok,
        long elapsedMs = 1)
    {
        _result = new ProviderResult
        {
            Source = source,
            Status = status,
            Items = items,
            ElapsedMs = elapsedMs,
        };
    }

    public string Source => _result.Source;

    public Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
        => Task.FromResult(_result);
}
