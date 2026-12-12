using ApiAggregator.Api.BackgroundServices;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Logging;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Infrastructure;

/// <summary>
/// Registers the cross-cutting infrastructure shared by every request and provider call: the clock,
/// the thread-safe stats store, the anomaly monitor, caching, request/response logging, and the
/// provider resilience options. These are plumbing rather than vertical slices, so they are grouped
/// here instead of being owned by a feature folder (ADR-0012).
/// </summary>
public static class InfrastructureRegistration
{
    public static IServiceCollection AddCrossCuttingInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        // Shared clock, injected everywhere time is read so tests can substitute a fake.
        services.AddSingleton(TimeProvider.System);

        // Stats (thread-safe in-memory store; read by GET /api/stats). Thresholds validated at startup;
        // a missing/invalid Stats section fails fast (no defaults).
        services.AddOptions<StatsOptions>()
            .Bind(configuration.GetSection(StatsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IStatsStore, InMemoryStatsStore>();

        // Anomaly monitor (bonus; traceability row 14, ADR-0011). A hosted service that logs a warning
        // when a provider's recent-window average response time exceeds its overall average by more
        // than the configured threshold. Settings validated at startup (no defaults, no Enabled toggle).
        services.AddOptions<AnomalyMonitorOptions>()
            .Bind(configuration.GetSection(AnomalyMonitorOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHostedService<AnomalyMonitor>();

        // Caching (in-memory; cuts redundant provider calls + TTL-bound fallback source — ADR-0007).
        services.AddMemoryCache();
        services.AddOptions<CacheOptions>()
            .Bind(configuration.GetSection(CacheOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<ICacheService, InMemoryCacheService>();

        // Request/response logging (concerns 2 & 3). The body-logging policy resolves the toggle
        // against the environment when unset (ADR-0006).
        services.AddOptions<RequestLoggingOptions>()
            .Bind(configuration.GetSection(RequestLoggingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<RequestLoggingOptions>>().Value;
            var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
            return new BodyLoggingPolicy(options, environment.IsDevelopment());
        });
        services.AddTransient<ProviderLoggingHandler>();

        // Resilience options consumed by every provider's HTTP pipeline (ADR-0007). The pipeline itself
        // is wired per-client by AddProviderResilienceAndLogging.
        services.AddOptions<ResilienceOptions>()
            .Bind(configuration.GetSection(ResilienceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
