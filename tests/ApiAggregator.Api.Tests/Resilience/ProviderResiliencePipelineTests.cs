using System.Net;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Resilience;
using Polly;

namespace ApiAggregator.Api.Tests.Resilience;

public sealed class ProviderResiliencePipelineTests
{
    [Fact]
    public async Task Retries_transient_failures_then_succeeds()
    {
        var options = new ResilienceOptions { RetryCount = 3, BaseDelayMs = 1, TimeoutSeconds = 10 };
        var builder = new ResiliencePipelineBuilder<HttpResponseMessage>();
        ProviderResiliencePipeline.Configure(builder, options);
        var pipeline = builder.Build();

        var calls = 0;
        var response = await pipeline.ExecuteAsync(_ =>
        {
            calls++;
            var status = calls < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK;
            return ValueTask.FromResult(new HttpResponseMessage(status));
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, calls); // two 503s retried, third attempt succeeded
    }

    [Fact]
    public async Task Gives_up_after_exhausting_retries()
    {
        var options = new ResilienceOptions { RetryCount = 2, BaseDelayMs = 1, TimeoutSeconds = 10 };
        var builder = new ResiliencePipelineBuilder<HttpResponseMessage>();
        ProviderResiliencePipeline.Configure(builder, options);
        var pipeline = builder.Build();

        var calls = 0;
        var response = await pipeline.ExecuteAsync(_ =>
        {
            calls++;
            return ValueTask.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, calls); // original attempt + 2 retries
    }
}
