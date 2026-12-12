namespace ApiAggregator.Api.Features.Location;

/// <summary>DI registration for the location feature (owned by the slice; ADR-0012).</summary>
public static class LocationRegistration
{
    public static IServiceCollection AddLocationFeature(this IServiceCollection services)
    {
        services.AddScoped<ILocationAggregator, LocationAggregator>();
        return services;
    }
}
