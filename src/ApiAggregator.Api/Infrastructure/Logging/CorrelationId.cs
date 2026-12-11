namespace ApiAggregator.Api.Infrastructure.Logging;

/// <summary>Names for the per-request correlation id shared across all three logging concerns.</summary>
public static class CorrelationId
{
    /// <summary>Log-scope property name; enriched onto every event within a request.</summary>
    public const string PropertyName = "CorrelationId";

    /// <summary>Response header carrying the id back to the caller.</summary>
    public const string HeaderName = "X-Correlation-Id";
}
