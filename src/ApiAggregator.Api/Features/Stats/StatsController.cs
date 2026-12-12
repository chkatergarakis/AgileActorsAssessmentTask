using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Features.Stats;

/// <summary>Exposes the in-memory provider stats collected across requests.</summary>
[ApiController]
[Authorize]
[Route("api/stats")]
public sealed class StatsController : ControllerBase
{
    private readonly IStatsStore _stats;

    public StatsController(IStatsStore stats) => _stats = stats;

    /// <summary><c>GET /api/stats</c> — per-source total requests, average response time, and buckets.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(StatsResponse), StatusCodes.Status200OK)]
    public ActionResult<StatsResponse> Get()
    {
        var snapshot = _stats.Snapshot();

        var response = new StatsResponse
        {
            Sources = snapshot.Sources
                .Select(stat => new ProviderStatsDto
                {
                    Source = stat.Source,
                    TotalRequests = stat.TotalRequests,
                    AverageResponseMs = stat.AverageResponseMs,
                    Buckets = new PerformanceBucketsDto
                    {
                        Fast = stat.Fast,
                        Average = stat.Average,
                        Slow = stat.Slow,
                    },
                })
                .ToList(),
        };

        return Ok(response);
    }
}
