namespace ApiAggregator.Api.Features.Location;

/// <summary>
/// Query parameters for <c>GET /api/aggregate/location</c>, bound from the query string. Either
/// <see cref="City"/> or both <see cref="Lat"/>+<see cref="Lon"/> must be supplied; the controller
/// rejects a request with neither.
/// </summary>
public sealed class LocationRequest
{
    /// <summary>City name (e.g. <c>Athens</c>). Required unless <see cref="Lat"/>+<see cref="Lon"/> are given.</summary>
    public string? City { get; set; }

    public double? Lat { get; set; }

    public double? Lon { get; set; }

    /// <summary>Optional ISO-3166 country code to disambiguate the city and scope news.</summary>
    public string? Country { get; set; }

    /// <summary>Unit system for weather: <c>metric</c> (°C) or <c>imperial</c> (°F).</summary>
    public string Units { get; set; } = "metric";

    /// <summary>Language for weather description and news.</summary>
    public string Lang { get; set; } = "en";

    /// <summary>Number of news headlines to include (clamped to 1..20).</summary>
    public int MaxHeadlines { get; set; } = 5;
}
