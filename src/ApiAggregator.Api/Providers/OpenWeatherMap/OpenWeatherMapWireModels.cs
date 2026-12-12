using System.Text.Json.Serialization;

namespace ApiAggregator.Api.Providers.OpenWeatherMap;

// Wire models mirror OpenWeatherMap's "/data/2.5/weather" JSON. They are internal to this provider
// (ADR-0004): no other code references them, and they are never serialized back to a client.

internal sealed record OpenWeatherMapResponse(
    [property: JsonPropertyName("weather")] IReadOnlyList<OpenWeatherMapCondition>? Weather,
    [property: JsonPropertyName("main")] OpenWeatherMapMain? Main,
    [property: JsonPropertyName("name")] string? Name);

internal sealed record OpenWeatherMapCondition(
    [property: JsonPropertyName("main")] string? Main,
    [property: JsonPropertyName("description")] string? Description);

internal sealed record OpenWeatherMapMain(
    [property: JsonPropertyName("temp")] double Temp,
    [property: JsonPropertyName("humidity")] int Humidity);
