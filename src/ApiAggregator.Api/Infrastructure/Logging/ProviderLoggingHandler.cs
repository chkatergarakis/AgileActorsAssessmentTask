using System.Diagnostics;

namespace ApiAggregator.Api.Infrastructure.Logging;

/// <summary>
/// Concern 3 — a <see cref="DelegatingHandler"/> inserted into every provider's typed
/// <see cref="HttpClient"/> pipeline. Logs each outbound call's HTTP method + <b>full URL</b>,
/// and the response status code + elapsed time; a failed call (non-success status or a thrown
/// transport exception) is logged at Warning/Error. Because it lives in the shared HttpClient
/// pipeline, every current and future provider gets this for free with no per-provider code.
/// <b>Headers are never logged</b> (no GitHub token / Spotify secret leak). Bodies are logged
/// only when <see cref="BodyLoggingPolicy.IncludeProviderBodies"/> is on (ADR-0006).
/// </summary>
public sealed class ProviderLoggingHandler : DelegatingHandler
{
    private readonly ILogger<ProviderLoggingHandler> _logger;
    private readonly BodyLoggingPolicy _bodyPolicy;

    public ProviderLoggingHandler(ILogger<ProviderLoggingHandler> logger, BodyLoggingPolicy bodyPolicy)
    {
        _logger = logger;
        _bodyPolicy = bodyPolicy;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var logBodies = _bodyPolicy.IncludeProviderBodies;

        if (logBodies && request.Content is not null)
        {
            var requestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogInformation(
                "Provider request {Method} {Uri} body={RequestBody}",
                request.Method, request.RequestUri, _bodyPolicy.Truncate(requestBody));
        }
        else
        {
            _logger.LogInformation("Provider request {Method} {Uri}", request.Method, request.RequestUri);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            stopwatch.Stop();

            var level = response.IsSuccessStatusCode ? LogLevel.Information : LogLevel.Warning;

            // ReadAsStringAsync buffers the content, so the provider's own deserialization still works.
            if (logBodies && response.Content is not null)
            {
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.Log(level,
                    "Provider response {Uri} -> {StatusCode} in {ElapsedMs}ms body={ResponseBody}",
                    request.RequestUri, (int)response.StatusCode, stopwatch.ElapsedMilliseconds, _bodyPolicy.Truncate(responseBody));
            }
            else
            {
                _logger.Log(level,
                    "Provider response {Uri} -> {StatusCode} in {ElapsedMs}ms",
                    request.RequestUri, (int)response.StatusCode, stopwatch.ElapsedMilliseconds);
            }

            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stopwatch.Stop();
            _logger.LogError(ex,
                "Provider request {Uri} failed after {ElapsedMs}ms", request.RequestUri, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }
}
