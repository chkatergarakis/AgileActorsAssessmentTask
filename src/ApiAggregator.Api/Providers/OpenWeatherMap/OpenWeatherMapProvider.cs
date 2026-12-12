using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Models;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers.OpenWeatherMap;

/// <summary>
/// Fetches current weather from OpenWeatherMap (<c>/data/2.5/weather</c>) and normalises it onto
/// <see cref="WeatherData"/> for the <c>weather</c> section of the location dashboard. Uses a typed
/// <see cref="HttpClient"/> (base address configured where the client is registered); the API key
/// is appended as the <c>appid</c> query parameter because OpenWeatherMap offers no header option
/// (ADR-0009). Never throws: any failure becomes a <see cref="SourceStatus.Error"/> result so the
/// parallel fan-out stays resilient and one section cannot fail the whole dashboard.
/// </summary>
public sealed class OpenWeatherMapProvider : ILocationProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;
    private readonly string _apiKey;
    private readonly ILogger<OpenWeatherMapProvider> _logger;

    public OpenWeatherMapProvider(
        HttpClient client, IOptions<OpenWeatherMapOptions> options, ILogger<OpenWeatherMapProvider> logger)
    {
        _client = client;
        _apiKey = options.Value.ApiKey;
        _logger = logger;
    }

    public string Section => SourceKeys.Weather;

    public async Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var url = BuildUrl(query);

            using var response = await _client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();

            var payload = await response.Content
                .ReadFromJsonAsync<OpenWeatherMapResponse>(JsonOptions, cancellationToken);
            stopwatch.Stop();

            return LocationSectionResult.Ok(Section, Map(payload), stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogWarning(ex, "OpenWeatherMap provider failed for location '{Location}'", Describe(query));
            return LocationSectionResult.Failed(Section, stopwatch.ElapsedMilliseconds, ex.Message);
        }
    }

    /// <summary>
    /// Builds the <c>/data/2.5/weather</c> URL. Coordinates win when both are supplied
    /// (<c>lat=&amp;lon=</c>); otherwise the city (optionally with country) goes in <c>q=</c>.
    /// <c>units</c>/<c>lang</c> are forwarded when set; the key is appended as <c>appid</c>.
    /// </summary>
    private string BuildUrl(ProviderLocationQuery query)
    {
        var parts = new List<string>();

        if (query.Lat is { } lat && query.Lon is { } lon)
        {
            parts.Add($"lat={lat.ToString(CultureInfo.InvariantCulture)}");
            parts.Add($"lon={lon.ToString(CultureInfo.InvariantCulture)}");
        }
        else
        {
            var place = string.IsNullOrWhiteSpace(query.Country)
                ? query.City ?? string.Empty
                : $"{query.City},{query.Country}";
            parts.Add($"q={Uri.EscapeDataString(place)}");
        }

        if (!string.IsNullOrWhiteSpace(query.Units))
        {
            parts.Add($"units={Uri.EscapeDataString(query.Units)}");
        }

        if (!string.IsNullOrWhiteSpace(query.Lang))
        {
            parts.Add($"lang={Uri.EscapeDataString(query.Lang)}");
        }

        parts.Add($"appid={Uri.EscapeDataString(_apiKey)}");

        return $"data/2.5/weather?{string.Join('&', parts)}";
    }

    // OpenWeatherMap returns the temperature already in the requested unit system (metric ⇒ °C,
    // imperial ⇒ °F); we store the numeric as-is (see WeatherData.TempC). Condition is the short
    // label from weather[0].main (e.g. "Clear").
    private static WeatherData Map(OpenWeatherMapResponse? payload) => new()
    {
        TempC = payload?.Main?.Temp ?? 0d,
        Condition = payload?.Weather is { Count: > 0 } conditions
            ? conditions[0].Main ?? string.Empty
            : string.Empty,
    };

    private static string Describe(ProviderLocationQuery query) =>
        query.Lat is { } lat && query.Lon is { } lon
            ? $"{lat.ToString(CultureInfo.InvariantCulture)},{lon.ToString(CultureInfo.InvariantCulture)}"
            : query.City ?? "(unspecified)";
}
