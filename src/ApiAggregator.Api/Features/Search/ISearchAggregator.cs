namespace ApiAggregator.Api.Features.Search;

/// <summary>
/// Orchestrates the unified search: fan out to the selected providers in parallel, merge
/// their normalised items, then filter/sort/page the merged list. Interface exists so the
/// controller can be unit-tested against a mock (ADR-0005).
/// </summary>
public interface ISearchAggregator
{
    Task<SearchResponse> AggregateAsync(SearchRequest request, CancellationToken cancellationToken);
}
