using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Tests.Caching;

public sealed class CacheKeyTests
{
    private static ProviderSearchQuery Query(
        string query = "aggregator", string? language = null,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int pageSize = 10)
        => new() { Query = query, Language = language, From = from, To = to, PageSize = pageSize };

    [Fact]
    public void Identical_queries_produce_the_same_key()
    {
        var a = CacheKey.For(SourceKeys.Code, Query());
        var b = CacheKey.For(SourceKeys.Code, Query());

        Assert.Equal(a, b);
    }

    [Fact]
    public void Query_text_is_normalised_for_casing_and_whitespace()
    {
        var a = CacheKey.For(SourceKeys.Code, Query(query: "Aggregator"));
        var b = CacheKey.For(SourceKeys.Code, Query(query: "  aggregator "));

        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("other-source", "aggregator", null, 10)]
    [InlineData(SourceKeys.Code, "different", null, 10)]
    [InlineData(SourceKeys.Code, "aggregator", "csharp", 10)]
    [InlineData(SourceKeys.Code, "aggregator", null, 25)]
    public void Any_meaningful_difference_produces_a_different_key(
        string source, string query, string? language, int pageSize)
    {
        var baseline = CacheKey.For(SourceKeys.Code, Query());

        var other = CacheKey.For(source, Query(query: query, language: language, pageSize: pageSize));

        Assert.NotEqual(baseline, other);
    }

    [Fact]
    public void Different_date_bounds_produce_a_different_key()
    {
        var baseline = CacheKey.For(SourceKeys.Code, Query());

        var withDates = CacheKey.For(SourceKeys.Code, Query(
            from: new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            to: new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        Assert.NotEqual(baseline, withDates);
    }
}
