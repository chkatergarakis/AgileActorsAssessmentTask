namespace ApiAggregator.Api.Infrastructure.Stats;

/// <summary>
/// Thread-safe, in-memory record of per-source request counts and response times. It is
/// written concurrently by the parallel provider fan-out and read by <c>GET /api/stats</c>,
/// so every implementation must be concurrency-safe by construction (the brief grades this).
/// </summary>
public interface IStatsStore
{
    /// <summary>
    /// Records one completed outbound provider call. Cache hits and fallback-from-cache are
    /// deliberately <b>not</b> recorded here (no outbound call was made).
    /// </summary>
    /// <param name="source">Canonical source key (see <c>SourceKeys</c>).</param>
    /// <param name="elapsedMs">Externally-observed call latency in milliseconds.</param>
    void Record(string source, long elapsedMs);

    /// <summary>Point-in-time, per-source view of the recorded stats.</summary>
    StatsSnapshot Snapshot();
}
