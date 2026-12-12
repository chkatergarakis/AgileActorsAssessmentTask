using System.Net;
using System.Text;
using System.Threading;

namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Reusable test double for <see cref="HttpMessageHandler"/>: returns canned responses (or
/// throws) so provider tests never make live HTTP calls, and records the last request sent
/// so tests can assert how a provider built its URL.
/// </summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

    public FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        => _responder = responder;

    private int _callCount;

    public HttpRequestMessage? LastRequest { get; private set; }

    /// <summary>Number of requests sent through this handler (thread-safe; useful for "fetched once" assertions).</summary>
    public int CallCount => _callCount;

    /// <summary>Always returns the given JSON body with the given status code.</summary>
    public static FakeHttpMessageHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK)
        => new(_ => new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });

    /// <summary>Always returns the given status code with no meaningful body.</summary>
    public static FakeHttpMessageHandler Status(HttpStatusCode status)
        => new(_ => new HttpResponseMessage(status) { Content = new StringContent(string.Empty) });

    /// <summary>Always throws the given exception (simulates a transport failure).</summary>
    public static FakeHttpMessageHandler Throws(Exception exception)
        => new(_ => throw exception);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _callCount);
        LastRequest = request;
        return Task.FromResult(_responder(request));
    }
}
