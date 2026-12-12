using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Features.Search;

/// <summary>Unified keyword search across the aggregated sources.</summary>
[ApiController]
[Authorize]
[Route("api/aggregate")]
public sealed class SearchController : ControllerBase
{
    private readonly ISearchAggregator _aggregator;

    public SearchController(ISearchAggregator aggregator) => _aggregator = aggregator;

    /// <summary><c>GET /api/aggregate/search</c> — fan out, normalise, merge, sort/filter/page.</summary>
    [HttpGet("search")]
    [ProducesResponseType(typeof(SearchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SearchResponse>> Search(
        [FromQuery] SearchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return BadRequest("The 'query' parameter is required.");
        }

        var response = await _aggregator.AggregateAsync(request, cancellationToken);
        return Ok(response);
    }
}
