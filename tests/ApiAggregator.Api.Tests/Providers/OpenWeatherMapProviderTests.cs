using System.Net;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Models;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.OpenWeatherMap;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.Providers;

public sealed class OpenWeatherMapProviderTests
{
    private const string SampleJson = """
    {
      "weather": [ { "id": 800, "main": "Clear", "description": "clear sky" } ],
      "main": { "temp": 12.4, "humidity": 60 },
      "wind": { "speed": 3.1 },
      "name": "Athens",
      "cod": 200
    }
    """;

    private static OpenWeatherMapProvider CreateProvider(FakeHttpMessageHandler handler, string apiKey = "test-key")
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.openweathermap.org/") };
        var options = Options.Create(new OpenWeatherMapOptions
        {
            BaseUrl = "https://api.openweathermap.org",
            ApiKey = apiKey,
        });
        return new OpenWeatherMapProvider(client, options, NullLogger<OpenWeatherMapProvider>.Instance);
    }

    private static ProviderLocationQuery Query(
        string? city = "Athens", double? lat = null, double? lon = null,
        string? country = null, string? units = "metric", string? lang = "en")
        => new() { City = city, Lat = lat, Lon = lon, Country = country, Units = units, Lang = lang };

    [Fact]
    public async Task GetAsync_maps_weather_fields_onto_the_weather_payload()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Json(SampleJson));

        var result = await provider.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Ok, result.Status);
        Assert.Equal(SourceKeys.Weather, result.Section);

        var weather = Assert.IsType<WeatherData>(result.Payload);
        Assert.Equal(12.4, weather.TempC);
        Assert.Equal("Clear", weather.Condition);
    }

    [Fact]
    public async Task GetAsync_builds_city_url_with_country_units_lang_and_appid()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler, apiKey: "secret-key");

        await provider.GetAsync(
            Query(city: "Athens", country: "GR", units: "imperial", lang: "el"),
            CancellationToken.None);

        // Unescape so the percent-encoded comma in q=city,country reads literally in the asserts.
        var uri = Uri.UnescapeDataString(handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains("data/2.5/weather", uri);
        Assert.Contains("q=Athens,GR", uri);
        Assert.Contains("units=imperial", uri);
        Assert.Contains("lang=el", uri);
        Assert.Contains("appid=secret-key", uri);
        Assert.DoesNotContain("lat=", uri);
    }

    [Fact]
    public async Task GetAsync_uses_coordinates_when_lat_and_lon_are_supplied()
    {
        var handler = FakeHttpMessageHandler.Json(SampleJson);
        var provider = CreateProvider(handler);

        await provider.GetAsync(
            Query(city: null, lat: 37.98, lon: 23.73),
            CancellationToken.None);

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains("lat=37.98", uri);
        Assert.Contains("lon=23.73", uri);
        Assert.DoesNotContain("q=", uri);
    }

    [Fact]
    public async Task GetAsync_returns_error_status_on_http_error_without_throwing()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Status(HttpStatusCode.NotFound));

        var result = await provider.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Null(result.Payload);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task GetAsync_returns_error_status_on_transport_exception()
    {
        var provider = CreateProvider(FakeHttpMessageHandler.Throws(new HttpRequestException("boom")));

        var result = await provider.GetAsync(Query(), CancellationToken.None);

        Assert.Equal(SourceStatus.Error, result.Status);
        Assert.Null(result.Payload);
    }
}
