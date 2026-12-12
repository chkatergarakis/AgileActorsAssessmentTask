using ApiAggregator.Api.Features.Location;
using Microsoft.AspNetCore.Mvc;

namespace ApiAggregator.Api.Tests.Features;

public sealed class LocationControllerTests
{
    private sealed class StubAggregator : ILocationAggregator
    {
        public int Calls { get; private set; }

        public Task<LocationResponse> AggregateAsync(LocationRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new LocationResponse
            {
                City = request.City ?? $"{request.Lat},{request.Lon}",
                Weather = new WeatherSection { Status = "ok" },
                News = new NewsSection { Status = "ok", Headlines = [] },
            });
        }
    }

    private static LocationController Controller(StubAggregator aggregator) => new(aggregator);

    [Fact]
    public async Task Returns_400_when_neither_city_nor_coordinates_are_supplied()
    {
        var aggregator = new StubAggregator();
        var controller = Controller(aggregator);

        var result = await controller.Location(new LocationRequest(), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(0, aggregator.Calls);   // short-circuited before the aggregator
    }

    [Fact]
    public async Task Returns_200_for_a_city()
    {
        var aggregator = new StubAggregator();
        var controller = Controller(aggregator);

        var result = await controller.Location(new LocationRequest { City = "Athens" }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<LocationResponse>(ok.Value);
        Assert.Equal("Athens", body.City);
        Assert.Equal(1, aggregator.Calls);
    }

    [Fact]
    public async Task Returns_200_for_coordinates_without_a_city()
    {
        var aggregator = new StubAggregator();
        var controller = Controller(aggregator);

        var result = await controller.Location(
            new LocationRequest { Lat = 37.98, Lon = 23.73 }, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, aggregator.Calls);
    }
}
