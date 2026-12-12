using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers.NewsApi;

/// <summary>
/// Self-contained DI registration for NewsAPI. NewsAPI backs both a search provider and the location
/// dashboard's news section; they share the same credentials/base URL (<see cref="NewsApiOptions"/>).
/// Each method binds those options so it is independently valid — rebinding the same section is
/// idempotent (ADR-0012).
/// </summary>
public static class NewsApiRegistration
{
    public static IServiceCollection AddNewsApiSearchProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.BindNewsApiOptions(configuration);

        services.AddHttpClient<NewsApiProvider>(ConfigureClient)
            .AddProviderResilienceAndLogging();

        services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
            sp.GetRequiredService<NewsApiProvider>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IStatsStore>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }

    public static IServiceCollection AddNewsApiLocationProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.BindNewsApiOptions(configuration);

        services.AddHttpClient<NewsApiLocationProvider>(ConfigureClient)
            .AddProviderResilienceAndLogging();

        services.AddTransient<ILocationProvider>(sp => new ResilientCachingLocationProvider(
            sp.GetRequiredService<NewsApiLocationProvider>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IStatsStore>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }

    private static IServiceCollection BindNewsApiOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NewsApiOptions>()
            .Bind(configuration.GetSection(NewsApiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        return services;
    }

    // The API key is sent as the X-Api-Key header (never the query string) so it stays out of the
    // full-URL lines emitted by the provider logging handler. Shared by both typed clients.
    private static void ConfigureClient(IServiceProvider serviceProvider, HttpClient client)
    {
        var options = serviceProvider.GetRequiredService<IOptions<NewsApiOptions>>().Value;
        var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
        client.BaseAddress = new Uri(baseUrl);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
        client.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
    }
}
