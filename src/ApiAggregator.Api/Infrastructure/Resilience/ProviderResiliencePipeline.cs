using ApiAggregator.Api.Configuration;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace ApiAggregator.Api.Infrastructure.Resilience;

/// <summary>
/// Builds the transient-fault pipeline applied to every provider's outbound HTTP calls: retry on
/// transient faults (5xx, 408, timeouts, connection failures — the <see cref="HttpRetryStrategyOptions"/>
/// defaults) with exponential backoff and jitter, wrapped by a per-attempt total timeout. Factored
/// out of <c>Program.cs</c> so the exact policy can be unit-tested directly (ADR-0007).
/// </summary>
public static class ProviderResiliencePipeline
{
    public static void Configure(ResiliencePipelineBuilder<HttpResponseMessage> builder, ResilienceOptions options)
    {
        builder
            .AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.RetryCount,
                Delay = TimeSpan.FromMilliseconds(options.BaseDelayMs),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
            })
            .AddTimeout(TimeSpan.FromSeconds(options.TimeoutSeconds));
    }
}
