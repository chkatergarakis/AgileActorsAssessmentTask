# Plan 07 — Anomaly-logging background service

- Status: **Implemented** (2026-12-12). Build order slice 7 (`architecture.md` §5). The last
  *functional* slice; after it only the Plan 08 docs pass remains. Implements the one remaining bonus
  feature. Build clean (0 warnings); **+10 tests** (5 `AnomalyMonitorTests`, 4 window-math/concurrency
  cases in `InMemoryStatsStoreTests`, 1 `AnomalyMonitorOptionsValidationTests` `[Theory]`). ADR-0011
  accepted. Like Plan 06, the monitor reads the in-memory store (no external provider), so there is
  **no network-dependent live-verification follow-up**.
- Closes traceability row (see `architecture.md` §4): **row 14** — "(Bonus) Anomaly logging background
  service: 5-min avg >50% over overall avg → logs anomaly".
- Governing ADR: **ADR-0011** (rolling-window stats + anomaly monitor — *to be written with this slice*,
  `Proposed` → `Accepted`). Relies on **0005** (interface seam — the detection is behind a testable
  method, not buried in the hosted loop), **0006** (logging strategy — `LoggerMessage` source-gen,
  structured properties), and reuses the thread-safe stats store from Plan 03 (ADR-0007 pipeline feeds
  it). The *why* of the rolling-window data structure lives in ADR-0011; this doc is the *what next*.
- Committed scope: the brief lists anomaly logging as **optional** (`API_Aggregator_Assignment_II.md`
  lines 45–47, 64), but it is committed in this repo's build plan (row 14) and
  `BUSINESS_REQUIREMENTS.md` §5. This slice makes it real.

## Goal

Add a hosted `BackgroundService` that **periodically** inspects the in-memory stats and **logs a
warning** when an external provider's **average response time over the last 5 minutes exceeds its
overall average by more than 50%**. Verbatim brief wording
(`docs/reference/API_Aggregator_Assignment_II.md` lines 45–47):

> Implement a background service that periodically analyzes performance statistics and logs
> performance anomalies (e.g. when the average performance of an external API over the last 5 minutes
> is over 50% bigger than the average performance of the API).

The `5 minutes` window and the `50%` threshold are **indicative/tweakable** (same latitude the brief
grants the stats buckets), so both — plus the evaluation interval — are **configuration**, validated
fail-fast at startup (no in-code defaults; `CLAUDE.md` "no silent config fallback").

Anomalies are **logged only** — no endpoint, no persistence, no alerting transport. The log event is a
single structured `Warning` carrying the source, the recent average, the overall average, the ratio,
and the window, so it is greppable and assertable in tests.

## The core problem — the stats store has no time dimension yet

Today `ProviderStat` (`Infrastructure/Stats/ProviderStat.cs`) keeps only **cumulative** counters
(`_count`, `_totalElapsedMs`) mutated with `Interlocked`. That yields the **overall** average for free
but holds **nothing about *when*** calls happened, so "the last 5 minutes" cannot be computed from it.
This slice's central decision (→ ADR-0011) is **how** to add a bounded, concurrency-safe time dimension
**without disturbing** the existing lock-free cumulative counters or the `GET /api/stats` response
shape that `StatsEndpointTests` already asserts.

**Chosen design — per-minute buckets in a `ConcurrentDictionary`.** Each `ProviderStat` gains a
`ConcurrentDictionary<long, MinuteBucket>` keyed by the **minute epoch** of the call, where a
`MinuteBucket` holds `long Count` + `long TotalMs` mutated with `Interlocked`. `Record` does its
existing cumulative `Interlocked` adds **and** a `GetOrAdd(minute, …)` + bucket add. A windowed read
sums the buckets whose minute falls inside the window and prunes anything older. This is **lock-free
and concurrency-safe by construction** — the same `ConcurrentDictionary` + `Interlocked` pattern the
store already uses for sources — so the graded concurrency story stays intact, and memory is bounded
(≈ window-length minutes of tiny structs per source). Alternatives (unbounded timestamped-sample list;
CAS-reset fixed ring buffer; EMA approximation) are weighed and rejected in **ADR-0011**.

`Record` needs the current time to pick the minute bucket. The store does **not** currently hold a
`TimeProvider`; this slice injects `TimeProvider` into `InMemoryStatsStore`. **The `IStatsStore.Record`
signature does not change** — callers (the `ResilientCaching*` decorators) are untouched; the store
reads `GetUtcNow()` internally. `TimeProvider.System` is already a registered singleton (`Program.cs:47`).

## Seam introduced this slice (per ADR-0005)

- **Testable detection, thin loop.** The anomaly rule is a pure, synchronous method
  (e.g. `AnomalyMonitor.Evaluate()` or a static detector over a window snapshot) that reads the store,
  applies the threshold, and logs. `ExecuteAsync` is only a `PeriodicTimer`-driven loop that calls it.
  Tests exercise the detection method directly with a `FakeTimeProvider`; they never spin the real loop.
- **New read on the store.** `IStatsStore` gains a windowed read returning, per source, the
  recent-window average, the overall average, and the recent request count — leaving `Snapshot()`
  (the `GET /api/stats` shape) **unchanged**.
- **`AnomalyMonitorOptions`** — strongly-typed config bound from a new section, validated at startup
  (`ValidateDataAnnotations` + `ValidateOnStart`), mirroring `StatsOptions`.

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                    # CHANGE:
│                                                 #  - AddOptions<AnomalyMonitorOptions>().Bind(...)
│                                                 #    .ValidateDataAnnotations().ValidateOnStart()
│                                                 #  - AddHostedService<AnomalyMonitor>()
│                                                 #  (InMemoryStatsStore now also resolves TimeProvider,
│                                                 #   already registered — no extra registration needed)
├── appsettings.json                              # CHANGE: non-secret AnomalyMonitor section
│                                                 #   { WindowMinutes:5, ThresholdPercent:50,
│                                                 #     IntervalSeconds:60, MinimumRequests:N }
├── Configuration/
│   └── AnomalyMonitorOptions.cs                  # NEW: WindowMinutes (>0), ThresholdPercent (>0),
│                                                 #   IntervalSeconds (>0), MinimumRequests (>0);
│                                                 #   no in-code defaults (fail-fast)
├── Infrastructure/Stats/
│   ├── ProviderStat.cs                           # CHANGE: add ConcurrentDictionary<long,MinuteBucket>
│   │                                             #   keyed by minute epoch; Record(elapsedMs, bucket,
│   │                                             #   nowMinute) also updates the bucket; add a windowed
│   │                                             #   read (sum buckets in [since, now], prune older)
│   ├── IStatsStore.cs                            # CHANGE: add WindowSnapshot(TimeSpan window) read
│   │                                             #   (Record signature UNCHANGED)
│   ├── InMemoryStatsStore.cs                     # CHANGE: inject TimeProvider; Record computes the
│   │                                             #   minute from GetUtcNow(); implement WindowSnapshot
│   ├── StatsSnapshot.cs                          # UNCHANGED (GET /api/stats shape preserved)
│   └── WindowStatsSnapshot.cs                    # NEW: { Sources: [ {Source, RecentRequests,
│                                                 #   RecentAverageMs, OverallAverageMs} ] }
└── BackgroundServices/
    └── AnomalyMonitor.cs                         # NEW: BackgroundService; PeriodicTimer(TimeProvider)
                                                  #   loop → Evaluate(); LoggerMessage source-gen warn

tests/ApiAggregator.Api.Tests/
├── Stats/
│   └── InMemoryStatsStoreTests.cs                # CHANGE/ADD: windowed-read math; old buckets excluded;
│                                                 #   pruning; concurrent writes across minutes correct
├── BackgroundServices/
│   └── AnomalyMonitorTests.cs                    # NEW: detection happy path / within-threshold / guards
├── StartupConfigValidationTests.cs              # CHANGE: missing/zero AnomalyMonitor fields → throws
│                                                 #   (or a dedicated AnomalyMonitorOptionsValidationTests)
└── TestHelpers/
    ├── FakeTimeProvider.cs                        # REUSE: drive Record times + the window boundary
    ├── CapturingLogger.cs                         # REUSE: assert the anomaly Warning + its properties
    └── TestWebApplicationFactory.cs               # CHANGE: supply the AnomalyMonitor config so the host
                                                   #   boots (and the hosted service starts) in integration
```

> **Reuse existing helpers** (`CLAUDE.md` "reusable helpers"): drive time with the existing
> `TestHelpers/FakeTimeProvider.cs` and assert the log with `TestHelpers/CapturingLogger.cs` — do not
> add new time or logging doubles. Extend `TestWebApplicationFactory` with the new config section so the
> existing integration tests keep booting now that a hosted service is registered.

## The anomaly rule (exact detection semantics)

For each source in the windowed snapshot, flag an anomaly when **all** hold:

1. `OverallAverageMs > 0` — guards divide-by-zero / no-data.
2. `RecentRequests >= MinimumRequests` — a **noise guard**: a single slow call in an otherwise-idle
   5-minute window must not raise a spurious anomaly. This is a deliberate, documented design choice
   (not in the brief); record it in ADR-0011. Keep the configured minimum small.
3. `RecentAverageMs > OverallAverageMs * (1 + ThresholdPercent / 100.0)` — strictly greater than
   "50% bigger", matching the brief's "over 50% bigger".

On a flag, log **one** `Warning` per breaching source per evaluation, with structured properties:
`source`, `recentAverageMs`, `overallAverageMs`, `ratioPercent` (how much bigger), `windowMinutes`.
Non-breaching sources log nothing (avoid log spam). Optionally emit a single `Debug`/`Information`
"evaluated N sources, 0 anomalies" line per tick for traceability — keep it quiet at `Information`.

## Technical decisions specific to this slice

- **`PeriodicTimer` constructed with the injected `TimeProvider`** (.NET 10) for the loop, so the
  cadence is fake-clock-driven and the loop is cancellation-correct via the `stoppingToken`. The
  **detection** is a separate synchronous method so tests never depend on real wall-clock timing.
- **Minute-granularity buckets.** The window is expressed in whole minutes (brief says "5 minutes");
  bucketing by minute keeps the structure tiny and the math obvious. Sub-minute precision is
  unnecessary for a 5-minute anomaly window and is called out as a deliberate limit in ADR-0011.
- **Prune on read against the requested window** (plus a generous constant memory cap on write as a
  pure bound, not a behavioural default) so idle sources cannot accumulate unbounded buckets. The cap
  is a memory guard, **not** a config fallback — note the distinction in ADR-0011.
- **`Record` stays O(1) and lock-free.** The added work is one `GetOrAdd` + two `Interlocked.Add`s on a
  `MinuteBucket`; no lock is introduced, preserving the Plan-03 concurrency guarantee (row 11).
- **`GET /api/stats` is untouched.** `Snapshot()`/`StatsSnapshot`/`SourceStats` do not change; the
  windowed data is a *separate* read used only by the monitor. No existing stats test should need edits
  beyond the store's constructor now taking a `TimeProvider`.
- **Fail-fast, no fallback.** Missing or zero `WindowMinutes` / `ThresholdPercent` / `IntervalSeconds`
  / `MinimumRequests` → startup throws via `ValidateOnStart`. No `Enabled` toggle with a silent default;
  the monitor is always on once configured (consistent with `CLAUDE.md` and row 13).
- **Cache hits / fallback-from-cache remain unrecorded.** The monitor inherits the store's existing
  semantics (only real outbound calls are recorded), so the window reflects live provider latency only.

## Explicitly out of scope for this slice (lands later)

- README "anomaly monitor" section, config-guide rows for the new settings, and any Postman artifact
  → **Plan 08** docs pass. (This slice may add a one-line note; the full docs sweep is Plan 08.)
- An anomaly *endpoint*, persistence of anomalies, or any external alert transport (email/Slack/metrics)
  — brief requires logging only.
- Sub-minute precision, per-endpoint (vs per-source) windows, or configurable per-source thresholds.

## Test plan

Mock all HTTP as before; never hit live providers. Drive time with `FakeTimeProvider` and assert the
log via `CapturingLogger`.

1. **Window math — recent vs overall.** Record calls at controlled fake times; `WindowSnapshot(5 min)`
   returns the correct `RecentAverageMs` (last-5-min only), `OverallAverageMs` (all time), and
   `RecentRequests`. Calls older than the window are excluded from the recent figures but still count
   toward the overall average.
2. **Pruning / bounded memory.** After advancing the clock well past the window, a windowed read drops
   the stale buckets; bucket count stays bounded.
3. **Concurrency.** N parallel `Record` calls spread across minute boundaries → recent + overall totals
   are exact (no lost updates), proving the per-minute buckets are concurrency-safe.
4. **Detection — anomaly.** Overall avg established, then recent avg driven >50% above it with
   `RecentRequests >= MinimumRequests` → exactly **one** `Warning` logged for that source with the
   expected structured properties.
5. **Detection — within threshold.** Recent avg ≤ 50% above overall → **no** anomaly logged.
6. **MinimumRequests guard.** Recent avg far above overall but `RecentRequests < MinimumRequests` →
   **no** anomaly (noise guard).
7. **No-data / zero overall.** Source with zero overall average or no recent calls → no anomaly, no
   divide-by-zero.
8. **Multiple sources.** Two sources, only one breaching → exactly the breaching one is flagged.
9. **Fail-fast config.** Missing/zero `WindowMinutes`, `ThresholdPercent`, `IntervalSeconds`, or
   `MinimumRequests` → host start throws (`ValidateOnStart`).
10. **(Optional) loop wiring.** With `FakeTimeProvider` advanced by `IntervalSeconds`, the hosted
    service invokes `Evaluate` (assert via the captured log or a spy seam) — only if it stays
    deterministic; the detection method is the primary unit under test.

## Acceptance criteria

- `dotnet build` (0 warnings) and `dotnet test` succeed; every prior test stays green (the only
  forced edit to existing stats tests is `InMemoryStatsStore`'s new `TimeProvider` constructor arg).
- With a provider whose last-5-min average exceeds its overall average by >50% (and ≥ `MinimumRequests`
  recent calls), the monitor logs exactly one structured `Warning` naming the source and both averages;
  within-threshold or sub-minimum-sample cases log nothing.
- `GET /api/stats` output is byte-for-byte unchanged by this slice.
- Omitting any required `AnomalyMonitor` setting makes startup throw (fail-fast, no default).
- The only edits outside new files are `Program.cs` (options + `AddHostedService`), `appsettings.json`
  (non-secret `AnomalyMonitor` section), the `Infrastructure/Stats` additions (buckets + windowed read +
  `TimeProvider` injection), and the test host/stats-test updates.

## Verification

```
dotnet build
dotnet test
dotnet run --project src/ApiAggregator.Api
# Drive a few searches so a provider records calls, then let one provider's recent latency spike
# (e.g. a slow/flaky provider). Within one IntervalSeconds tick the console shows a Warning like:
#   "Performance anomaly for source {source}: recent avg {recentAverageMs}ms is {ratioPercent}% over
#    overall avg {overallAverageMs}ms (window {windowMinutes}m)"
# Confirm no anomaly line appears for steady providers.
```

## Follow-ups (after the slice lands)

- Update `architecture.md` §5 build-order line 7 status and §4 traceability **row 14** to "done".
- Write **ADR-0011** (rolling-window stats + anomaly monitor) and mark it `Accepted`: the per-minute
  `ConcurrentDictionary` bucket design and why (lock-free, bounded, TimeProvider-driven), alternatives
  rejected, minute-granularity limit, the `MinimumRequests` noise guard, the memory cap vs the
  no-config-fallback rule distinction, and logging-only scope.
- Add the new `AnomalyMonitor` settings to `docs/design/configuration-guide.md` (purpose, default
  suggested values, that they are tweakable per the brief).
- Flag the README "anomaly monitor" blurb as a **Plan 08** docs item.
- `Issues - Pending Items.md`: this slice is self-contained (reads the in-memory store, no external
  provider), so — like Plan 06 — there is **no** network-dependent live-verification follow-up to add.
  Note that in the completed entry.
```

