using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Features.Search;

/// <inheritdoc />
public sealed class SearchAggregator : ISearchAggregator
{
    private const int MaxPageSize = 50;

    private readonly IReadOnlyList<ISourceProvider> _providers;
    private readonly TimeProvider _timeProvider;

    public SearchAggregator(IEnumerable<ISourceProvider> providers, TimeProvider timeProvider)
    {
        _providers = providers.ToList();
        _timeProvider = timeProvider;
    }

    public async Task<SearchResponse> AggregateAsync(SearchRequest request, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        var page = Math.Max(request.Page, 1);

        var selected = SelectProviders(request.Sources);

        var providerQuery = new ProviderSearchQuery
        {
            Query = request.Query,
            From = request.From,
            To = request.To,
            Language = request.Language,
            PageSize = pageSize,
        };

        // Parallel fan-out: total latency ≈ the slowest provider, not the sum of all.
        var results = await Task.WhenAll(
            selected.Select(provider => provider.SearchAsync(providerQuery, cancellationToken)));

        var sources = results.ToDictionary(
            result => result.Source,
            result => new SourceSummary
            {
                Status = result.Status.ToString().ToLowerInvariant(),
                Count = result.Items.Count,
                ElapsedMs = result.ElapsedMs,
                StaleAsOf = result.StaleAsOf,
            });

        var merged = results.SelectMany(result => result.Items);
        merged = ApplyCategoryFilter(merged, request.Category);
        var ordered = Sort(merged, request.SortBy, request.Order).ToList();

        var pageItems = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new SearchResponse
        {
            Query = request.Query,
            GeneratedAt = _timeProvider.GetUtcNow(),
            Sources = sources,
            TotalCount = ordered.Count,
            Items = pageItems,
        };
    }

    private IReadOnlyList<ISourceProvider> SelectProviders(string? sourcesCsv)
    {
        if (string.IsNullOrWhiteSpace(sourcesCsv))
        {
            return _providers;
        }

        var requested = sourcesCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(source => source.ToLowerInvariant())
            .ToHashSet();

        return _providers.Where(provider => requested.Contains(provider.Source)).ToList();
    }

    private static IEnumerable<NormalizedItem> ApplyCategoryFilter(IEnumerable<NormalizedItem> items, string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return items;
        }

        return items.Where(item => string.Equals(item.Category, category, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<NormalizedItem> Sort(IEnumerable<NormalizedItem> items, SortBy sortBy, SortOrder order)
    {
        var ascending = order == SortOrder.Asc;

        return sortBy switch
        {
            SortBy.Date => ascending
                ? items.OrderBy(item => item.Date ?? DateTimeOffset.MinValue)
                : items.OrderByDescending(item => item.Date ?? DateTimeOffset.MinValue),
            SortBy.Title => ascending
                ? items.OrderBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(item => item.Title, StringComparer.OrdinalIgnoreCase),
            _ => ascending
                ? items.OrderBy(item => item.Relevance)
                : items.OrderByDescending(item => item.Relevance),
        };
    }
}
