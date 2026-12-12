using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using ApiAggregator.Api.BackgroundServices;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Features.Auth;
using ApiAggregator.Api.Features.Meta;
using ApiAggregator.Api.Features.Location;
using ApiAggregator.Api.Features.Search;
using ApiAggregator.Api.Infrastructure.Caching;
using ApiAggregator.Api.Infrastructure.Logging;
using ApiAggregator.Api.Infrastructure.Pipeline;
using ApiAggregator.Api.Infrastructure.Resilience;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.GitHub;
using ApiAggregator.Api.Providers.NewsApi;
using ApiAggregator.Api.Providers.OpenWeatherMap;
using ApiAggregator.Api.Providers.Spotify;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// --- Serilog (concern 1: classic structured logging) ---
// Reads sinks/levels from the "Serilog" config section; FromLogContext + scope capture carry
// the per-request correlation id onto every event (ADR-0006).
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

builder.Services.AddOpenApi();

// --- Health checks (liveness probe at GET /health; see below) ---
builder.Services.AddHealthChecks();

// --- Shared services ---
builder.Services.AddSingleton(TimeProvider.System);

// --- Stats (thread-safe in-memory store; read by GET /api/stats) ---
// Thresholds are validated at startup; a missing/invalid Stats section fails fast (no defaults).
builder.Services.AddOptions<StatsOptions>()
    .Bind(builder.Configuration.GetSection(StatsOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<IStatsStore, InMemoryStatsStore>();

// --- Anomaly monitor (bonus; traceability row 14, ADR-0011) ---
// A hosted service that periodically logs a warning when a provider's recent-window average response
// time exceeds its overall average by more than the configured threshold. Settings are validated at
// startup; a missing/invalid AnomalyMonitor section fails fast (no defaults, no Enabled toggle).
builder.Services.AddOptions<AnomalyMonitorOptions>()
    .Bind(builder.Configuration.GetSection(AnomalyMonitorOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddHostedService<AnomalyMonitor>();

// --- Caching (in-memory; cuts redundant provider calls, TTL-bound fallback source — ADR-0007) ---
builder.Services.AddMemoryCache();
builder.Services.AddOptions<CacheOptions>()
    .Bind(builder.Configuration.GetSection(CacheOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<ICacheService, InMemoryCacheService>();

// --- Request/response logging (concerns 2 & 3) ---
builder.Services.AddOptions<RequestLoggingOptions>()
    .Bind(builder.Configuration.GetSection(RequestLoggingOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<RequestLoggingOptions>>().Value;
    var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
    return new BodyLoggingPolicy(options, environment.IsDevelopment());
});
builder.Services.AddTransient<ProviderLoggingHandler>();

// --- Resilience (transient-fault retry + timeout on provider HTTP calls — ADR-0007) ---
builder.Services.AddOptions<ResilienceOptions>()
    .Bind(builder.Configuration.GetSection(ResilienceOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// --- GitHub provider (typed HttpClient) ---
// GitHub requires a User-Agent; the token is optional and only raises the rate limit.
builder.Services.AddOptions<GitHubOptions>()
    .Bind(builder.Configuration.GetSection(GitHubOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
var gitHubClient = builder.Services.AddHttpClient<GitHubProvider>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<GitHubOptions>>().Value;
    var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    if (!string.IsNullOrWhiteSpace(options.Token))
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
    }
});
// Resilience is registered first so it sits OUTSIDE the logging handler: each retry re-enters the
// logging handler and is logged as its own attempt (ADR-0006/0007).
gitHubClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
gitHubClient.AddHttpMessageHandler<ProviderLoggingHandler>();

// --- NewsAPI provider (typed HttpClient) ---
// The API key is sent as the X-Api-Key header (never the query string) so it stays out of the
// full-URL lines emitted by the provider logging handler. The key is required — a missing key
// fails startup (NewsAPI is unusable without it), unlike GitHub's optional token.
builder.Services.AddOptions<NewsApiOptions>()
    .Bind(builder.Configuration.GetSection(NewsApiOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
var newsApiClient = builder.Services.AddHttpClient<NewsApiProvider>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<NewsApiOptions>>().Value;
    var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
    client.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
});
// Same handler order as GitHub: resilience OUTSIDE the logging handler so each retry is logged.
newsApiClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
newsApiClient.AddHttpMessageHandler<ProviderLoggingHandler>();

// --- Spotify provider (client-credentials OAuth) ---
// Client id/secret are required (the music source is unusable without them) — missing values fail
// startup. The bearer token is fetched + cached by SpotifyTokenProvider (singleton) and attached by
// SpotifyAuthHandler on the search client; see ADR-0008.
builder.Services.AddOptions<SpotifyOptions>()
    .Bind(builder.Configuration.GetSection(SpotifyOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<ISpotifyTokenProvider, SpotifyTokenProvider>();
builder.Services.AddTransient<SpotifyAuthHandler>();

// Named client for the token endpoint: base address + HTTP Basic (client id/secret).
var spotifyAccountsClient = builder.Services.AddHttpClient(SpotifyTokenProvider.AccountsClientName, (serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<SpotifyOptions>>().Value;
    var accountsUrl = options.AccountsUrl.EndsWith('/') ? options.AccountsUrl : options.AccountsUrl + "/";
    client.BaseAddress = new Uri(accountsUrl);
    var basic = Convert.ToBase64String(
        System.Text.Encoding.UTF8.GetBytes($"{options.ClientId}:{options.ClientSecret}"));
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
});
spotifyAccountsClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
spotifyAccountsClient.AddHttpMessageHandler<ProviderLoggingHandler>();

// Typed search client: base address; bearer attached by SpotifyAuthHandler (innermost handler).
var spotifyClient = builder.Services.AddHttpClient<SpotifyProvider>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<SpotifyOptions>>().Value;
    var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
    client.BaseAddress = new Uri(baseUrl);
});
spotifyClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
spotifyClient.AddHttpMessageHandler<ProviderLoggingHandler>();
spotifyClient.AddHttpMessageHandler<SpotifyAuthHandler>();

// --- OpenWeatherMap provider (location-only; typed HttpClient) ---
// The API key is OpenWeatherMap's required 'appid' query parameter (no header option exists), so the
// provider appends it to the URL — it is required, so a missing key fails startup (ADR-0009). Same
// handler order as the search providers: resilience OUTSIDE the logging handler so each retry is
// logged. The ILocationProvider wrapping + location endpoint land in Plan 05 step 2.
builder.Services.AddOptions<OpenWeatherMapOptions>()
    .Bind(builder.Configuration.GetSection(OpenWeatherMapOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
var openWeatherMapClient = builder.Services.AddHttpClient<OpenWeatherMapProvider>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<OpenWeatherMapOptions>>().Value;
    var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
});
openWeatherMapClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
openWeatherMapClient.AddHttpMessageHandler<ProviderLoggingHandler>();

// --- NewsAPI location provider (reuses NewsApiOptions; its own typed HttpClient) ---
// The news section of the location dashboard. Same NewsAPI credentials/base URL as the search
// provider (bound from the already-registered NewsApiOptions), its own typed client with the same
// handler order. Key via the X-Api-Key header so it stays out of logged URLs.
var newsApiLocationClient = builder.Services.AddHttpClient<NewsApiLocationProvider>((serviceProvider, client) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<NewsApiOptions>>().Value;
    var baseUrl = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ApiAggregator/1.0");
    client.DefaultRequestHeaders.Add("X-Api-Key", options.ApiKey);
});
newsApiLocationClient.AddResilienceHandler("provider-http", (pipeline, context) =>
    ProviderResiliencePipeline.Configure(
        pipeline, context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value));
newsApiLocationClient.AddHttpMessageHandler<ProviderLoggingHandler>();

// Wrap every provider in the shared execution pipeline (cache → stats → fallback, ADR-0007).
// SearchAggregator depends on IEnumerable<ISourceProvider>, so this needs no controller/aggregator change.
builder.Services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
    sp.GetRequiredService<GitHubProvider>(),
    sp.GetRequiredService<ICacheService>(),
    sp.GetRequiredService<IStatsStore>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
    sp.GetRequiredService<NewsApiProvider>(),
    sp.GetRequiredService<ICacheService>(),
    sp.GetRequiredService<IStatsStore>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddTransient<ISourceProvider>(sp => new ResilientCachingProvider(
    sp.GetRequiredService<SpotifyProvider>(),
    sp.GetRequiredService<ICacheService>(),
    sp.GetRequiredService<IStatsStore>(),
    sp.GetRequiredService<TimeProvider>()));

// Wrap every location provider in the location pipeline (cache → stats → fallback, ADR-0009).
// LocationAggregator depends on IEnumerable<ILocationProvider>, so adding a section needs no
// controller/aggregator change.
builder.Services.AddTransient<ILocationProvider>(sp => new ResilientCachingLocationProvider(
    sp.GetRequiredService<OpenWeatherMapProvider>(),
    sp.GetRequiredService<ICacheService>(),
    sp.GetRequiredService<IStatsStore>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddTransient<ILocationProvider>(sp => new ResilientCachingLocationProvider(
    sp.GetRequiredService<NewsApiLocationProvider>(),
    sp.GetRequiredService<ICacheService>(),
    sp.GetRequiredService<IStatsStore>(),
    sp.GetRequiredService<TimeProvider>()));

// --- Search feature ---
builder.Services.AddScoped<ISearchAggregator, SearchAggregator>();

// --- Location feature ---
builder.Services.AddScoped<ILocationAggregator, LocationAggregator>();

// --- JWT authentication (committed scope; ADR-0010) ---
// The three /api/* data endpoints are protected with [Authorize]; POST /api/auth/token is the one
// public issuer. Validation is stateless (signature + issuer/audience/lifetime on every request;
// no stored token state). SigningKey and the Users passwords are secrets (user-secrets / env);
// a missing signing key, a key too short for HS256, or an empty user list fails startup (row 13).
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddScoped<ITokenService, TokenService>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();
// Build the validation parameters from the same validated JwtOptions (single source of truth),
// not a second config read. ClockSkew is tightened from the 5-minute default so expiry is meaningful.
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
    {
        var jwt = jwtOptions.Value;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ClockSkew = TimeSpan.FromSeconds(30),
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

// Concern 2: must run first so it wraps the whole pipeline and establishes the correlation id.
app.UseMiddleware<RequestResponseLoggingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// Authentication then authorization, after routing and before the endpoints. The request/response
// logging middleware above stays outermost so even a 401 is logged with its correlation id. Only the
// three data controllers carry [Authorize]; everything else (the token endpoint, "/", "/health")
// stays public (ADR-0010).
app.UseAuthentication();
app.UseAuthorization();

// Public landing page + liveness probe. Both are deliberately anonymous: the /api/* data endpoints
// carry [Authorize], but these sit outside the controllers so a browser/monitor can reach them
// without a token. The welcome page only advertises the OpenAPI link when it is actually mapped
// (dev-only), so it never points at a 404.
var appVersion = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
// Rendered once: the template and both substitutions are fixed for the lifetime of the process.
var homeHtml = HomePage.Render(app.Environment.ContentRootPath, appVersion, app.Environment.IsDevelopment());
app.MapGet("/", () => Results.Content(homeHtml, "text/html"))
    .ExcludeFromDescription();
app.MapHealthChecks("/health");

app.MapControllers();

app.Run();

// Exposed so integration tests can use WebApplicationFactory<Program> in later slices.
public partial class Program;
