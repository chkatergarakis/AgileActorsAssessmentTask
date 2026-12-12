using System.Diagnostics;
using ApiAggregator.Api.Features.Search;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Tests.TestHelpers;

namespace ApiAggregator.Api.Tests;

public sealed class SearchAggregatorTests
{
    // Three items whose title/relevance/date deliberately disagree so each sort is distinct.
    private static readonly NormalizedItem Apple = Item("apple", relevance: 30, year: 2020, category: "lib");
    private static readonly NormalizedItem Banana = Item("Banana", relevance: 10, year: 2021, category: "app");
    private static readonly NormalizedItem Cherry = Item("Cherry", relevance: 20, year: 2022, category: "lib");

    private static NormalizedItem Item(string title, double relevance, int year, string category) => new()
    {
        Source = SourceKeys.Code,
        Title = title,
        Relevance = relevance,
        Date = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Category = category,
    };

    private static SearchAggregator Aggregator(params ISourceProvider[] providers)
        => new(providers, TimeProvider.System);

    private static SearchRequest Request(
        SortBy sortBy = SortBy.Relevance, SortOrder order = SortOrder.Desc,
        string? category = null, string? sources = null, int page = 1, int pageSize = 10)
        => new()
        {
            Query = "q", SortBy = sortBy, Order = order,
            Category = category, Sources = sources, Page = page, PageSize = pageSize,
        };

    [Fact]
    public async Task Sorts_by_title_ascending_case_insensitively()
    {
        var sut = Aggregator(new StubProvider(SourceKeys.Code, [Banana, Apple, Cherry]));

        var response = await sut.AggregateAsync(Request(SortBy.Title, SortOrder.Asc), CancellationToken.None);

        Assert.Equal(["apple", "Banana", "Cherry"], response.Items.Select(i => i.Title));
    }

    [Fact]
    public async Task Sorts_by_relevance_descending()
    {
        var sut = Aggregator(new StubProvider(SourceKeys.Code, [Banana, Apple, Cherry]));

        var response = await sut.AggregateAsync(Request(SortBy.Relevance, SortOrder.Desc), CancellationToken.None);

        Assert.Equal([30d, 20d, 10d], response.Items.Select(i => i.Relevance));
    }

    [Fact]
    public async Task Sorts_by_date_ascending()
    {
        var sut = Aggregator(new StubProvider(SourceKeys.Code, [Cherry, Apple, Banana]));

        var response = await sut.AggregateAsync(Request(SortBy.Date, SortOrder.Asc), CancellationToken.None);

        Assert.Equal([2020, 2021, 2022], response.Items.Select(i => i.Date!.Value.Year));
    }

    [Fact]
    public async Task Pages_the_merged_list_and_reports_total_before_paging()
    {
        var sut = Aggregator(new StubProvider(SourceKeys.Code, [Apple, Banana, Cherry]));

        var page2 = await sut.AggregateAsync(
            Request(SortBy.Relevance, SortOrder.Desc, page: 2, pageSize: 2), CancellationToken.None);

        Assert.Equal(3, page2.TotalCount);                       // total is pre-paging
        Assert.Equal([10d], page2.Items.Select(i => i.Relevance)); // page 2 of [30,20],[10]
    }

    [Fact]
    public async Task Filters_by_category_after_merge()
    {
        var sut = Aggregator(new StubProvider(SourceKeys.Code, [Apple, Banana, Cherry]));

        var response = await sut.AggregateAsync(Request(category: "lib"), CancellationToken.None);

        Assert.Equal(2, response.TotalCount);
        Assert.All(response.Items, i => Assert.Equal("lib", i.Category));
    }

    [Fact]
    public async Task Fans_out_to_every_selected_provider_and_reports_each_in_sources()
    {
        var code = new StubProvider(SourceKeys.Code, [Apple]);
        var news = new StubProvider(SourceKeys.News, [Item("headline", 5, 2023, "news")]);
        var sut = Aggregator(code, news);

        var response = await sut.AggregateAsync(Request(), CancellationToken.None);

        Assert.Equal(2, response.Items.Count);
        Assert.True(response.Sources.ContainsKey(SourceKeys.Code));
        Assert.True(response.Sources.ContainsKey(SourceKeys.News));
        Assert.Equal("ok", response.Sources[SourceKeys.Code].Status);
    }

    [Fact]
    public async Task Sources_csv_selects_a_subset_of_providers()
    {
        var code = new StubProvider(SourceKeys.Code, [Apple]);
        var news = new StubProvider(SourceKeys.News, [Item("headline", 5, 2023, "news")]);
        var sut = Aggregator(code, news);

        var response = await sut.AggregateAsync(Request(sources: "code"), CancellationToken.None);

        Assert.Single(response.Sources);
        Assert.True(response.Sources.ContainsKey(SourceKeys.Code));
        Assert.Single(response.Items);
    }

    [Fact]
    public async Task A_failing_provider_does_not_fail_the_request()
    {
        var ok = new StubProvider(SourceKeys.Code, [Apple]);
        var failed = new StubProvider(SourceKeys.News, [], SourceStatus.Error);
        var sut = Aggregator(ok, failed);

        var response = await sut.AggregateAsync(Request(), CancellationToken.None);

        Assert.Single(response.Items);                                   // still got the healthy source
        Assert.Equal("error", response.Sources[SourceKeys.News].Status);
        Assert.Equal("ok", response.Sources[SourceKeys.Code].Status);
    }

    [Fact]
    public async Task Fans_out_providers_in_parallel_so_total_time_tracks_the_slowest()
    {
        var delay = TimeSpan.FromMilliseconds(200);
        var code = new DelayingProvider(SourceKeys.Code, delay, [Apple]);
        var news = new DelayingProvider(SourceKeys.News, delay, [Banana]);
        var sut = Aggregator(code, news);

        var stopwatch = Stopwatch.StartNew();
        var response = await sut.AggregateAsync(Request(), CancellationToken.None);
        stopwatch.Stop();

        Assert.Equal(2, response.Items.Count); // both providers contributed
        // Parallel fan-out ⇒ total ≈ the slowest (~200ms), not the sum (~400ms). The 350ms ceiling
        // sits between the two so it distinguishes parallel from sequential while tolerating CI jitter.
        Assert.True(stopwatch.ElapsedMilliseconds < 350,
            $"expected parallel execution (<350ms) but took {stopwatch.ElapsedMilliseconds}ms");
    }

    /// <summary>An <see cref="ISourceProvider"/> that waits <c>delay</c> before returning, to prove fan-out concurrency.</summary>
    private sealed class DelayingProvider(string source, TimeSpan delay, IReadOnlyList<NormalizedItem> items) : ISourceProvider
    {
        public string Source => source;

        public async Task<ProviderResult> SearchAsync(ProviderSearchQuery query, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return ProviderResult.Ok(source, items, (long)delay.TotalMilliseconds);
        }
    }
}
