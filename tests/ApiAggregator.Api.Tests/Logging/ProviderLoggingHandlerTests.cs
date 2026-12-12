using System.Net;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Logging;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging;

namespace ApiAggregator.Api.Tests.Logging;

public sealed class ProviderLoggingHandlerTests
{
    private const string Url = "https://api.github.com/search/repositories?q=aggregator";

    private static (ProviderLoggingHandler handler, CapturingLogger<ProviderLoggingHandler> logger) Build(
        FakeHttpMessageHandler inner, bool includeBodies)
    {
        var logger = new CapturingLogger<ProviderLoggingHandler>();
        var policy = new BodyLoggingPolicy(
            new RequestLoggingOptions { IncludeProviderBodies = includeBodies, MaxBodyChars = 4096 },
            isDevelopment: false);
        var handler = new ProviderLoggingHandler(logger, policy) { InnerHandler = inner };
        return (handler, logger);
    }

    private static Task<HttpResponseMessage> SendAsync(ProviderLoggingHandler handler, HttpRequestMessage request)
    {
        var invoker = new HttpMessageInvoker(handler);
        return invoker.SendAsync(request, CancellationToken.None);
    }

    [Fact]
    public async Task Logs_request_and_response_with_method_url_status_and_elapsed()
    {
        var (handler, logger) = Build(FakeHttpMessageHandler.Json("""{"total_count":0,"items":[]}"""), includeBodies: false);

        using var response = await SendAsync(handler, new HttpRequestMessage(HttpMethod.Get, Url));

        var request = Assert.Single(logger.Entries, e => e.Message.StartsWith("Provider request"));
        Assert.Equal(LogLevel.Information, request.Level);
        Assert.Equal(Url, request.Properties["Uri"]!.ToString());

        var responseEntry = Assert.Single(logger.Entries, e => e.Message.StartsWith("Provider response"));
        Assert.Equal(LogLevel.Information, responseEntry.Level);
        Assert.Equal(200, responseEntry.Properties["StatusCode"]);
        Assert.True(responseEntry.Properties.ContainsKey("ElapsedMs"));
    }

    [Fact]
    public async Task Non_success_response_is_logged_at_warning()
    {
        var (handler, logger) = Build(FakeHttpMessageHandler.Status(HttpStatusCode.InternalServerError), includeBodies: false);

        using var response = await SendAsync(handler, new HttpRequestMessage(HttpMethod.Get, Url));

        var responseEntry = Assert.Single(logger.Entries, e => e.Message.StartsWith("Provider response"));
        Assert.Equal(LogLevel.Warning, responseEntry.Level);
        Assert.Equal(500, responseEntry.Properties["StatusCode"]);
    }

    [Fact]
    public async Task Transport_failure_is_logged_at_error_and_rethrown()
    {
        var boom = new HttpRequestException("connection refused");
        var (handler, logger) = Build(FakeHttpMessageHandler.Throws(boom), includeBodies: false);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => SendAsync(handler, new HttpRequestMessage(HttpMethod.Get, Url)));

        var error = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Same(boom, error.Exception);
        Assert.Contains("failed", error.Message);
    }

    [Fact]
    public async Task Never_logs_request_headers()
    {
        var (handler, logger) = Build(FakeHttpMessageHandler.Json("{}"), includeBodies: true);
        var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Add("Authorization", "Bearer super-secret-token");

        using var response = await SendAsync(handler, request);

        Assert.All(logger.Entries, e => Assert.DoesNotContain("super-secret-token", e.Message));
        Assert.All(logger.Entries, e => Assert.DoesNotContain(
            e.Properties.Values, v => v?.ToString()?.Contains("super-secret-token") == true));
    }

    [Fact]
    public async Task Logs_response_body_when_enabled_and_leaves_content_readable()
    {
        const string body = """{"total_count":1,"items":[{"full_name":"a/b"}]}""";
        var (handler, logger) = Build(FakeHttpMessageHandler.Json(body), includeBodies: true);

        using var response = await SendAsync(handler, new HttpRequestMessage(HttpMethod.Get, Url));

        var responseEntry = Assert.Single(logger.Entries, e => e.Message.StartsWith("Provider response"));
        Assert.Equal(body, responseEntry.Properties["ResponseBody"]);
        // The provider that owns this client must still be able to read the (buffered) content.
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Does_not_log_body_when_disabled()
    {
        var (handler, logger) = Build(FakeHttpMessageHandler.Json("""{"items":[]}"""), includeBodies: false);

        using var response = await SendAsync(handler, new HttpRequestMessage(HttpMethod.Get, Url));

        Assert.All(logger.Entries, e => Assert.False(e.Properties.ContainsKey("ResponseBody")));
    }
}
