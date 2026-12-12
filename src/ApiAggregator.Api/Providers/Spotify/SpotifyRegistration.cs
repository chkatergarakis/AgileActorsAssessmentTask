using System.Net.Http.Headers;
using System.Text;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers.Spotify;

/// <summary>
/// Self-contained DI registration for the Spotify (music) search provider. The bearer token is
/// fetched and cached by <see cref="SpotifyTokenProvider"/> (singleton) and attached by
/// <see cref="SpotifyAuthHandler"/> on the search client; see ADR-0008. Client id/secret are required,
/// so missing values fail startup.
/// </summary>
public static class SpotifyRegistration
{
    public static IServiceCollection AddSpotifyProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SpotifyOptions>()
            .Bind(configuration.GetSection(SpotifyOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ISpotifyTokenProvider, SpotifyTokenProvider>();
        services.AddTransient<SpotifyAuthHandler>();

        // Named client for the token endpoint: base address + HTTP Basic (client id/secret).
        services.AddHttpClient(SpotifyTokenProvider.AccountsClientName, (serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<SpotifyOptions>>().Value;
            var accountsUrl = options.AccountsUrl.EndsWith('/') ? options.AccountsUrl : options.AccountsUrl + "/";
            client.BaseAddress = new Uri(accountsUrl);
            var basic = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{options.ClientId}:{options.ClientSecret}"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
        }).AddProviderResilienceAndLogging();

        // Typed search client: base address; bearer attached by SpotifyAuthHandler (innermost handler,
        // added last so it runs closest to the socket, after resilience + logging).
        services.AddHttpClient<SpotifyProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<SpotifyOptions>>().Value;
            var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
            client.BaseAddress = new Uri(baseUrl);
        })
        .AddProviderResilienceAndLogging()
        .AddHttpMessageHandler<SpotifyAuthHandler>();

        services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
            sp.GetRequiredService<SpotifyProvider>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IStatsStore>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }
}
