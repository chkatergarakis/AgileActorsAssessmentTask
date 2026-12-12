using System.Diagnostics;
using ApiAggregator.Api.Features.Location;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Tests.TestHelpers;

namespace ApiAggregator.Api.Tests;

public sealed class LocationAggregatorTests
{
    private static readonly WeatherData Weather = new() { TempC = 12.4, Condition = "Clear" };

    private static readonly NewsHeadlines News = new()
    {
        Items =
        [
            new Headline { Title = "Headline one", Url = "https://n.com/1", Source = "Reuters" },
            new Headline { Title = "Headline two", Url = "https://n.com/2", Source = "AP" },
        ],
    };

    private static LocationAggregator Aggregator(params ILocationProvider[] providers)
        => new(providers, TimeProvider.System);

    private static LocationRequest Request(
        string? city = "Athens", double? lat = null, double? lon = null,
        string units = "metric", string lang = "en", int maxHeadlines = 5)
        => new() { City = city, Lat = lat, Lon = lon, Units = units, Lang = lang, MaxHeadlines = maxHeadlines };

    [Fact]
    public async Task Composes_named_sections_from_each_provider()
    {
        var sut = Aggregator(
            new StubLocationProvider(SourceKeys.Weather, Weather),
            new StubLocationProvider(SourceKeys.News, News));

        var response = await sut.AggregateAsync(Request(), CancellationToken.None);

        Assert.Equal("Athens", response.City);
        Assert.Equal("ok", response.Weather.Status);
        Assert.Equal(12.4, response.Weather.TempC);
        Assert.Equal("Clear", response.Weather.Condition);
        Assert.Equal("ok", response.News.Status);
        Assert.Equal(2, response.News.Count);
        Assert.Equal("Headline one", response.News.Headlines[0].Title);
    }

    [Fact]
    public async Task A_failing_section_does_not_fail_the_other()
    {
        var sut = Aggregator(
            new StubLocationProvider(SourceKeys.Weather, payload: null, status: SourceStatus.Error, error: "boom"),
            new StubLocationProvider(SourceKeys.News, News));

        var response = await sut.AggregateAsync(Request(), CancellationToken.None);

        Assert.Equal("error", response.Weather.Status);
        Assert.Null(response.Weather.TempC);
        Assert.Equal("boom", response.Weather.Error);
        Assert.Equal("ok", response.News.Status);   // the healthy section still returns
        Assert.Equal(2, response.News.Count);
    }

    [Fact]
    public async Task Clamps_max_headlines_to_the_cap_before_calling_providers()
    {
        var news = new StubLocationProvider(SourceKeys.News, News);
        var sut = Aggregator(new StubLocationProvider(SourceKeys.Weather, Weather), news);

        await sut.AggregateAsync(Request(maxHeadlines: 500), CancellationToken.None);

        Assert.Equal(20, news.LastQuery!.MaxHeadlines);   // clamped to the 20 cap
    }

    [Fact]
    public async Task Uses_coordinates_as_the_city_label_when_no_city_is_given()
    {
        var sut = Aggregator(
            new StubLocationProvider(SourceKeys.Weather, Weather),
            new StubLocationProvider(SourceKeys.News, News));

        var response = await sut.AggregateAsync(
            Request(city: null, lat: 37.98, lon: 23.73), CancellationToken.None);

        Assert.Equal("37.98,23.73", response.City);
    }

    [Fact]
    public async Task Fans_out_sections_in_parallel_so_total_time_tracks_the_slowest()
    {
        var delay = TimeSpan.FromMilliseconds(200);
        var weather = new DelayingLocationProvider(SourceKeys.Weather, delay, Weather);
        var news = new DelayingLocationProvider(SourceKeys.News, delay, News);
        var sut = Aggregator(weather, news);

        var stopwatch = Stopwatch.StartNew();
        var response = await sut.AggregateAsync(Request(), CancellationToken.None);
        stopwatch.Stop();

        Assert.Equal("ok", response.Weather.Status);
        Assert.Equal("ok", response.News.Status);
        // Parallel fan-out ⇒ total ≈ the slowest (~200ms), not the sum (~400ms).
        Assert.True(stopwatch.ElapsedMilliseconds < 350,
            $"expected parallel execution (<350ms) but took {stopwatch.ElapsedMilliseconds}ms");
    }

    /// <summary>An <see cref="ILocationProvider"/> that waits before returning, to prove fan-out concurrency.</summary>
    private sealed class DelayingLocationProvider(string section, TimeSpan delay, object payload) : ILocationProvider
    {
        public string Section => section;

        public async Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return LocationSectionResult.Ok(section, payload, (long)delay.TotalMilliseconds);
        }
    }
}
