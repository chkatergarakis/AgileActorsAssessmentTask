namespace ApiAggregator.Api.Features.Location;

/// <summary>
/// Response for the location dashboard (<c>GET /api/aggregate/location</c>) — a composite object
/// with a named, typed section per source (ADR-0009), not a merged list. Each section carries its
/// own <c>status</c>/<c>elapsedMs</c> so a failed section degrades in place without failing the
/// whole response.
/// </summary>
public sealed record LocationResponse
{
    /// <summary>The resolved place label (the requested city, or <c>lat,lon</c> when coordinates were used).</summary>
    public required string City { get; init; }

    public DateTimeOffset GeneratedAt { get; init; }

    public required WeatherSection Weather { get; init; }

    public required NewsSection News { get; init; }
}

/// <summary>Current-weather section. <c>tempC</c>/<c>condition</c> are null unless <c>status</c> is <c>ok</c>/<c>fallback</c>.</summary>
public sealed record WeatherSection
{
    /// <summary>One of <c>ok</c> | <c>fallback</c> | <c>error</c>.</summary>
    public required string Status { get; init; }

    /// <summary>Temperature in the requested unit scale (°C for metric, °F for imperial).</summary>
    public double? TempC { get; init; }

    public string? Condition { get; init; }

    public long ElapsedMs { get; init; }

    /// <summary>When <c>status</c> is <c>fallback</c>, the time the served (stale) data was fetched. Omitted otherwise.</summary>
    public DateTimeOffset? StaleAsOf { get; init; }

    /// <summary>Error detail when <c>status</c> is not <c>ok</c>. Omitted otherwise.</summary>
    public string? Error { get; init; }
}

/// <summary>Local-headlines section.</summary>
public sealed record NewsSection
{
    /// <summary>One of <c>ok</c> | <c>fallback</c> | <c>error</c>.</summary>
    public required string Status { get; init; }

    public int Count { get; init; }

    public required IReadOnlyList<HeadlineDto> Headlines { get; init; }

    public long ElapsedMs { get; init; }

    /// <summary>When <c>status</c> is <c>fallback</c>, the time the served (stale) data was fetched. Omitted otherwise.</summary>
    public DateTimeOffset? StaleAsOf { get; init; }

    /// <summary>Error detail when <c>status</c> is not <c>ok</c>. Omitted otherwise.</summary>
    public string? Error { get; init; }
}

/// <summary>A single headline in the <see cref="NewsSection"/>.</summary>
public sealed record HeadlineDto
{
    public required string Title { get; init; }

    public string? Url { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    public string? Source { get; init; }
}
