using ApiAggregator.Api.BackgroundServices;
using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Stats;
using ApiAggregator.Api.Tests.TestHelpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.Tests.BackgroundServices;

/// <summary>
/// Exercises the anomaly-detection rule (ADR-0011, traceability row 14) directly via
/// <see cref="AnomalyMonitor.Evaluate"/>, feeding a crafted window snapshot through a stub store and
/// asserting the captured log. The timer loop is deliberately not driven — the rule is the unit.
/// </summary>
public sealed class AnomalyMonitorTests
{
    private static SourceWindowStats Source(
        string name, double recentAverageMs, double overallAverageMs, long recentRequests) =>
        new()
        {
            Source = name,
            RecentRequests = recentRequests,
            RecentAverageMs = recentAverageMs,
            OverallAverageMs = overallAverageMs,
        };

    // The anomaly warnings are the unit under test; Evaluate() also emits a Debug heartbeat on every
    // call (so operators can see the timer ticking), which these assertions deliberately exclude.
    private static IReadOnlyList<LogEntry> Anomalies(CapturingLogger<AnomalyMonitor> logger) =>
        logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();

    private static (AnomalyMonitor Monitor, CapturingLogger<AnomalyMonitor> Logger) CreateMonitor(
        int thresholdPercent = 50,
        int minimumRequests = 5,
        int windowMinutes = 5,
        params SourceWindowStats[] sources)
    {
        var logger = new CapturingLogger<AnomalyMonitor>();
        var options = Options.Create(new AnomalyMonitorOptions
        {
            WindowMinutes = windowMinutes,
            ThresholdPercent = thresholdPercent,
            IntervalSeconds = 60,
            MinimumRequests = minimumRequests,
        });
        var monitor = new AnomalyMonitor(
            new StubStatsStore(new WindowStatsSnapshot { Sources = sources }),
            options,
            TimeProvider.System,
            logger);
        return (monitor, logger);
    }

    [Fact]
    public void Logs_a_single_warning_when_recent_average_exceeds_overall_by_more_than_threshold()
    {
        // recent 300ms vs overall 100ms = 200% over, well past the 50% threshold.
        var (monitor, logger) = CreateMonitor(
            sources: Source("news", recentAverageMs: 300, overallAverageMs: 100, recentRequests: 10));

        monitor.Evaluate();

        var entry = Assert.Single(Anomalies(logger));
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal("news", entry.Properties["Source"]);
        Assert.Equal(200d, Assert.IsType<double>(entry.Properties["RatioPercent"]));
        Assert.Contains("news", entry.Message);
    }

    [Fact]
    public void Does_not_log_when_recent_average_is_within_the_threshold()
    {
        // recent 140ms vs overall 100ms = 40% over, below the 50% threshold.
        var (monitor, logger) = CreateMonitor(
            sources: Source("code", recentAverageMs: 140, overallAverageMs: 100, recentRequests: 10));

        monitor.Evaluate();

        Assert.Empty(Anomalies(logger));
    }

    [Fact]
    public void Does_not_log_when_recent_requests_are_below_the_minimum()
    {
        // Ratio is huge, but only 2 recent calls — the noise guard suppresses it.
        var (monitor, logger) = CreateMonitor(
            minimumRequests: 5,
            sources: Source("music", recentAverageMs: 900, overallAverageMs: 100, recentRequests: 2));

        monitor.Evaluate();

        Assert.Empty(Anomalies(logger));
    }

    [Fact]
    public void Does_not_log_when_there_is_no_overall_average()
    {
        // No historical data (overall 0) must not divide-by-zero or flag an anomaly.
        var (monitor, logger) = CreateMonitor(
            sources: Source("news", recentAverageMs: 300, overallAverageMs: 0, recentRequests: 10));

        monitor.Evaluate();

        Assert.Empty(Anomalies(logger));
    }

    [Fact]
    public void Flags_only_the_breaching_source_when_several_are_present()
    {
        var (monitor, logger) = CreateMonitor(
            sources:
            [
                Source("news", recentAverageMs: 300, overallAverageMs: 100, recentRequests: 10), // anomaly
                Source("code", recentAverageMs: 110, overallAverageMs: 100, recentRequests: 10), // healthy
            ]);

        monitor.Evaluate();

        var entry = Assert.Single(Anomalies(logger));
        Assert.Equal("news", entry.Properties["Source"]);
    }

    [Fact]
    public void Logs_a_debug_heartbeat_with_evaluated_and_flagged_counts_on_every_evaluation()
    {
        var (monitor, logger) = CreateMonitor(
            sources:
            [
                Source("news", recentAverageMs: 300, overallAverageMs: 100, recentRequests: 10), // anomaly
                Source("code", recentAverageMs: 110, overallAverageMs: 100, recentRequests: 10), // healthy
            ]);

        monitor.Evaluate();

        var heartbeat = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Debug);
        Assert.Equal(2, Assert.IsType<int>(heartbeat.Properties["SourceCount"]));
        Assert.Equal(1, Assert.IsType<int>(heartbeat.Properties["FlaggedCount"]));
    }

    /// <summary>Returns a fixed window snapshot; the cumulative <see cref="IStatsStore"/> surface is unused here.</summary>
    private sealed class StubStatsStore(WindowStatsSnapshot snapshot) : IStatsStore
    {
        public void Record(string source, long elapsedMs) { }

        public StatsSnapshot Snapshot() => new() { Sources = [] };

        public WindowStatsSnapshot WindowSnapshot(TimeSpan window) => snapshot;
    }
}
