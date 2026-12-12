using ApiAggregator.Api.Providers.GitHub;
using ApiAggregator.Api.Providers.NewsApi;
using ApiAggregator.Api.Providers.OpenWeatherMap;
using ApiAggregator.Api.Providers.Spotify;

namespace ApiAggregator.Api.Providers;

/// <summary>
/// Groups the per-provider registrations into the two capability sets the aggregators consume.
/// Adding a new provider = add its own <c>Add&lt;Provider&gt;Provider</c> extension (one file beside
/// the provider) and one line here — no controller, aggregator, or <c>Program.cs</c> change (the
/// "easy to add an API" requirement; ADR-0003/0012).
/// </summary>
public static class ProviderRegistration
{
    public static IServiceCollection AddSearchProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddGitHubProvider(configuration);
        services.AddNewsApiSearchProvider(configuration);
        services.AddSpotifyProvider(configuration);
        return services;
    }

    public static IServiceCollection AddLocationProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOpenWeatherMapProvider(configuration);
        services.AddNewsApiLocationProvider(configuration);
        return services;
    }
}
