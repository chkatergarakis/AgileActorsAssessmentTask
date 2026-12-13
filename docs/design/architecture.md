# API Aggregator — Architecture & Traceability

> Lean design doc. **What** is graded lives in `docs/reference/API_Aggregator_Assignment_II.md`
> (immutable brief); **behaviour** we commit to lives in `docs/design/BUSINESS_REQUIREMENTS.md`.
> This file adds the two things those don't: the **solution/folder structure** and a
> **requirement → implementation → test traceability matrix** used as the build checklist.
> Key setup detail (where to get keys, priority order) lives in `docs/design/configuration-guide.md`;
> the reviewer-facing doc is the root `README.md`.

## 1. Architectural shape

A single ASP.NET Core Web API project (ADR-0002), organised into **per-feature vertical
slices** plus **shared** provider and infrastructure folders (ADR-0003). One project keeps
the assessment easy to read and run while folder boundaries still show clean separation.
Adding a provider = add one `ISourceProvider` implementation + its own `Add<Provider>Provider`
registration extension (one file beside the provider) + one line in `ProviderRegistration`; **no
controller, aggregator, or `Program.cs` change** (the "easy to add an API" requirement; ADR-0012).
`Program.cs` is a thin composition root that chains one registration extension per concern.

> **Design rationale lives in `adr/`** — this doc is the *map*; the Architecture Decision
> Records explain *why*. Per-slice build plans are `plan-NN-*.md`. See ADR-0001.

```
Request → [Request/response logging middleware + correlation id] → Controller → Aggregator → parallel fan-out over ISourceProvider[]
                                      └ each call wrapped by: Cache → Polly (retry+fallback) → Stats recording → Logging handler → HttpClient
         Aggregator ← normalised items ← providers (each maps its raw response onto the common shape)
         Controller ← filtered/sorted/paged envelope
```

Cross-cutting concerns (logging, cache, resilience, stats recording) wrap **every** provider
call via a shared execution pipeline, so no provider re-implements them. A per-request
**correlation id** set by the inbound logging middleware is enriched onto every log event —
inbound, application, and outbound-provider — so one request's whole fan-out is traceable
(ADR-0006).

### 1a. Background flow — anomaly monitor (ADR-0011)

Independent of any request. The execution pipeline (above) feeds the singleton stats store on
every real provider call; the `AnomalyMonitor` hosted service reads it on a timer and logs when a
provider's recent-window latency runs hot. Write side and read side meet only at the lock-free
`InMemoryStatsStore`, so the parallel fan-out and the monitor never contend.

```
WRITE SIDE (per provider call, from the execution pipeline — cache hits excluded)
   ResilientCachingProvider ──Record(source, elapsedMs)──► InMemoryStatsStore  (singleton, ConcurrentDictionary)
        success OR failure alike                               ├─ cumulative totals   → OVERALL average
                                                               └─ per-minute buckets  → RECENT-window average

READ SIDE (AnomalyMonitor : BackgroundService — a PeriodicTimer built on the injected TimeProvider)
   on start ───────────────────────────────► INF  "Anomaly monitor started: window/threshold/interval/minimum"
   every IntervalSeconds (default 60s):
     WindowSnapshot(WindowMinutes) ──reads──► InMemoryStatsStore
     Evaluate(), per source — flag only when ALL hold:
         overallAvg > 0                              (data exists / no divide-by-zero)
         recentRequests ≥ MinimumRequests            (noise guard)
         recentAvg > overallAvg × (1 + Threshold%/100)   (the "50% over" rule)
            └─ flagged ─────────────────────────────► WRN  "Performance anomaly for {source}: recent {r}ms is {p}% over overall {o}ms (window {w}m)"
     always, after the sweep ───────────────────────► DBG  "Anomaly check: N source(s) evaluated, M flagged"   (heartbeat)
   on shutdown: stopping token cancels → loop ends quietly (OperationCanceledException swallowed)
```

Anomalies are **logged only** — no endpoint, no persistence, no external transport. The timer runs
on `TimeProvider` so the whole rule is unit-testable without real clocks (`AnomalyMonitorTests`).

## 2. Solution / folder structure

```
AgileActorsAssessmentTask/
├── global.json                       # pins .NET 10 SDK
├── ApiAggregator.sln
├── README.md                         # graded: quick-start, config, endpoints, I/O examples
├── docs/design/adr/                  # Architecture Decision Records — the "why" (ADR-0001)
├── docs/design/plan-NN-*.md          # per-slice build plans — the "what next"
├── src/ApiAggregator.Api/
│   ├── Program.cs                    # composition root — ~25-line table of contents (ADR-0012)
│   ├── appsettings.json              # non-secret config + stats thresholds + cache TTL
│   ├── Startup/                      # host composition helpers (not a slice) — ADR-0012
│   │   └── HostingExtensions.cs      #   UseApiAggregatorSerilog, AddApiAggregatorCore, UseApiAggregatorPipeline
│   ├── Features/                     # one folder per "job" (vertical slice) — ADR-0003
│   │   ├── Search/                   #   controller + DTOs + SearchAggregator + SearchRegistration (AddSearchFeature)
│   │   ├── Location/                 #   controller + DTOs + LocationAggregator + LocationRegistration
│   │   ├── Stats/                    #   controller + StatsResponse DTO (reads the shared stats store)
│   │   ├── Auth/                     #   controller + token DTOs + TokenService + AuthRegistration (AddJwtAuth)
│   │   └── Meta/                     #   operational/landing endpoints: GET / (HomePage) + GET /health (not a data slice)
│   ├── Providers/                    # SHARED: ISourceProvider + GitHub/NewsApi/Spotify/OpenWeatherMap
│   │   ├── ProviderRegistration.cs   #   AddSearchProviders / AddLocationProviders (grouping) — ADR-0012
│   │   ├── ProviderHttpClientExtensions.cs # shared AddProviderResilienceAndLogging (handler order, once)
│   │   └── <Provider>/               #   wire DTOs (ADR-0004) + <Provider>Registration (Add<Provider>Provider)
│   ├── Infrastructure/               # SHARED cross-cutting seams — ADR-0005
│   │   ├── InfrastructureRegistration.cs # AddCrossCuttingInfrastructure (clock/stats/cache/logging/resilience) — ADR-0012
│   │   ├── Caching/                  #   ICacheService + InMemoryCacheService (swappable → Redis)
│   │   ├── Resilience/               #   Polly policies + the resilient-caching provider decorators (execution pipeline)
│   │   ├── Stats/                    #   IStatsStore + InMemoryStatsStore (thread-safe)
│   │   └── Logging/                  #   request/response middleware + provider DelegatingHandler + correlation id — ADR-0006
│   ├── Domain/                       # internal DOMAIN types: NormalizedItem, enums, ProviderResult — ADR-0004
│   ├── Configuration/                # strongly-typed Options classes + fail-fast validation
│   └── BackgroundServices/           # anomaly monitor (bonus)
└── tests/ApiAggregator.Api.Tests/    # xUnit; mocks external HTTP (no live provider calls)
```

> **Where DTOs live (ADR-0004):** public request/response DTOs are co-located in their
> `Features/<Job>/` folder; internal domain types (`NormalizedItem`, enums, `ProviderResult`)
> are in `Domain/`; each provider's wire models are `internal` beside that provider under
> `Providers/`. There is deliberately no single `Domain/`-holds-everything or top-level
> `Contracts/` folder — DTOs stay with the slice that owns them, maximising vertical-slice cohesion.

> **`Meta/` is not a data slice.** `Features/` is organised by HTTP-facing unit, not by
> functional-vs-non-functional requirement. Search/Location/Stats/Auth are full vertical slices
> (controller + DTOs + handler). `Meta/` holds the two anonymous *operational* endpoints — the
> landing page `GET /` (rendered by `HomePage`) and the `GET /health` liveness probe (both mapped via
> minimal API in `Startup/HostingExtensions.UseApiAggregatorPipeline`) — which carry no request/response
> contract. It lives under
> `Features/` so every HTTP surface is discoverable in one place, but it is deliberately set apart
> from the data slices. (The landing page previously sat in `Features/Home/`.)

## 3. Providers

| Provider       | `search` | `location` | Auth              | Key integration notes                                                        |
|----------------|:--------:|:----------:|-------------------|------------------------------------------------------------------------------|
| GitHub         | ✅ `code`| —          | None / opt. token | `GET /search/repositories?q=`; `created:>=`/`<=`, `language:` qualifiers. Unauth works; token raises rate limit. Normalise repo → item (title=full_name, date=created_at, relevance=stars/score). **Chosen as the skeleton provider — no credentials needed.** |
| NewsAPI        | ✅ `news`| ✅         | API key (query)   | `/v2/everything?q=&from=&to=`; reused by both endpoints. Article → item (title, date=publishedAt, author in `extra`). |
| Spotify        | ✅ `music`| —         | OAuth client creds| Client-credentials token flow (cache the bearer until expiry), then `/v1/search?type=track`. Track → item (title, artist/album in `extra`, no date filter). |
| OpenWeatherMap | —        | ✅         | API key (query)   | `/data/2.5/weather?q=|lat/lon&units=&lang=`. Current weather → `{tempC, condition}`. |

## 4. Requirement → implementation → test traceability

Each row maps a brief requirement / evaluation criterion to the component that satisfies
it and the test that proves it. This is the build checklist for the vertical slices in §5.

| # | Brief requirement / criterion                          | Implemented by                                              | Test(s)                                                    |
|---|--------------------------------------------------------|-------------------------------------------------------------|------------------------------------------------------------|
| 1 | ASP.NET Core service; easy to add an API               | `ISourceProvider` + DI registration; no endpoint change     | Adding a fake provider surfaces in results without controller edits |
| 2 | ≥3 external APIs fetched in parallel                   | `Aggregation/*` fans out with `Task.WhenAll`                | Concurrency test: total time ≈ slowest provider, not sum   |
| 3 | Endpoint returning aggregated data ✅                  | `SearchController` → `/api/aggregate/search` (merged list); `LocationController` → `/api/aggregate/location` (composite, ADR-0009)| `SearchAggregatorTests`, `LocationAggregatorTests`, `LocationControllerTests` |
| 4 | Filter + sort (date, relevance, category)              | Merge step applies `sortBy`/`order`/`category`/date bounds  | Sort by date/relevance/title; category filter; order asc/desc |
| 5 | Error handling + transient retry + fallback            | `Resilience/` Polly retry; failing provider → `fallback`/`error` status | Provider that throws/times out → its status degrades, response still 200 with other sources |
| 6 | Unit tests (reliability/correctness)                   | `ApiAggregator.Api.Tests`                                   | (this whole column)                                        |
| 7 | Documentation (endpoints, I/O, setup)                  | root `README.md`, `configuration-guide.md`, Postman         | — (manual review)                                          |
| 8 | Caching to cut redundant calls                         | `Caching/` over `IMemoryCache`, keyed by provider+params    | Second identical call served from cache; cache hit not counted in stats |
| 9 | Parallelism to cut response time                       | same as #2                                                  | same as #2                                                 |
| 10| Stats endpoint: per-API total + avg + buckets          | `StatsController` + `IStatsStore`; buckets fast/avg/slow    | Recording math; bucketing at threshold boundaries          |
| 11| Stats in-memory, thread-safe/concurrency-safe          | `InMemoryStatsStore` (`ConcurrentDictionary`/`Interlocked`) | Parallel writes from N tasks → no lost updates             |
| 12| (Committed) JWT bearer auth ✅                         | `Features/Auth/` (`AuthController` + `TokenService`, HS256) + `[Authorize]` on the 3 data controllers; `POST /api/auth/token` public (ADR-0010) | `TokenServiceTests`, `AuthControllerTests`, `AuthEndpointTests` (valid→200; missing/expired/forged→401; public endpoints anonymous) |
| 13| Fail-fast on missing required config ✅                | `Configuration/` options validation at startup (`JwtOptions` incl. signing-key length + non-empty users) | `StartupConfigValidationTests`, `JwtOptionsValidationTests` (missing JWT secret / users / short key / provider key → startup throws) |
| 14| (Bonus) Anomaly logging background service ✅          | `BackgroundServices/AnomalyMonitor` + rolling-window stats (`WindowSnapshot`, ADR-0011) | `AnomalyMonitorTests` (anomaly/within-threshold/noise-guard/zero-overall/multi-source); `InMemoryStatsStoreTests` window math + concurrency |
| 15| Classic structured app logging (info/warn/error)       | Serilog under `ILogger<T>` + `LoggerMessage` source-gen     | Captured log records assert level + structured properties  |
| 16| Inbound API request/response audit + correlation id    | `Infrastructure/Logging/RequestResponseLoggingMiddleware`   | Logs method+full URL+status+elapsed; same correlation id across events; **no header** logged |
| 17| Outbound provider request/response logging             | `Infrastructure/Logging/ProviderLoggingHandler` (`DelegatingHandler`) | Logs method+full URL+status+elapsed per provider call; **no header** logged; body only when toggle on |

## 5. Build order — vertical walking skeleton

Tests are written **with** each slice, not deferred. Slices 1–3 validate the architecture
and cross-cutting pipeline on one provider before widening.

1. **Skeleton**: solution + `global.json` + DI + `ISourceProvider` + **GitHub** provider +
   `SearchAggregator` + `GET /api/aggregate/search` returning real merged data + first tests. (rows 1–4)
2. **Logging on skeleton**: Serilog + three logging concerns (classic `ILogger`, inbound
   request/response middleware, provider `DelegatingHandler`) + per-request correlation id —
   each with tests (ADR-0006, `plan-02-logging.md`). (rows 15–17)
3. **Cross-cutting on skeleton**: thread-safe stats store + `/api/stats`; caching; Polly
   resilience/fallback — each with tests. (rows 5, 8, 10, 11)
4. **Remaining search providers** one at a time: NewsAPI, Spotify (each = one
   `ISourceProvider` + normalisation test). Demonstrates row 1. (OpenWeatherMap is
   location-only — it has no `/search` behaviour — so it lands in slice 5 with the
   `location` seam, not here; see `plan-04-remaining-providers.md` "Scope decision".)
5. **Second endpoint** ✅ (Plan 05, ADR-0009): `GET /api/aggregate/location` (weather + news
   composite), adding the **OpenWeatherMap** provider and the location-capable provider seam
   (`ILocationProvider` + `ResilientCachingLocationProvider`). (row 3)
6. **JWT** ✅ (Plan 06, ADR-0010): `POST /api/auth/token` (public, HS256) + `[Authorize]` on the
   three data endpoints + `JwtOptions` fail-fast config validation + tests. (rows 12, 13)
7. **Bonus** ✅ (Plan 07, ADR-0011): `BackgroundServices/AnomalyMonitor` — a hosted service that logs
   a warning when a provider's recent-window average response time exceeds its overall average by more
   than the configured threshold. Adds a per-minute rolling window to the stats store
   (`WindowSnapshot`) without changing `GET /api/stats`. (row 14)
8. **Docs**: README + Postman collection + configuration-guide; final traceability pass. (row 7)
```

## 6. Deferred: splitting into multiple projects (not planned)

This solution is deliberately a **single project** (ADR-0002). The brief does not require a
particular project count; a single assembly keeps a small, stable service easy to read and run,
and the cohesive vertical slices (§2) are the right shape for it. Splitting into a layered
multi-project solution (Clean-Architecture style) is a **YAGNI** call we have consciously
deferred — it pays off only once the codebase/team grows enough that convention-only layer
boundaries start to erode, which we don't expect here. This section records the path so the
analysis isn't lost if that ever changes.

**Why it's a mechanical lift, not a rewrite:** the dependency *direction* is already correct —
implementations depend on abstractions depend on domain, and nothing below `Features/` ever
references `Features/` (only `Program.cs` / `Startup/` do, as the composition root). Getting that
direction right is the expensive part, and it's done. Note the one tension to respect: the future
projects are **horizontal layers**, while `Features/` folders are **vertical slices** — a split
tears each slice apart (controller → Api, aggregator + its DTOs → Application), so it trades the
slice cohesion we value today for enforced boundaries. Don't do it pre-emptively.

Target project graph (dependencies point inward):

```
Api            → Application, Infrastructure, Domain   (controllers, Program, Startup, config validation)
Infrastructure → Application, Domain                   (provider impls, cache, stats, resilience, logging, registration glue)
Application    → Domain                                (aggregators + their request/response DTOs + the provider/aggregator abstractions)
Domain         → (nothing)                             (NormalizedItem, enums, ProviderResult, provider query types)
```

The three moves the split requires:
1. **Separate the co-located interface/impl pairs** — `ISourceProvider`/`ILocationProvider` (today in
   `Providers/`), `ICacheService`, `IStatsStore` move to the inner Application project; the concrete
   classes stay in Infrastructure.
2. **Move request/response DTOs into Application with their aggregator.** Today they sit in the
   `Features/<Job>/` slice next to the controller; leaving them there while aggregators move inward
   would create an **Api ↔ Application cycle**. This is the one genuine cycle trap — a `Contracts`
   home in Application (or a shared Contracts project) resolves it.
3. **Consolidate the domain/provider-contract types.** `Domain/` (`NormalizedItem`, enums,
   `ProviderResult`) plus the provider query types currently under `Providers/`
   (`ProviderSearchQuery`, `ProviderLocationQuery`) land together in the Domain project.

Per-provider `*Registration.cs` glue references `Infrastructure.*`; it belongs in the Infrastructure
project alongside what it wires — not a problem, just don't put registration in Domain/Application.
