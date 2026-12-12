namespace ApiAggregator.Api.Domain;

/// <summary>
/// Helpers for turning a <see cref="SourceStatus"/> into the lowercase string used in the
/// response's per-source status block (e.g. <c>ok</c>, <c>fallback</c>, <c>error</c>).
/// </summary>
public static class SourceStatusExtensions
{
    /// <summary>The enum value as its lowercase wire string (what the JSON response exposes).</summary>
    public static string ToWireString(this SourceStatus status) =>
        status.ToString().ToLowerInvariant();
}
