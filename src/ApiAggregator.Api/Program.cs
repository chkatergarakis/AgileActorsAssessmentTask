using ApiAggregator.Api.Features.Auth;
using ApiAggregator.Api.Features.Location;
using ApiAggregator.Api.Features.Search;
using ApiAggregator.Api.Infrastructure;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Startup;

// Composition root. Each concern owns its own registration extension (ADR-0012); this file is a
// readable table of contents. See docs/design/architecture.md §2 for where each extension lives.
var builder = WebApplication.CreateBuilder(args);

builder.Host.UseApiAggregatorSerilog();

builder.Services
    .AddApiAggregatorCore()                               // controllers + JSON, OpenAPI, health checks
    .AddCrossCuttingInfrastructure(builder.Configuration) // clock, stats, anomaly monitor, cache, logging, resilience
    .AddSearchProviders(builder.Configuration)            // GitHub, NewsAPI, Spotify (each wrapped in the exec pipeline)
    .AddLocationProviders(builder.Configuration)          // OpenWeatherMap, NewsAPI-location (each wrapped)
    .AddSearchFeature()                                   // SearchAggregator → GET /api/aggregate/search
    .AddLocationFeature()                                 // LocationAggregator → GET /api/aggregate/location
    .AddJwtAuth(builder.Configuration);                   // POST /api/auth/token + [Authorize] on data endpoints

var app = builder.Build();

app.UseApiAggregatorPipeline();

app.Run();

// Exposed so integration tests can use WebApplicationFactory<Program>.
public partial class Program;
