using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Features.Search;
using ApiAggregator.Api.Providers;
using ApiAggregator.Api.Providers.GitHub;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

builder.Services.AddOpenApi();

// --- Shared services ---
builder.Services.AddSingleton(TimeProvider.System);

// --- GitHub provider (typed HttpClient) ---
// GitHub requires a User-Agent; the token is optional and only raises the rate limit.
builder.Services.Configure<GitHubOptions>(
    builder.Configuration.GetSection(GitHubOptions.SectionName));
builder.Services.AddHttpClient<GitHubProvider>((serviceProvider, client) =>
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
builder.Services.AddTransient<ISourceProvider>(sp => sp.GetRequiredService<GitHubProvider>());

// --- Search feature ---
builder.Services.AddScoped<ISearchAggregator, SearchAggregator>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.MapControllers();

app.Run();

// Exposed so integration tests can use WebApplicationFactory<Program> in later slices.
public partial class Program;
