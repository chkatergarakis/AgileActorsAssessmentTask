using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers.OpenWeatherMap;

/// <summary>
/// Self-contained DI registration for the OpenWeatherMap (weather) location provider. The API key is
/// OpenWeatherMap's required <c>appid</c> query parameter (no header option exists), so the provider
/// appends it to the URL; a missing key fails startup (ADR-0009).
/// </summary>
public static class OpenWeatherMapRegistration
{
    public static IServiceCollection AddOpenWeatherMapProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenWeatherMapOptions>()
            .Bind(configuration.GetSection(OpenWeatherMapOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<OpenWeatherMapProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<OpenWeatherMapOptions>>().Value;
            var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
            client.BaseAddress = new Uri(baseUrl);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
        }).AddProviderResilienceAndLogging();

        services.AddTransient<ILocationProvider>(sp => new ResilientCachingLocationProvider(
            sp.GetRequiredService<OpenWeatherMapProvider>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IStatsStore>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }
}
