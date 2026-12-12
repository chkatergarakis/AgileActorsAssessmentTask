using System.Globalization;
using ApiAggregator.Api.Domain;
using ApiAggregator.Api.Providers;

namespace ApiAggregator.Api.Features.Location;

/// <inheritdoc />
public sealed class LocationAggregator : ILocationAggregator
{
    private const int MaxHeadlinesCap = 20;

    private readonly IReadOnlyList<ILocationProvider> _providers;
    private readonly TimeProvider _timeProvider;

    public LocationAggregator(IEnumerable<ILocationProvider> providers, TimeProvider timeProvider)
    {
        _providers = providers.ToList();
        _timeProvider = timeProvider;
    }

    public async Task<LocationResponse> AggregateAsync(LocationRequest request, CancellationToken cancellationToken)
    {
        var maxHeadlines = Math.Clamp(request.MaxHeadlines, 1, MaxHeadlinesCap);

        var query = new ProviderLocationQuery
        {
            City = request.City,
            Lat = request.Lat,
            Lon = request.Lon,
            Country = request.Country,
            Units = request.Units,
            Lang = request.Lang,
            MaxHeadlines = maxHeadlines,
        };

        // Parallel fan-out: total latency ≈ the slowest section, not the sum.
        var results = await Task.WhenAll(
            _providers.Select(provider => provider.GetAsync(query, cancellationToken)));

        var bySection = results.ToDictionary(result => result.Section);

        return new LocationResponse
        {
            // Echo back the caller's city; when they queried by coordinates instead, fall back to a
            // "lat,lon" string so the response always has a human-readable location label.
            City = !string.IsNullOrWhiteSpace(request.City) ? request.City : FormatCoordinates(request.Lat, request.Lon),
            GeneratedAt = _timeProvider.GetUtcNow(),
            Weather = MapWeather(bySection.GetValueOrDefault(SourceKeys.Weather)),
            News = MapNews(bySection.GetValueOrDefault(SourceKeys.News)),
        };
    }

    private static WeatherSection MapWeather(LocationSectionResult? result)
    {
        if (result is null)
        {
            return new WeatherSection { Status = SourceStatus.Error.ToWireString() };
        }

        var data = result.Payload as WeatherData;
        return new WeatherSection
        {
            Status = result.Status.ToWireString(),
            TempC = data?.TempC,
            Condition = data?.Condition,
            ElapsedMs = result.ElapsedMs,
            StaleAsOf = result.StaleAsOf,
            Error = result.Error,
        };
    }

    private static NewsSection MapNews(LocationSectionResult? result)
    {
        if (result is null)
        {
            return new NewsSection { Status = SourceStatus.Error.ToWireString(), Headlines = [] };
        }

        var headlines = (result.Payload is NewsHeadlines data ? data.Items : [])
            .Select(headline => new HeadlineDto
            {
                Title = headline.Title,
                Url = headline.Url,
                PublishedAt = headline.PublishedAt,
                Source = headline.Source,
            })
            .ToList();

        return new NewsSection
        {
            Status = result.Status.ToWireString(),
            Count = headlines.Count,
            Headlines = headlines,
            ElapsedMs = result.ElapsedMs,
            StaleAsOf = result.StaleAsOf,
            Error = result.Error,
        };
    }

    private static string FormatCoordinates(double? lat, double? lon) =>
        $"{lat?.ToString(CultureInfo.InvariantCulture)},{lon?.ToString(CultureInfo.InvariantCulture)}";
}
