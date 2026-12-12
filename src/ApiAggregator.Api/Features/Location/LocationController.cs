using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Features.Location;

/// <summary>Composite location dashboard across the aggregated location sources.</summary>
[ApiController]
[Authorize]
[Route("api/aggregate")]
public sealed class LocationController : ControllerBase
{
    private readonly ILocationAggregator _aggregator;

    public LocationController(ILocationAggregator aggregator) => _aggregator = aggregator;

    /// <summary><c>GET /api/aggregate/location</c> — fan out to weather + news, compose named sections.</summary>
    [HttpGet("location")]
    [ProducesResponseType(typeof(LocationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<LocationResponse>> Location(
        [FromQuery] LocationRequest request, CancellationToken cancellationToken)
    {
        var hasCity = !string.IsNullOrWhiteSpace(request.City);
        var hasCoordinates = request.Lat is not null && request.Lon is not null;
        if (!hasCity && !hasCoordinates)
        {
            return BadRequest("Provide 'city', or both 'lat' and 'lon'.");
        }

        var response = await _aggregator.AggregateAsync(request, cancellationToken);
        return Ok(response);
    }
}
