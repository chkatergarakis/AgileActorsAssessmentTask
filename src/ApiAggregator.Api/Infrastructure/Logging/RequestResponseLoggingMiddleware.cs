using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http.Extensions;

namespace ApiAggregator.Api.Infrastructure.Logging;

/// <summary>
/// Concern 2 — logs every inbound API request and its response: HTTP method + <b>full URL</b>,
/// response status code and elapsed time, plus a per-request <b>correlation id</b> pushed into
/// a log scope so every event in the request (application logs and provider logs alike) carries
/// it. <b>Headers are never logged</b>, which removes any risk of leaking the JWT bearer. Bodies
/// are logged only when <see cref="BodyLoggingPolicy.IncludeApiBodies"/> is on — when off, the
/// response stream is left untouched so there is zero buffering overhead (ADR-0006).
/// </summary>
public sealed class RequestResponseLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestResponseLoggingMiddleware> _logger;
    private readonly BodyLoggingPolicy _bodyPolicy;

    public RequestResponseLoggingMiddleware(
        RequestDelegate next,
        ILogger<RequestResponseLoggingMiddleware> logger,
        BodyLoggingPolicy bodyPolicy)
    {
        _next = next;
        _logger = logger;
        _bodyPolicy = bodyPolicy;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = Guid.NewGuid().ToString("N");
        context.Response.Headers[CorrelationId.HeaderName] = correlationId;

        // A scope (not a direct log property) so the id flows to EVERY event in the request —
        // including the provider DelegatingHandler's logs — via the shared scope provider.
        using (_logger.BeginScope(new Dictionary<string, object> { [CorrelationId.PropertyName] = correlationId }))
        {
            var method = context.Request.Method;
            var url = context.Request.GetDisplayUrl();
            var stopwatch = Stopwatch.StartNew();

            if (_bodyPolicy.IncludeApiBodies)
            {
                var requestBody = await ReadRequestBodyAsync(context.Request);
                _logger.LogInformation(
                    "HTTP request {Method} {Url} body={RequestBody}", method, url, _bodyPolicy.Truncate(requestBody));

                await InvokeCapturingResponseAsync(context, method, url, stopwatch);
            }
            else
            {
                _logger.LogInformation("HTTP request {Method} {Url}", method, url);
                try
                {
                    await _next(context);
                }
                finally
                {
                    stopwatch.Stop();
                    _logger.LogInformation(
                        "HTTP response {Method} {Url} -> {StatusCode} in {ElapsedMs}ms",
                        method, url, context.Response.StatusCode, stopwatch.ElapsedMilliseconds);
                }
            }
        }
    }

    /// <summary>Runs the pipeline with the response buffered so the body can be logged, then
    /// copies the buffer back to the real response stream so the caller still receives it.</summary>
    private async Task InvokeCapturingResponseAsync(
        HttpContext context, string method, string url, Stopwatch stopwatch)
    {
        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();

            buffer.Position = 0;
            var responseBody = await new StreamReader(buffer, Encoding.UTF8, leaveOpen: true).ReadToEndAsync();
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody);
            context.Response.Body = originalBody;

            _logger.LogInformation(
                "HTTP response {Method} {Url} -> {StatusCode} in {ElapsedMs}ms body={ResponseBody}",
                method, url, context.Response.StatusCode, stopwatch.ElapsedMilliseconds, _bodyPolicy.Truncate(responseBody));
        }
    }

    private static async Task<string> ReadRequestBodyAsync(HttpRequest request)
    {
        request.EnableBuffering();
        using var reader = new StreamReader(
            request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        request.Body.Position = 0;
        return body;
    }
}
