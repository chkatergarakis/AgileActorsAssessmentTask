namespace ApiAggregator.Api.Domain;

/// <summary>
/// Internal result of one provider call: the normalised items plus the per-source metadata
/// (status, elapsed time) the aggregator needs to build the response's <c>sources</c> block.
/// A failing provider returns this with <see cref="SourceStatus.Error"/> and no items rather
/// than throwing, so one source can never fail the whole request.
/// </summary>
public sealed record ProviderResult
{
    public required string Source { get; init; }

    public SourceStatus Status { get; init; }

    public IReadOnlyList<NormalizedItem> Items { get; init; } = [];

    public long ElapsedMs { get; init; }

    /// <summary>Error detail when <see cref="Status"/> is not <see cref="SourceStatus.Ok"/>.</summary>
    public string? Error { get; init; }

    /// <summary>
    /// When <see cref="Status"/> is <see cref="SourceStatus.Fallback"/>, the time the served
    /// (stale) data was originally fetched, so a consumer can judge its age. Null otherwise.
    /// </summary>
    public DateTimeOffset? StaleAsOf { get; init; }

    public static ProviderResult Ok(string source, IReadOnlyList<NormalizedItem> items, long elapsedMs) =>
        new() { Source = source, Status = SourceStatus.Ok, Items = items, ElapsedMs = elapsedMs };

    public static ProviderResult Failed(string source, long elapsedMs, string error) =>
        new() { Source = source, Status = SourceStatus.Error, ElapsedMs = elapsedMs, Error = error };
}
