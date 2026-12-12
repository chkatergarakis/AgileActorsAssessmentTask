using System.Text.Json;
using System.Text.Json.Serialization;
using ApiAggregator.Api.Features.Meta;
using ApiAggregator.Api.Infrastructure.Logging;
using Serilog;

namespace ApiAggregator.Api.Startup;

/// <summary>
/// Host-level composition helpers that are not owned by any feature slice: Serilog wiring, the core
/// web-host services (controllers/JSON/OpenAPI/health), and the HTTP middleware pipeline. Keeps
/// <c>Program.cs</c> a short, readable table of contents (ADR-0012).
/// </summary>
public static class HostingExtensions
{
    /// <summary>
    /// Serilog (concern 1: classic structured logging). Reads sinks/levels from the "Serilog" config
    /// section; <c>FromLogContext</c> + scope capture carry the per-request correlation id onto every
    /// event (ADR-0006).
    /// </summary>
    public static IHostBuilder UseApiAggregatorSerilog(this IHostBuilder host) =>
        host.UseSerilog((context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext());

    /// <summary>Core web-host services: controllers + camelCase enum JSON, OpenAPI, and health checks.</summary>
    public static IServiceCollection AddApiAggregatorCore(this IServiceCollection services)
    {
        services
            .AddControllers()
            .AddJsonOptions(options =>
                options.JsonSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

        services.AddOpenApi();
        services.AddHealthChecks(); // liveness probe mapped at GET /health by the pipeline below
        return services;
    }

    /// <summary>The HTTP middleware pipeline and endpoint mapping, in the required order.</summary>
    public static WebApplication UseApiAggregatorPipeline(this WebApplication app)
    {
        // Concern 2: must run first so it wraps the whole pipeline and establishes the correlation id.
        app.UseMiddleware<RequestResponseLoggingMiddleware>();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
        }

        app.UseHttpsRedirection();

        // Authentication then authorization, after routing and before the endpoints. The request/response
        // logging middleware above stays outermost so even a 401 is logged with its correlation id. Only
        // the three data controllers carry [Authorize]; the token endpoint, "/", "/health" stay public
        // (ADR-0010).
        app.UseAuthentication();
        app.UseAuthorization();

        // Public landing page + liveness probe. Both are deliberately anonymous: the /api/* data
        // endpoints carry [Authorize], but these sit outside the controllers so a browser/monitor can
        // reach them without a token. The welcome page only advertises the OpenAPI link when it is
        // actually mapped (dev-only), so it never points at a 404.
        var appVersion = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        // Rendered once: the template and both substitutions are fixed for the lifetime of the process.
        var homeHtml = HomePage.Render(app.Environment.ContentRootPath, appVersion, app.Environment.IsDevelopment());
        app.MapGet("/", () => Results.Content(homeHtml, "text/html"))
            .ExcludeFromDescription();
        app.MapHealthChecks("/health");

        app.MapControllers();
        return app;
    }
}
