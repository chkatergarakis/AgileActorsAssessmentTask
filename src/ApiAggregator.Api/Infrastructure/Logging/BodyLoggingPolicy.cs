using ApiAggregator.Api.Configuration;

namespace ApiAggregator.Api.Infrastructure.Logging;

/// <summary>
/// Resolves whether request/response bodies should be logged and truncates them to the
/// configured limit. An unset <see cref="RequestLoggingOptions.IncludeApiBodies"/> /
/// <see cref="RequestLoggingOptions.IncludeProviderBodies"/> defaults to the host environment
/// (on in Development, off in Production); an explicit value always wins (ADR-0006).
/// </summary>
/// <remarks>
/// Takes the development flag as a plain <see cref="bool"/> (not <c>IHostEnvironment</c>) so the
/// decision logic is trivially unit-testable; DI supplies the flag via
/// <c>IHostEnvironment.IsDevelopment()</c> where it is registered.
/// </remarks>
public sealed class BodyLoggingPolicy
{
    private const string TruncationMarker = "…[truncated]";

    private readonly RequestLoggingOptions _options;
    private readonly bool _isDevelopment;

    public BodyLoggingPolicy(RequestLoggingOptions options, bool isDevelopment)
    {
        _options = options;
        _isDevelopment = isDevelopment;
    }

    /// <summary>Whether inbound API request/response bodies should be logged (concern 2).</summary>
    public bool IncludeApiBodies => _options.IncludeApiBodies ?? _isDevelopment;

    /// <summary>Whether outbound provider request/response bodies should be logged (concern 3).</summary>
    public bool IncludeProviderBodies => _options.IncludeProviderBodies ?? _isDevelopment;

    /// <summary>Returns <paramref name="body"/> capped at <see cref="RequestLoggingOptions.MaxBodyChars"/>.</summary>
    public string Truncate(string body)
    {
        var max = _options.MaxBodyChars;
        if (max < 0 || body.Length <= max)
        {
            return body;
        }

        return string.Concat(body.AsSpan(0, max), TruncationMarker);
    }
}
