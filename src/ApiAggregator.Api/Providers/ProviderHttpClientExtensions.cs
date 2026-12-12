using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Logging;
using ApiAggregator.Api.Infrastructure.Resilience;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Providers;

/// <summary>
/// Shared HTTP-client wiring applied to every provider's typed/named client: the transient-fault
/// resilience pipeline followed by the provider logging handler. Resilience is added <b>first</b> so
/// it sits <b>outside</b> the logging handler — each retry re-enters the logging handler and is logged
/// as its own attempt (ADR-0006/0007). Factored out of the per-provider registrations so the handler
/// order is defined once (ADR-0012).
/// </summary>
internal static class ProviderHttpClientExtensions
{
    /// <summary>Name of the per-client resilience pipeline (scoped to each client, so reuse is fine).</summary>
    public const string ResiliencePipelineName = "provider-http";

    public static IHttpClientBuilder AddProviderResilienceAndLogging(this IHttpClientBuilder builder)
    {
        builder.AddResilienceHandler(ResiliencePipelineName, (pipeline, context) =>
            ProviderResiliencePipeline.Configure(
                pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
        builder.AddHttpMessageHandler<ProviderLoggingHandler>();
        return builder;
    }
}
