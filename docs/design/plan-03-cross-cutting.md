# Plan 03 — Cross-cutting on the skeleton (stats, caching, resilience/fallback)

- Status: Implemented (2026-12-12) — stats store, caching, resilience/fallback, and the
  parallelism timing test all landed; build clean (0 warnings), 60 tests green. Outstanding: the
  network-dependent live-run verification.
- Closes traceability rows (see `architecture.md` §4): 5 (error handling + transient retry +
  fallback), 8 (caching), 10 (stats endpoint), 11 (stats thread-safe). Also lets us finally make
  good on the deferred parallelism assertion from Plan 01 (rows 2/9) using a deliberately slow fake.
- Relevant ADRs: **0007 (provider execution pipeline — accepted)** records the
  decorator-over-`ISourceProvider` choice, the two-layer resilience split, and the bounded
  `stale-if-error` fallback below; 0005 (interface seams — `ICacheService`/`IStatsStore`),
  0003 (feature/shared folders), 0004 (DTO/domain separation).

## Goal

Lay the three graded cross-cutting concerns onto the existing one-provider skeleton, each wired
so it applies to **every** provider automatically (no provider re-implements them) and each with
tests. No new endpoint except `GET /api/stats`; no new external provider (those are Plan 04).

1. **Thread-safe stats store + `GET /api/stats`** — per-source total requests, average response
   time, and performance buckets (`fast`/`average`/`slow`). Concurrency-safe by construction.
2. **Caching** — cut redundant outbound calls; a cache hit is served without an outbound call and
   is **not** counted in stats.
3. **Resilience/fallback** — retry transient HTTP failures; when a provider is ultimately
   unavailable, serve a bounded-stale cached result as `fallback` (`stale-if-error`) or degrade to
   `error`, without failing the whole request.

All three hang off a single **provider execution pipeline**: a decorator implementing
`ISourceProvider` that wraps the real provider. Because `SearchAggregator` already depends on
`IEnumerable<ISourceProvider>` and fans out with `Task.WhenAll`, wrapping each provider in the
decorator means **`SearchController` and `SearchAggregator` do not change at all** — the pipeline
runs per-provider, in parallel, exactly as the §1 architecture diagram shows
(`Cache → Polly (retry) → Stats → Logging handler → HttpClient`).

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                    # CHANGE: register IMemoryCache, ICacheService,
│                                                 #   IStatsStore (singleton), options; add HTTP
│                                                 #   resilience handler to the GitHub client; wrap
│                                                 #   each ISourceProvider in the pipeline decorator
├── appsettings.json                              # CHANGE: Cache, Stats, Resilience sections
├── ApiAggregator.Api.csproj                      # CHANGE: add Microsoft.Extensions.Http.Resilience
├── Configuration/
│   ├── CacheOptions.cs                           # [done step 2; EXTEND step 3] TtlSeconds + FallbackMaxStaleSeconds (>= Ttl, IValidatableObject)
│   ├── StatsOptions.cs                           # [done step 1] FastMaxMs=100, SlowMinMs=200 thresholds
│   └── ResilienceOptions.cs                      # NEW: RetryCount, BaseDelayMs, TimeoutSeconds
├── Infrastructure/
│   ├── Caching/
│   │   ├── ICacheService.cs                      # [done step 2; EXTEND step 3] add TryGetStale (fresh TryGet + stale-if-error read)
│   │   └── InMemoryCacheService.cs               # [done step 2; EXTEND step 3] retain to FallbackMaxStale; serve stale on error
│   ├── Stats/
│   │   ├── IStatsStore.cs                        # NEW: Record(source, elapsedMs); Snapshot()
│   │   ├── InMemoryStatsStore.cs                 # NEW: ConcurrentDictionary<string, ProviderStat>
│   │   ├── ProviderStat.cs                       # NEW: Interlocked counters (count, totalMs, buckets)
│   │   └── StatsSnapshot.cs                      # NEW: immutable read model returned by Snapshot()
│   └── Pipeline/
│       └── ResilientCachingProvider.cs           # NEW: ISourceProvider decorator (cache→stats→fallback)
└── Features/Stats/
    ├── StatsController.cs                        # NEW: GET /api/stats
    └── StatsResponse.cs                          # NEW: per-source DTO { totalRequests, avgMs, buckets }

tests/ApiAggregator.Api.Tests/
├── Stats/
│   ├── InMemoryStatsStoreTests.cs                # recording math; bucket boundaries; concurrency
│   └── StatsEndpointTests.cs                     # snapshot → response shape (via WebApplicationFactory)
├── Caching/
│   └── MemoryCacheServiceTests.cs                # hit/miss, TTL expiry, key composition
├── Pipeline/
│   └── ResilientCachingProviderTests.cs          # the pipeline behaviours (see Test plan 3)
└── Resilience/
    └── ResilienceHandlerTests.cs                 # transient 5xx retried then succeeds (fake handler)
```

## Technical decisions specific to this slice

- **Pipeline as a decorator over `ISourceProvider` (not an executor the aggregator calls).**
  Keeps `SearchAggregator` untouched and makes every current and future provider go through the
  same cache/stats/fallback path just by registering it wrapped. Registration changes from
  `AddTransient<ISourceProvider>(sp => sp.GetRequiredService<GitHubProvider>())` to wrapping the
  resolved provider in `ResilientCachingProvider`. (ADR-0007.)

- **Two-layer resilience — deliberate split (ADR-0007):**
  - *Transient retry + timeout* live at the **HTTP layer** as a resilience handler
    (`Microsoft.Extensions.Http.Resilience`, Polly v8) on the typed `HttpClient`. This is where
    real transient faults (5xx, 408, timeouts, socket errors) actually surface. It sits **inside**
    the logging handler order so retries are logged.
  - *Fallback* lives in the **decorator**, driven by `ProviderResult.Status`, not by exceptions —
    because providers never throw (they already catch and return `ProviderResult.Failed`, see
    `GitHubProvider.cs:47`). So after retries are exhausted and the provider returns `Error`, the
    decorator serves a **stale cached entry** (within the stale window) as `Fallback`; if none is
    available it returns `Error`. This is what finally exercises the `SourceStatus.Fallback` value
    (today unused). (Fallback = bounded `stale-if-error`, ADR-0007.)

- **Fallback = bounded `stale-if-error`, one entry, two windows (ADR-0007).** One entry per key,
  with two ages measured from when it was written:
  - **Fresh** (`Cache:TtlSeconds`): a cache hit short-circuits and returns `Ok` (the redundant-call
    cut). While fresh, an outage is invisible — live data isn't needed.
  - **Stale-if-error** (`Cache:FallbackMaxStaleSeconds`, `>= TtlSeconds`): past fresh but within
    this age, the entry is **not** served proactively (no stale data on the happy path) but **is**
    served on the `Error` branch, relabelled `Fallback` and tagged with its original fetch time.
  - **Beyond** `FallbackMaxStaleSeconds`: evicted; a down provider degrades to `Error`.

  > **Why not plain fresh-TTL (the original option (b)):** with short-circuit-on-hit the error-path
  > lookup is unreachable — a fresh entry is already returned by the hit, and once the provider is
  > called the entry has already missed. Fresh-TTL-only yields caching with **no** reachable
  > `Fallback`. Retaining the entry past fresh (this `stale-if-error` window) is what makes the
  > fallback real. The cache service exposes a fresh `TryGet` (short-circuit) and a `TryGetStale`
  > (error branch only).

  Cache key = `source + normalised query` (query text, from/to, language, pageSize) so it is stable
  and collision-free across providers.

- **Stats recording placement & rules.** The decorator measures wall-clock around the inner
  provider call (post-retry, externally-observed latency) and is the single source of truth for
  elapsed: it records to `IStatsStore` **and** overwrites `ProviderResult.ElapsedMs` so the
  response `sources` block and the stats endpoint agree. Recorded: every **completed outbound
  attempt**, `ok` or `error` (a failed call is still a request that consumed time). **Not**
  recorded: cache hits (no outbound call) and fallback-from-cache (served without a fresh call) —
  satisfies row 8 ("cache hit not counted in stats").

- **Thread safety (graded — row 11).** `InMemoryStatsStore` is a singleton holding a
  `ConcurrentDictionary<string, ProviderStat>`; each `ProviderStat` accumulates `count`,
  `totalElapsedMs`, and the three bucket counters with `Interlocked.Increment`/`Add` on `long`
  fields — no lock, no lost updates under the parallel fan-out. `Snapshot()` reads a consistent
  per-source view (volatile reads) and computes `avgMs = totalElapsedMs / count`.

- **Buckets.** `fast` = `elapsed < FastMaxMs` (default 100), `slow` = `elapsed > SlowMinMs`
  (default 200), `average` = everything in between (100–200 inclusive). Thresholds come from
  `StatsOptions`; the brief calls them "indicative, tweakable".

- **Config: no silent fallbacks (project rule).** `Cache` (`TtlSeconds`, `FallbackMaxStaleSeconds`),
  `Stats` thresholds and `Resilience` values are committed as **non-secret config in `appsettings.json`** and validated
  at startup (`AddOptions<T>().Bind().ValidateDataAnnotations().ValidateOnStart()`), so they are
  tweakable without being defaulted silently in code. If any is missing, startup fails fast —
  consistent with row 13 and the CLAUDE.md rule. (No in-code default substitution, so no memory
  exception needed.)

## Explicitly out of scope for this slice (lands later)

- NewsAPI / Spotify / OpenWeatherMap providers → **Plan 04** (each just registers wrapped in the
  same decorator — this slice proves the seam on GitHub).
- `GET /api/aggregate/location` → **Plan 05**.
- JWT auth + the remaining fail-fast config (JWT secret/users) → **Plan 06**. `/api/stats` is
  temporarily open like the other endpoints; it goes behind `[Authorize]` in Plan 06.
- Anomaly background service (bonus) → **Plan 07**. It is a *consumer* of `IStatsStore`; this
  slice only needs to expose a snapshot it can later read.
- Distributed cache (Redis): `ICacheService` is the swap seam, but only the in-memory
  implementation ships (ADR-0005).

## Test plan

Mock all HTTP (reuse `FakeHttpMessageHandler`); use a `FakeTimeProvider` for TTL/elapsed where
timing matters; never hit live providers.

1. **Stats store — recording math.** Record N calls with known elapsed values for a source →
   `Snapshot()` reports `totalRequests = N` and `avgMs = sum/N`.
2. **Stats store — bucket boundaries.** Elapsed 99/100/150/200/201 land as
   fast/average/average/average/slow respectively (asserts the `<`/`>` boundary semantics above).
3. **Stats store — concurrency (row 11).** Fan out M tasks × K records across several sources via
   `Parallel.For`; assert totals equal `M×K` with **no lost updates** and correct per-source split.
4. **Cache service.** `TryGet` misses on an unknown key; hits within `TtlSeconds`; misses once
   fresh TTL elapses. `TryGetStale` still returns the entry between `TtlSeconds` and
   `FallbackMaxStaleSeconds`, then misses beyond it. Keys for different queries don't collide.
5. **Pipeline — cache hit.** Second identical call (within fresh TTL) is served from cache: inner
   provider invoked **once**, and stats recorded **once** (the hit adds nothing). (row 8)
6. **Pipeline — fallback (stale-if-error).** Seed a success, advance `FakeTimeProvider` past fresh
   TTL but within the stale window, then make the provider return `Error` → decorator returns the
   stale cached items with `Status = Fallback` (tagged with fetch time); stats still records the
   failed attempt. Advance beyond `FallbackMaxStaleSeconds` (or never cached) → `Status = Error`,
   empty items. (row 5)
7. **Pipeline — stats on miss.** A cold `ok` call records exactly one stats entry for the source
   with the decorator-measured elapsed, and the returned `ElapsedMs` equals what was recorded.
8. **Resilience handler.** A handler returning `503, 503, 200` results in one successful
   `ProviderResult.Ok` (two retries consumed) — transient faults handled gracefully. (row 5)
9. **Stats endpoint.** After driving a couple of searches, `GET /api/stats` returns per-source
   `{ totalRequests, averageResponseMs, buckets{fast,average,slow} }` with correct shape/values.
10. **Parallelism (deferred from Plan 01, rows 2/9).** Two fake providers each sleeping ~200ms →
    total aggregate time ≈ 200ms (slowest), not ~400ms (sum).

## Acceptance criteria

- `dotnet build` (0 warnings) and `dotnet test` succeed; all Plan-03 tests green.
- `SearchController`/`SearchAggregator` are unchanged except for DI wiring — adding the pipeline
  required no controller/aggregator edit (verified structurally).
- Running the API: two identical `GET /api/aggregate/search?query=aggregator&sources=code` calls
  show one outbound GitHub call in the logs (second served from cache); `GET /api/stats` reports
  GitHub's request count, average ms, and bucket distribution.
- Forcing GitHub failure (e.g. bad base URL) after one good identical call, once the entry is past
  fresh TTL but within `FallbackMaxStaleSeconds`, degrades that source to `fallback` in the
  response while the request still returns 200; beyond the stale window (or with no prior call) the
  source shows `error` and the request still returns 200.
- Omitting a required `Cache`/`Stats`/`Resilience` setting makes startup throw (fail-fast).

## Verification

```
dotnet build
dotnet test
dotnet run --project src/ApiAggregator.Api
# GET http://localhost:<port>/api/aggregate/search?query=aggregator&sources=code   (run twice)
#   observe: 2nd call served from cache (no 2nd outbound line in logs)
# GET http://localhost:<port>/api/stats
#   observe: per-source totalRequests, averageResponseMs, fast/average/slow buckets
```
