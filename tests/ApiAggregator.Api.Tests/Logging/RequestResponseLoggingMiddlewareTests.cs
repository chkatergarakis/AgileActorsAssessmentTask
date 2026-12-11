using System.Text;
using System.Text.RegularExpressions;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Logging;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ApiAggregator.Api.Tests.Logging;

public sealed class RequestResponseLoggingMiddlewareTests
{
    private const string ResponseText = "response-body";

    private static DefaultHttpContext BuildContext(Stream responseBody, string? requestBody = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("localhost");
        context.Request.Path = "/api/aggregate/search";
        context.Request.QueryString = new QueryString("?query=x");
        if (requestBody is not null)
        {
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(requestBody));
        }

        context.Response.Body = responseBody;
        return context;
    }

    private static RequestResponseLoggingMiddleware Build(
        CapturingLogger<RequestResponseLoggingMiddleware> logger, bool includeBodies, int maxBodyChars = 4096)
    {
        RequestDelegate next = async ctx =>
        {
            ctx.Response.StatusCode = 200;
            await ctx.Response.WriteAsync(ResponseText);
        };
        var policy = new BodyLoggingPolicy(
            new RequestLoggingOptions { IncludeApiBodies = includeBodies, MaxBodyChars = maxBodyChars },
            isDevelopment: false);
        return new RequestResponseLoggingMiddleware(next, logger, policy);
    }

    [Fact]
    public async Task Logs_request_and_response_with_method_full_url_status_and_elapsed()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var context = BuildContext(new MemoryStream());

        await Build(logger, includeBodies: false).InvokeAsync(context);

        var request = Assert.Single(logger.Entries, e => e.Message.StartsWith("HTTP request"));
        Assert.Equal("GET", request.Properties["Method"]);
        Assert.Equal("https://localhost/api/aggregate/search?query=x", request.Properties["Url"]!.ToString());

        var response = Assert.Single(logger.Entries, e => e.Message.StartsWith("HTTP response"));
        Assert.Equal(200, response.Properties["StatusCode"]);
        Assert.True(response.Properties.ContainsKey("ElapsedMs"));
    }

    [Fact]
    public async Task Sets_correlation_header_and_stamps_every_log_with_the_same_id()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var context = BuildContext(new MemoryStream());

        await Build(logger, includeBodies: false).InvokeAsync(context);

        var header = context.Response.Headers[CorrelationId.HeaderName].ToString();
        Assert.Matches(new Regex("^[0-9a-f]{32}$"), header);
        Assert.All(logger.Entries, e => Assert.Equal(header, e.Properties[CorrelationId.PropertyName]));
    }

    [Fact]
    public async Task Never_logs_request_headers()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var context = BuildContext(new MemoryStream());
        context.Request.Headers.Authorization = "Bearer top-secret-jwt";

        await Build(logger, includeBodies: true).InvokeAsync(context);

        Assert.All(logger.Entries, e => Assert.DoesNotContain("top-secret-jwt", e.Message));
        Assert.All(logger.Entries, e => Assert.DoesNotContain(
            e.Properties.Values, v => v?.ToString()?.Contains("top-secret-jwt") == true));
    }

    [Fact]
    public async Task Body_logging_off_delivers_response_and_omits_body_properties()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var responseBody = new MemoryStream();
        var context = BuildContext(responseBody, requestBody: "request-body");

        await Build(logger, includeBodies: false).InvokeAsync(context);

        Assert.Equal(ResponseText, ReadAll(responseBody));
        Assert.All(logger.Entries, e => Assert.False(e.Properties.ContainsKey("RequestBody")));
        Assert.All(logger.Entries, e => Assert.False(e.Properties.ContainsKey("ResponseBody")));
    }

    [Fact]
    public async Task Body_logging_on_captures_bodies_and_still_delivers_response()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var responseBody = new MemoryStream();
        var context = BuildContext(responseBody, requestBody: "request-body");

        await Build(logger, includeBodies: true).InvokeAsync(context);

        var request = Assert.Single(logger.Entries, e => e.Message.StartsWith("HTTP request"));
        Assert.Equal("request-body", request.Properties["RequestBody"]);

        var response = Assert.Single(logger.Entries, e => e.Message.StartsWith("HTTP response"));
        Assert.Equal(ResponseText, response.Properties["ResponseBody"]);

        // Caller must still receive the untouched body.
        Assert.Equal(ResponseText, ReadAll(responseBody));
    }

    [Fact]
    public async Task Body_longer_than_limit_is_truncated()
    {
        var logger = new CapturingLogger<RequestResponseLoggingMiddleware>();
        var context = BuildContext(new MemoryStream());

        await Build(logger, includeBodies: true, maxBodyChars: 4).InvokeAsync(context);

        var response = Assert.Single(logger.Entries, e => e.Message.StartsWith("HTTP response"));
        var logged = response.Properties["ResponseBody"]!.ToString()!;
        Assert.StartsWith("resp", logged);
        Assert.Contains("truncated", logged);
    }

    private static string ReadAll(MemoryStream stream)
    {
        stream.Position = 0;
        return new StreamReader(stream, Encoding.UTF8).ReadToEnd();
    }
}
