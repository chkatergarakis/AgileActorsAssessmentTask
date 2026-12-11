using ApiAggregator.Api.Models;

namespace ApiAggregator.Api.Providers;

/// <summary>
/// The single extension point of the aggregator. Adding a new external API means
/// implementing this interface and registering it in DI — no controller or aggregator
/// change (the brief's "architecture that allows easy integration of new APIs").
/// Implementations must never throw: a failure is reported as a
/// <see cref="SourceStatus.Error"/> result so the parallel fan-out stays resilient.
/// </summary>
public interface ISourceProvider
{
    /// <summary>Canonical source key this provider contributes (see <see cref="SourceKeys"/>).</summary>
    string Source { get; }

    /// <summary>Runs the keyword search and returns normalised items plus per-source metadata.</summary>
    Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken);
}
