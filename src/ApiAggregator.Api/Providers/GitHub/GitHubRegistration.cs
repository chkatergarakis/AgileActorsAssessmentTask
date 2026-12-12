using System.Net.Http.Headers;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers.GitHub;

/// <summary>
/// Self-contained DI registration for the GitHub search provider: options (fail-fast), the typed
/// <see cref="HttpClient"/>, and the shared execution-pipeline wrapper. Adding a provider is one file
/// like this plus one line in <see cref="ProviderRegistration"/> (ADR-0012).
/// </summary>
public static class GitHubRegistration
{
    public static IServiceCollection AddGitHubProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GitHubOptions>()
            .Bind(configuration.GetSection(GitHubOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // GitHub requires a User-Agent; the token is optional and only raises the rate limit.
        services.AddHttpClient<GitHubProvider>((serviceProvider, client) =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;
            var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
            client.BaseAddress = new Uri(baseUrl);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            if (!string.IsNullOrWhiteSpace(options.Token))
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
            }
        }).AddProviderResilienceAndLogging();

        // Wrap in the shared execution pipeline (cache → stats → fallback, ADR-0007). SearchAggregator
        // depends on IEnumerable<ISourceProvider>, so adding a provider needs no controller/aggregator change.
        services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
            sp.GetRequiredService<GitHubProvider>(),
            sp.GetRequiredService<ICacheService>(),
            sp.GetRequiredService<IStatsStore>(),
            sp.GetRequiredService<TimeProvider>()));

        return services;
    }
}
