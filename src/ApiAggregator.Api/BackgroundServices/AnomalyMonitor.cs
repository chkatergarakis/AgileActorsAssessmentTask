using ApiAggregator.Api.Configuration;
using ApiAggregator.Api.Infrastructure.Stats;
using Microsoft.Extensions.Options;

namespace ApiAggregator.Api.BackgroundServices;

/// <summary>
/// Bonus feature (brief; traceability row 14): a hosted service that periodically inspects the
/// in-memory stats and logs a warning for each provider whose average response time over the recent
/// window exceeds its overall average by more than the configured threshold (ADR-0011).
/// </summary>
/// <remarks>
/// The timer loop is intentionally thin: it only paces calls to <see cref="Evaluate"/>, which holds
/// the whole detection rule and is synchronous so it can be unit-tested without real time. The
/// <see cref="PeriodicTimer"/> is built from the injected <see cref="TimeProvider"/> for the same
/// reason. Anomalies are <b>logged only</b> — no endpoint, no persistence, no external transport.
/// </remarks>
public sealed partial class AnomalyMonitor : BackgroundService
{
    private readonly IStatsStore _stats;
    private readonly AnomalyMonitorOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AnomalyMonitor> _logger;

    public AnomalyMonitor(
        IStatsStore stats,
        IOptions<AnomalyMonitorOptions> options,
        TimeProvider timeProvider,
        ILogger<AnomalyMonitor> logger)
    {
        _stats = stats;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted(_options.WindowMinutes, _options.ThresholdPercent, _options.IntervalSeconds, _options.MinimumRequests);

        using var timer = new PeriodicTimer(_options.Interval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Evaluate();
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown — the host cancelled the stopping token.
        }
    }

    /// <summary>
    /// Inspects the stats once and logs a warning for each source whose recent-window average
    /// exceeds its overall average by more than the configured threshold. A source is flagged only
    /// when it has a positive overall average (guards no-data / divide-by-zero) and at least
    /// <see cref="AnomalyMonitorOptions.MinimumRequests"/> calls inside the window (noise guard).
    /// </summary>
    public void Evaluate()
    {
        var snapshot = _stats.WindowSnapshot(_options.Window);
        var factor = 1.0 + (_options.ThresholdPercent / 100.0);
        var flagged = 0;

        foreach (var source in snapshot.Sources)
        {
            if (source.OverallAverageMs <= 0 ||
                source.RecentRequests < _options.MinimumRequests ||
                source.RecentAverageMs <= source.OverallAverageMs * factor)
            {
                continue;
            }

            flagged++;
            var ratioPercent = (source.RecentAverageMs / source.OverallAverageMs - 1.0) * 100.0;
            LogAnomaly(
                source.Source,
                source.RecentAverageMs,
                source.OverallAverageMs,
                Math.Round(ratioPercent, 1),
                _options.WindowMinutes);
        }

        // Debug-level heartbeat: proves the timer is ticking without adding noise at Information.
        LogCheckCompleted(snapshot.Sources.Count, flagged);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Performance anomaly for source {Source}: recent avg {RecentAverageMs:F1}ms is " +
                  "{RatioPercent}% over overall avg {OverallAverageMs:F1}ms (window {WindowMinutes}m)")]
    private partial void LogAnomaly(
        string source, double recentAverageMs, double overallAverageMs, double ratioPercent, int windowMinutes);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Anomaly monitor started: window {WindowMinutes}m, threshold {ThresholdPercent}%, " +
                  "interval {IntervalSeconds}s, minimum {MinimumRequests} requests")]
    private partial void LogStarted(int windowMinutes, int thresholdPercent, int intervalSeconds, int minimumRequests);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Debug,
        Message = "Anomaly check: {SourceCount} source(s) evaluated, {FlaggedCount} flagged")]
    private partial void LogCheckCompleted(int sourceCount, int flaggedCount);
}
