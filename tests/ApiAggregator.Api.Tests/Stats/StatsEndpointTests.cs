using System.Net.Http.Json;
using ApiAggregator.Api.Features.Stats;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace ApiAggregator.Api.Tests.Stats;

/// <summary>
/// End-to-end shape of <c>GET /api/stats</c>: boots the real app (DI wiring, options validation,
/// routing, JSON serialisation), seeds the singleton store, then asserts the response body.
/// </summary>
public sealed class StatsEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public StatsEndpointTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task Get_stats_returns_recorded_per_source_shape()
    {
        // The store is a singleton, so recording via the app's provider is what the endpoint reads.
        var store = _factory.Services.GetRequiredService<IStatsStore>();
        store.Record("code", 50);   // fast
        store.Record("code", 150);  // average

        var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/stats");

        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<StatsResponse>();

        Assert.NotNull(payload);
        var code = Assert.Single(payload!.Sources, s => s.Source == "code");
        Assert.Equal(2, code.TotalRequests);
        Assert.Equal(100d, code.AverageResponseMs);
        Assert.Equal(1, code.Buckets.Fast);
        Assert.Equal(1, code.Buckets.Average);
        Assert.Equal(0, code.Buckets.Slow);
    }
}
