namespace ApiAggregator.Api.Providers;

/// <summary>
/// Normalised keyword-search input passed to every <see cref="ISourceProvider"/>. Providers
/// map the parts they understand onto their own API (e.g. GitHub turns <see cref="From"/> into
/// a <c>created:&gt;=</c> qualifier) and ignore the rest.
/// </summary>
public sealed record ProviderSearchQuery
{
    public required string Query { get; init; }

    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    /// <summary>Repo language filter; honoured by the code source, ignored by others.</summary>
    public string? Language { get; init; }

    /// <summary>Maximum items this provider should return before the merge.</summary>
    public int PageSize { get; init; } = 10;
}
