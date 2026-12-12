namespace ApiAggregator.Api.Features.Search;

/// <summary>DI registration for the search feature (owned by the slice; ADR-0012).</summary>
public static class SearchRegistration
{
    public static IServiceCollection AddSearchFeature(this IServiceCollection services)
    {
        services.AddScoped<ISearchAggregator, SearchAggregator>();
        return services;
    }
}
