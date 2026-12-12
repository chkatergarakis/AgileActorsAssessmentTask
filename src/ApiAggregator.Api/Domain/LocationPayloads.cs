namespace ApiAggregator.Api.Domain;

// Typed section payloads carried by LocationSectionResult.Payload (ADR-0009). Unlike search's
// single NormalizedItem, the location dashboard's sections are deliberately different shapes, so
// each has its own record.

/// <summary>
/// Current-weather payload for the <c>weather</c> section. <see cref="TempC"/> carries the numeric
/// temperature in the requested unit system — Celsius for <c>units=metric</c>, Fahrenheit for
/// <c>units=imperial</c>; the field name reflects the default (metric) scale and the request's
/// <c>units</c> documents which scale a given value is in (see ADR-0009 / plan-05).
/// </summary>
public sealed record WeatherData
{
    public required double TempC { get; init; }

    /// <summary>Short condition label (OpenWeatherMap <c>weather[0].main</c>, e.g. <c>Clear</c>).</summary>
    public required string Condition { get; init; }
}

/// <summary>Headlines payload for the <c>news</c> section.</summary>
public sealed record NewsHeadlines
{
    public required IReadOnlyList<Headline> Items { get; init; }
}

/// <summary>A single news headline in the <c>news</c> section.</summary>
public sealed record Headline
{
    public required string Title { get; init; }

    public string? Url { get; init; }

    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>Publishing source name (e.g. <c>Reuters</c>).</summary>
    public string? Source { get; init; }
}
