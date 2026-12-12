# ADR-0011: Rolling-window stats + anomaly monitor — per-minute buckets, lock-free, logging-only
- Status: Accepted
- Date: 2026-12-12

## Context

The brief's bonus feature (`API_Aggregator_Assignment_II.md` lines 45–47; `BUSINESS_REQUIREMENTS.md`
§5; traceability row 14) asks for a background service that periodically analyses performance stats and
**logs an anomaly when a provider's average response time over the last 5 minutes is over 50% bigger
than its overall average**. Plan 07 (`plan-07-anomaly-monitor.md`) implements it as build slice 7 — the
last functional slice.

The obstacle is in the data, not the loop. The thread-safe stats store from Plan 03 (ADR-0007) keeps
only **cumulative** counters per source — `ProviderStat` holds `_count` and `_totalElapsedMs`, mutated
with `Interlocked` (`Infrastructure/Stats/ProviderStat.cs`). That gives the **overall** average for
free but records **nothing about *when*** a call happened, so "the last 5 minutes" is uncomputable from
it. We must add a time dimension.

Four forces shape the decision:

1. **Concurrency correctness is explicitly graded (row 11).** The store is written by the parallel
   provider fan-out. Today it is **lock-free** (`ConcurrentDictionary` of sources + `Interlocked`
   counters). Whatever time structure we add must preserve that guarantee — not reintroduce a lock or a
   lost-update window — and must be obviously correct to a reviewer, not clever.
2. **`GET /api/stats` must not change.** `StatsSnapshot`/`SourceStats` and `StatsEndpointTests` assert a
   fixed shape. The windowed data is for the monitor only; it must be a *separate* read, leaving
   `Snapshot()` untouched.
3. **Memory must stay bounded.** A naive "remember every call with its timestamp" grows without limit
   under load and during long uptimes. The structure has to be bounded by design.
4. **The "no silent config fallback" rule (`CLAUDE.md`).** The 5-minute window and 50% threshold are
   "indicative/tweakable" (the brief's own words), so they are configuration — and, like every other
   setting, must fail fast at startup with no in-code default.

The decision: **what time-bucketed structure do we add to the store, how is it kept concurrency-safe
and bounded, and how does the monitor turn it into an anomaly?**

## Decision

**1. Per-minute buckets in a `ConcurrentDictionary`, alongside the existing cumulative counters.**
Each `ProviderStat` gains a `ConcurrentDictionary<long, MinuteBucket>` keyed by the **minute epoch** of
the call, where a `MinuteBucket` holds `long Count` + `long TotalMs` mutated with `Interlocked`.
`Record` keeps its existing cumulative `Interlocked` adds **and** additionally does a
`GetOrAdd(minute, …)` plus two `Interlocked.Add`s on that minute's bucket. This is the **same lock-free
pattern the store already uses for sources** — `ConcurrentDictionary` handles concurrent bucket
creation, `Interlocked` handles the adds — so the lock-free, no-lost-update guarantee is preserved by
construction. `Record` stays O(1).

**2. The store reads the clock internally; `IStatsStore.Record`'s signature does not change.**
Picking a minute bucket needs "now". `InMemoryStatsStore` takes `TimeProvider` (already a registered
singleton, `Program.cs:47`) and computes the minute from `GetUtcNow()` inside `Record`. Callers — the
`ResilientCaching*` decorators — are untouched. This also makes the window math deterministically
testable with the existing `TestHelpers/FakeTimeProvider`.

**3. A separate windowed read; `Snapshot()` is untouched.** `IStatsStore` gains
`WindowSnapshot(TimeSpan window)` returning, per source, `RecentRequests`, `RecentAverageMs` (summed
over the buckets inside the window) and `OverallAverageMs` (from the cumulative counters). The existing
`Snapshot()` and the `GET /api/stats` response shape are unchanged.

**4. Bounded memory: prune on read, with a constant cap on write.** `WindowSnapshot` drops buckets
older than the requested window as it reads; `Record` additionally evicts buckets older than a
**generous constant** cap (e.g. the last ~60 minutes) so an idle-but-written source cannot accumulate
buckets between reads regardless of reader cadence. **That cap is a pure memory bound, not a behavioural
default** — it never changes a computed average or substitutes a missing config value, so it does not
engage the no-fallback rule. Memory is therefore ≈ (minutes retained) × (sources) tiny structs.

**5. Minute granularity.** The window is whole minutes (the brief says "5 minutes"); bucketing by
minute keeps the structure tiny and the arithmetic obvious. Sub-minute precision buys nothing for a
5-minute anomaly window and is a deliberate limit.

**6. The detection rule, with two guards.** For each source the monitor flags an anomaly when **all**
hold: `OverallAverageMs > 0` (divide-by-zero / no-data guard); `RecentRequests >= MinimumRequests`
(**noise guard** — a single slow call in an otherwise-idle window must not raise a spurious anomaly);
and `RecentAverageMs > OverallAverageMs × (1 + ThresholdPercent/100)` (strictly greater, matching
"over 50% bigger"). The `MinimumRequests` guard is **not** in the brief — it is a deliberate design
choice recorded here so it is visible, not an oversight; keep the configured minimum small.

**7. Config bound fail-fast via `AnomalyMonitorOptions`.** A non-secret `AnomalyMonitor` section
supplies `WindowMinutes`, `ThresholdPercent`, `IntervalSeconds`, `MinimumRequests`, all registered with
`ValidateDataAnnotations` + `ValidateOnStart` and **no in-code defaults** — a missing or zero value
throws at startup (consistent with `CLAUDE.md`, row 13). There is deliberately **no `Enabled` toggle
with a silent default**; once configured, the monitor runs.

**8. Logging-only, behind a testable seam (ADR-0005, ADR-0006).** The detection is a pure synchronous
method; `ExecuteAsync` is only a `PeriodicTimer` loop (constructed with the injected `TimeProvider`)
that calls it and honours the `stoppingToken`. On a flag it emits **one** structured `Warning` per
breaching source per tick — via `LoggerMessage` source-gen, properties `source`, `recentAverageMs`,
`overallAverageMs`, `ratioPercent`, `windowMinutes` — and nothing for healthy sources (no log spam).
No endpoint, no persistence, no external alert transport.

## Alternatives

**Time structure — per-minute `ConcurrentDictionary` buckets (chosen) vs. the following:**
- **Unbounded timestamped-sample list** — append `(timestamp, elapsedMs)` per call, prune older than
  the window on read. Rejected: grows without bound during spikes before a prune, and list mutation
  needs locking (or a concurrent collection with awkward range-pruning), abandoning the clean lock-free
  story for no accuracy gain over minute buckets.
- **Fixed ring buffer of N minute slots with CAS reset** — index `minute % N`, reset a slot when its
  stamp rolls over. Rejected: the reset step is the genuinely hard concurrent case (a thread zeroing a
  rolled-over slot can race adders and lose or double-count). The `ConcurrentDictionary`+`GetOrAdd`
  design gets the same bounded, minute-bucketed result with no hand-rolled CAS and is obviously correct
  — the priority given that concurrency is graded.
- **Exponential moving average / sliding decayed stats** — one decayed number per source, no buckets.
  Rejected: it is an *approximation* of "average over the last 5 minutes", not that quantity, so it is
  harder to reason about, harder to test deterministically, and harder to defend against the brief's
  precise wording.

**Where the time lives — extend `ProviderStat`/the store (chosen) vs. a second store.** A separate
"recent stats" component would duplicate the per-source concurrency machinery and the `Record` call
site. Rejected: the store is already the one thing written on every call and already concurrency-safe;
adding the buckets there reuses that path and keeps a single source of truth for latency.

**Clock — inject `TimeProvider` (chosen) vs. add a timestamp parameter to `Record`.** Threading a
timestamp through `IStatsStore.Record` would ripple into both `ResilientCaching*` decorators and their
tests for no benefit. Rejected: the store reading `TimeProvider.GetUtcNow()` internally keeps the
public seam stable and stays testable via `FakeTimeProvider`.

**No `MinimumRequests` guard (flag purely on the ratio).** Rejected: with few recent samples the
5-minute average is dominated by one call, so a single slow response would fire a "50% over" anomaly
that tells the operator nothing. A small minimum makes the signal meaningful. (Documented as a
deliberate extension to the brief.)

**An `Enabled` config flag defaulting to on/off.** Rejected: a default either way is exactly the silent
config fallback the project rule forbids. The monitor's settings are required; if they are present it
runs, if they are absent startup fails — no hidden default.

**Persist anomalies / expose an endpoint / send alerts.** Rejected as out of scope: the brief asks only
to *log* anomalies. Anything more reintroduces state and transports the requirement does not need.

## Consequences

- Row 14 is satisfied: a provider whose last-5-minute average exceeds its overall by >50% (with
  ≥ `MinimumRequests` recent calls) produces exactly one structured `Warning` naming the source and
  both averages; healthy or sub-minimum-sample sources log nothing.
- **The store's concurrency guarantee is preserved** — the added path is `GetOrAdd` + `Interlocked`,
  no lock, no lost-update window — so the graded thread-safety story (row 11) still holds, now also for
  the time buckets.
- `GET /api/stats` is byte-for-byte unchanged; the only forced edit to existing stats tests is
  `InMemoryStatsStore`'s new `TimeProvider` constructor argument.
- Memory is bounded by (minutes retained × sources), a handful of tiny structs — safe for long uptimes
  and load spikes.
- Detection is unit-testable without the host or wall-clock: drive `Record` times with
  `FakeTimeProvider`, read `WindowSnapshot`, and assert the `Warning` via `CapturingLogger`. The
  `PeriodicTimer` loop is a thin, cancellation-correct wrapper around the tested method.
- **Accepted limits, documented:** minute granularity (not sub-minute); per-source (not per-endpoint)
  windows; a fixed-percentage threshold shared across providers; logging-only (no endpoint/persistence/
  alerting); and the `MinimumRequests` noise guard as a deliberate extension to the brief. A later
  "richer anomaly detection" need (per-provider thresholds, seasonality, alert transport) would
  supersede this ADR rather than edit it.
- Widening or tightening sensitivity is a config change (`WindowMinutes`, `ThresholdPercent`,
  `IntervalSeconds`, `MinimumRequests`), not a code change.
