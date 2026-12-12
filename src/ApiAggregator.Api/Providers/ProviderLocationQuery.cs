namespace ApiAggregator.Api.Providers;

/// <summary>
/// Normalised location input passed to every <see cref="ILocationProvider"/>. Providers map the
/// parts they understand onto their own API (e.g. OpenWeatherMap turns <see cref="City"/>/
/// <see cref="Country"/> into <c>q=city,country</c> or <see cref="Lat"/>/<see cref="Lon"/> into
/// <c>lat=&amp;lon=</c>) and ignore the rest. Either <see cref="City"/> or both
/// <see cref="Lat"/>+<see cref="Lon"/> must be set; that precondition is enforced at the controller.
/// </summary>
public sealed record ProviderLocationQuery
{
    /// <summary>City name (e.g. <c>Athens</c>). Required unless <see cref="Lat"/>+<see cref="Lon"/> are given.</summary>
    public string? City { get; init; }

    public double? Lat { get; init; }

    public double? Lon { get; init; }

    /// <summary>Optional ISO-3166 country code to disambiguate the city.</summary>
    public string? Country { get; init; }

    /// <summary>Unit system for weather (<c>metric</c>|<c>imperial</c>); forwarded verbatim, ignored by news.</summary>
    public string? Units { get; init; }

    /// <summary>Language for weather description and news; forwarded verbatim.</summary>
    public string? Lang { get; init; }

    /// <summary>Maximum news headlines to include; honoured by the news section, ignored by weather.</summary>
    public int MaxHeadlines { get; init; } = 5;
}
