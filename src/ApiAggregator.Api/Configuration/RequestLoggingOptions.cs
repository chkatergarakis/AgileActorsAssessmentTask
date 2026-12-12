using System.ComponentModel.DataAnnotations;

namespace ApiAggregator.Api.Configuration;

/// <summary>
/// Controls the request/response (concern 2) and provider (concern 3) body logging.
/// Bound from the <c>RequestLogging</c> configuration section.
/// </summary>
/// <remarks>
/// The two <c>Include…Bodies</c> flags are nullable on purpose: when a flag is left unset
/// it defaults to <c>IHostEnvironment.IsDevelopment()</c> (bodies on in Debug/Development,
/// off in Release/Production). Either flag can be set explicitly to <c>true</c> to turn body
/// logging on in Production, or <c>false</c> to turn it off in Development. This
/// environment-defaulting is the single, documented exception to the project's
/// "no silent config fallback" rule (ADR-0006), scoped to these two flags only.
/// </remarks>
public sealed class RequestLoggingOptions
{
    public const string SectionName = "RequestLogging";

    /// <summary>Log inbound API request/response bodies. <c>null</c> ⇒ default by environment.</summary>
    public bool? IncludeApiBodies { get; init; }

    /// <summary>Log outbound provider request/response bodies. <c>null</c> ⇒ default by environment.</summary>
    public bool? IncludeProviderBodies { get; init; }

    /// <summary>
    /// Bodies longer than this many characters are truncated in the log. Required from config
    /// (no in-code default), validated at startup. The two <c>Include…Bodies</c> flags above are
    /// the deliberate exception: nullable, environment-defaulted, and intentionally not validated.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int MaxBodyChars { get; init; }
}
