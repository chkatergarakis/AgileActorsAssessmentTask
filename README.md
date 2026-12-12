# API Aggregator

An ASP.NET Core service that fans out to several third-party APIs **in parallel**, normalises
their responses onto one common shape, and exposes the combined result through a small set of
endpoints — with caching, transient-fault resilience + graceful fallback, per-provider
statistics, JWT bearer authentication, and a background anomaly monitor.

Four providers are integrated today: **GitHub** (code/repositories), **NewsAPI** (news),
**Spotify** (music), and **OpenWeatherMap** (weather). Adding another is a single-file change —
implement one `ISourceProvider` (or `ILocationProvider`) and register it; no controller or
aggregator edits (see [Extensibility](#extensibility)).

---

## Table of contents

- [Requirements coverage](#requirements-coverage)
- [Architecture at a glance](#architecture-at-a-glance)
- [Prerequisites](#prerequisites)
- [Quick start](#quick-start)
- [Configuration](#configuration)
- [Endpoints](#endpoints)
  - [POST /api/auth/token](#post-apiauthtoken)
  - [GET /api/aggregate/search](#get-apiaggregatesearch)
  - [GET /api/aggregate/location](#get-apiaggregatelocation)
  - [GET /api/stats](#get-apistats)
  - [Public endpoints: `/` and `/health`](#public-endpoints)
- [Running the tests](#running-the-tests)
- [Extensibility](#extensibility)
- [Project layout](#project-layout)
- [Further documentation](#further-documentation)

---

## Requirements coverage

The assessment brief (`docs/reference/API_Aggregator_Assignment_II.md`) is the source of truth.
Every requirement it names is implemented and tested:

| Requirement                                             | Where it lives                                                                 |
|---------------------------------------------------------|--------------------------------------------------------------------------------|
| ASP.NET Core service; **easy to add an API**            | `ISourceProvider` / `ILocationProvider` + DI; no endpoint change               |
| **≥3 external APIs fetched in parallel**                | `SearchAggregator` / `LocationAggregator` fan out with `Task.WhenAll`          |
| Aggregated endpoint with **filter + sort**              | `GET /api/aggregate/search` (date / relevance / category / order / paging)     |
| Second aggregated endpoint (composite)                  | `GET /api/aggregate/location` (weather + local news)                           |
| **Error handling + transient retry + fallback**         | Polly retry/timeout per call; failing provider degrades to `fallback`/`error`  |
| **Caching** to cut redundant calls                      | In-memory cache keyed by provider + params; also the stale-if-error source     |
| **Parallelism** to cut response time                    | same fan-out as above                                                          |
| **Stats endpoint** (per API: total + avg + buckets)     | `GET /api/stats`; `fast` / `average` / `slow` buckets                          |
| Stats store **in-memory + thread-safe**                 | `InMemoryStatsStore` (`ConcurrentDictionary` + `Interlocked`)                  |
| **Unit tests**                                          | `tests/ApiAggregator.Api.Tests` (xUnit, 139 tests, external HTTP mocked)       |
| **Documentation** (endpoints, I/O, setup)              | this README + [`configuration-guide.md`](docs/design/configuration-guide.md) + Postman |
| JWT bearer auth *(brief-optional — we committed it)*    | `POST /api/auth/token` issues; the three `/api/*` data endpoints require it     |
| Anomaly-logging background service *(bonus)*            | `BackgroundServices/AnomalyMonitor` (recent-window avg > overall by threshold)  |

Full requirement → implementation → test traceability is in
[`docs/design/architecture.md`](docs/design/architecture.md) §4.

---

## Architecture at a glance

```
Request
  → RequestResponseLoggingMiddleware (assigns a correlation id, logs method/url/status/elapsed)
    → Controller (Search | Location | Stats | Auth)
      → Aggregator → parallel fan-out over ISourceProvider[] / ILocationProvider[]
          each provider call is wrapped by the shared pipeline:
            Cache (fresh hit short-circuits)
              → Stats recording (thread-safe)
                → Polly resilience (retry + timeout)
                  → Provider logging handler
                    → HttpClient → external API
          on failure → bounded stale-if-error fallback → SourceStatus.Fallback
      ← normalised items / typed sections
    ← filtered / sorted / paged envelope
```

- **One ASP.NET Core project**, organised into per-feature vertical slices (`Features/`) plus
  shared `Providers/` and `Infrastructure/` folders.
- Cross-cutting concerns (logging, caching, resilience, stats) wrap **every** provider call via a
  shared decorator, so no provider re-implements them.
- A per-request **correlation id** is enriched onto every log event — inbound, application, and
  outbound-provider — so one request's whole fan-out is traceable.

The *why* behind each decision lives in [`docs/design/adr/`](docs/design/adr/).

---

## Prerequisites

- **.NET 10 SDK** — version pinned by [`global.json`](global.json) to **`10.0.401`**
  (`rollForward: latestFeature`, so any `10.0.4xx` works). Check with `dotnet --version`.
- No database or other infrastructure — the cache and stats store are in-memory.
- Provider credentials (see [Configuration](#configuration)). The **minimum to boot** is a NewsAPI
  key plus the JWT secret; GitHub works with no credential.

---

## Quick start

```powershell
# 1. From the repo root, register the required secrets for local dev (Development environment).
#    GitHub needs no credential; NewsAPI, Spotify, OpenWeatherMap and JWT are required.
dotnet user-secrets set "NewsApi:ApiKey"        "<your-newsapi-key>"        --project src/ApiAggregator.Api
dotnet user-secrets set "Spotify:ClientId"      "<your-spotify-client-id>"  --project src/ApiAggregator.Api
dotnet user-secrets set "Spotify:ClientSecret"  "<your-spotify-secret>"     --project src/ApiAggregator.Api
dotnet user-secrets set "OpenWeatherMap:ApiKey" "<your-owm-key>"            --project src/ApiAggregator.Api

# JWT signing key (≥ 32 bytes) and at least one user:
dotnet user-secrets set "Jwt:SigningKey"       "<32+ byte random secret>"  --project src/ApiAggregator.Api
dotnet user-secrets set "Jwt:Users:0:Username" "alice"                     --project src/ApiAggregator.Api
dotnet user-secrets set "Jwt:Users:0:Password" "<password>"               --project src/ApiAggregator.Api

# 2. Run.
dotnet run --project src/ApiAggregator.Api
```

The service listens on **`https://localhost:7017`** and **`http://localhost:5132`** by default
(see `Properties/launchSettings.json`). Open `https://localhost:7017/` for a welcome page, or
`https://localhost:7017/health` for the liveness probe (both are public).

> **Fail-fast:** if a required setting is missing or invalid the host **throws at startup** rather
> than running half-configured — it never substitutes a default. See
> [Configuration](#configuration) and
> [`configuration-guide.md`](docs/design/configuration-guide.md) §4.

Smoke test once it's up (the `/api/*` endpoints need a token — see [Endpoints](#endpoints)):

```powershell
# Get a token, then call search:
$token = (Invoke-RestMethod https://localhost:7017/api/auth/token -Method Post `
  -ContentType application/json `
  -Body (@{ username = "alice"; password = "<password>" } | ConvertTo-Json)).accessToken

Invoke-RestMethod "https://localhost:7017/api/aggregate/search?query=aggregator" `
  -Headers @{ Authorization = "Bearer $token" }
```

---

## Configuration

Settings are layered by ASP.NET Core (highest wins): **command line → environment variables →
user secrets → `appsettings.{Environment}.json` → `appsettings.json`**. Non-secret baselines
(base URLs, cache/stats/resilience tuning) live in committed
[`appsettings.json`](src/ApiAggregator.Api/appsettings.json); **secrets must never be committed** —
use user secrets locally and environment variables (`Section__Key`) in CI/deploy.

| Section          | Key(s)                                   | Required | Secret | Notes                                               |
|------------------|------------------------------------------|----------|--------|-----------------------------------------------------|
| `GitHub`         | `BaseUrl`                                | yes      | no     | `Token` optional — only raises the rate limit       |
| `NewsApi`        | `BaseUrl`, `ApiKey`                       | yes      | `ApiKey` | key sent as `X-Api-Key` header (kept out of logs)  |
| `Spotify`        | `BaseUrl`, `AccountsUrl`, `ClientId`, `ClientSecret` | yes | id/secret | client-credentials OAuth; bearer cached            |
| `OpenWeatherMap` | `BaseUrl`, `ApiKey`                       | yes      | `ApiKey` | location endpoint only                              |
| `Jwt`            | `SigningKey`, `Users[]`, `Issuer`, `Audience`, `AccessTokenLifetimeSeconds` | yes | `SigningKey`, passwords | key ≥ 32 bytes; ≥ 1 user          |
| `Cache`          | `TtlSeconds`, `FallbackMaxStaleSeconds`   | yes      | no     | `FallbackMaxStaleSeconds ≥ TtlSeconds`              |
| `Stats`          | `FastMaxMs`, `SlowMinMs`                  | yes      | no     | bucket thresholds; `SlowMinMs ≥ FastMaxMs`          |
| `Resilience`     | `RetryCount`, `BaseDelayMs`, `TimeoutSeconds` | yes  | no     | per-call retry/timeout                              |
| `AnomalyMonitor` | `WindowMinutes`, `ThresholdPercent`, `IntervalSeconds`, `MinimumRequests` | yes | no | background anomaly logging            |

**For the full guide** — where to obtain each credential, exact `dotnet user-secrets` commands,
priority order, and the fail-fast rules — see
[`docs/design/configuration-guide.md`](docs/design/configuration-guide.md).

---

## Endpoints

Four endpoints. The three `/api/*` **data** endpoints require a JWT bearer token;
`POST /api/auth/token` is the one public issuer. A Postman collection + environment is under
[`docs/postman/`](docs/postman/). In Development, an OpenAPI document is served at
`/openapi/v1.json`.

| Method & path                   | Auth    | Purpose                                              |
|---------------------------------|---------|------------------------------------------------------|
| `POST /api/auth/token`          | public  | Exchange credentials for a signed JWT                |
| `GET  /api/aggregate/search`    | bearer  | Unified keyword search, merged across sources        |
| `GET  /api/aggregate/location`  | bearer  | Composite location dashboard (weather + local news)  |
| `GET  /api/stats`               | bearer  | Per-provider request counts, averages, buckets       |

### POST /api/auth/token

Request body:

```json
{ "username": "alice", "password": "s3cret" }
```

Response `200 OK` (invalid credentials → `401`; missing field → `400`):

```json
{
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "tokenType": "Bearer",
  "expiresIn": 3600
}
```

Send the token on every data request: `Authorization: Bearer <accessToken>`.

### GET /api/aggregate/search

Query parameters:

| Param      | Type    | Default     | Notes                                                          |
|------------|---------|-------------|----------------------------------------------------------------|
| `query`    | string  | — *(required)* | search term fanned out to every selected source             |
| `sources`  | string  | all         | CSV subset of source keys: `code`, `news`, `music`             |
| `sortBy`   | enum    | `relevance` | `relevance` \| `date` \| `title`                               |
| `order`    | enum    | `desc`      | `asc` \| `desc`                                                |
| `from`,`to`| date    | —           | date bounds (ISO-8601)                                          |
| `language` | string  | —           | repo language filter (`code` source only)                      |
| `category` | string  | —           | post-merge filter on the normalised `category` field           |
| `page`     | int     | `1`         | page number                                                    |
| `pageSize` | int     | `10`        | items per source before merge, and merged page size            |

Example: `GET /api/aggregate/search?query=aggregator&sortBy=date&order=desc&pageSize=5`

Response `200 OK` (missing `query` → `400`). Each source reports its own `status`
(`ok` / `fallback` / `error`) and `elapsedMs`, so one failing source degrades in place without
failing the request:

```json
{
  "query": "aggregator",
  "generatedAt": "2026-12-12T10:15:30.1234567+00:00",
  "sources": {
    "code":  { "status": "ok", "count": 5, "elapsedMs": 142 },
    "news":  { "status": "ok", "count": 5, "elapsedMs": 88 },
    "music": { "status": "fallback", "count": 3, "elapsedMs": 11, "staleAsOf": "2026-12-12T10:10:02+00:00" }
  },
  "totalCount": 13,
  "items": [
    {
      "source": "code",
      "title": "owner/api-aggregator",
      "category": "repository",
      "date": "2026-11-30T08:00:00+00:00",
      "relevance": 128,
      "url": "https://github.com/owner/api-aggregator",
      "extra": { "language": "C#", "stars": 128 }
    },
    {
      "source": "news",
      "title": "Building resilient API aggregators",
      "category": "technology",
      "date": "2026-12-11T19:30:00+00:00",
      "relevance": 0.91,
      "url": "https://example.com/article",
      "extra": { "author": "J. Doe", "sourceName": "Example News" }
    }
  ]
}
```

Every item is normalised onto a common shape — `source`, `title`, `category`, `date`,
`relevance`, `url`, and a source-specific `extra` bag — so heterogeneous results (repos,
articles, tracks) merge, filter and sort in one list.

### GET /api/aggregate/location

Provide **either** `city` **or** both `lat` and `lon` (neither → `400`).

| Param          | Type   | Default  | Notes                                         |
|----------------|--------|----------|-----------------------------------------------|
| `city`         | string | —        | city name (required unless `lat`+`lon` given) |
| `lat`, `lon`   | double | —        | coordinates (both required together)          |
| `country`      | string | —        | ISO-3166 code to disambiguate / scope news    |
| `units`        | string | `metric` | `metric` (°C) \| `imperial` (°F)              |
| `lang`         | string | `en`     | weather description + news language           |
| `maxHeadlines` | int    | `5`      | number of headlines (clamped 1..20)           |

Example: `GET /api/aggregate/location?city=Athens&country=GR&units=metric&maxHeadlines=3`

Response `200 OK` — a composite with one typed, independently-degradable section per source:

```json
{
  "city": "Athens",
  "generatedAt": "2026-12-12T10:15:30+00:00",
  "weather": { "status": "ok", "tempC": 14.2, "condition": "Clear", "elapsedMs": 73 },
  "news": {
    "status": "ok",
    "count": 3,
    "headlines": [
      { "title": "Local story one", "url": "https://example.com/1", "publishedAt": "2026-12-12T07:00:00+00:00", "source": "Example News" }
    ],
    "elapsedMs": 91
  }
}
```

A failed section reports `status: "error"` with an `error` detail (or `status: "fallback"` with
`staleAsOf`) while the rest of the response still returns.

### GET /api/stats

No parameters. Returns per-provider totals, average response time, and performance buckets
(`fast` < `FastMaxMs`, `average` between the thresholds, `slow` ≥ `SlowMinMs`). Cache hits are
**not** counted — stats reflect real provider calls only.

```json
{
  "sources": [
    {
      "source": "code",
      "totalRequests": 42,
      "averageResponseMs": 137.5,
      "buckets": { "fast": 5, "average": 30, "slow": 7 }
    },
    {
      "source": "news",
      "totalRequests": 40,
      "averageResponseMs": 92.0,
      "buckets": { "fast": 28, "average": 11, "slow": 1 }
    }
  ]
}
```

### Public endpoints

| Path       | Purpose                                                        |
|------------|----------------------------------------------------------------|
| `GET /`    | HTML welcome page (links to the OpenAPI doc in Development)     |
| `GET /health` | Liveness probe (`200` with `Healthy` when the host is up)   |

Both are deliberately anonymous so a browser or monitor can reach them without a token.

---

## Running the tests

```powershell
dotnet test
```

The suite is **xUnit** (`tests/ApiAggregator.Api.Tests`), **139 tests**, and **mocks all external
HTTP** — no live provider calls, so it runs offline and deterministically. It covers the
behaviours the brief names: per-provider normalisation onto the common shape; resilience/fallback
(a failing or timing-out provider degrades without failing the request); stats recording,
bucketing at the threshold boundaries, and thread-safety under concurrent writes; JWT issue +
validation (valid → `200`; missing/expired/forged → `401`); and fail-fast startup when required
configuration is missing.

Build the whole solution with `dotnet build ApiAggregator.sln`.

---

## Extensibility

Adding a provider is intentionally a **single-file change with no endpoint edits**:

1. Implement `ISourceProvider` (search) or `ILocationProvider` (location) — map the external
   response onto `NormalizedItem` (or a typed location section).
2. Register its typed `HttpClient` in `Program.cs` and wrap it in the shared decorator
   (`ResilientCachingProvider` / `ResilientCachingLocationProvider`).

The aggregators depend on `IEnumerable<ISourceProvider>` / `IEnumerable<ILocationProvider>`, so a
newly-registered provider automatically joins the parallel fan-out, caching, stats, resilience and
logging — no controller or aggregator change. This is proven by a test that adds a fake provider
and sees it surface in results without any endpoint edit.

---

## Project layout

```
AgileActorsAssessmentTask/
├── global.json                      # pins the .NET 10 SDK (10.0.401)
├── ApiAggregator.sln
├── README.md                        # this file
├── src/ApiAggregator.Api/
│   ├── Program.cs                   # DI wiring, middleware, auth, OpenAPI
│   ├── appsettings.json             # non-secret config (base URLs, cache/stats/resilience, ...)
│   ├── Features/                    # vertical slices: Search, Location, Stats, Auth, Home
│   ├── Providers/                   # ISourceProvider / ILocationProvider + GitHub/NewsApi/Spotify/OpenWeatherMap
│   ├── Infrastructure/              # Caching, Resilience, Stats, Logging, Pipeline (shared cross-cutting)
│   ├── Models/                      # NormalizedItem, enums, location payloads
│   ├── Configuration/               # strongly-typed Options + fail-fast validation
│   └── BackgroundServices/          # AnomalyMonitor (bonus)
├── tests/ApiAggregator.Api.Tests/   # xUnit; mocks external HTTP
└── docs/
    ├── design/                      # architecture.md, ADRs, per-slice build plans, configuration-guide.md
    ├── postman/                     # Postman collection + environment
    └── reference/                   # the immutable assessment brief
```

---

## Further documentation

| Document | What it covers |
|----------|----------------|
| [`docs/design/configuration-guide.md`](docs/design/configuration-guide.md) | Every setting: where to get it, how to set it, priority order, fail-fast rules |
| [`docs/design/architecture.md`](docs/design/architecture.md) | Folder structure, provider table, requirement→implementation→test traceability |
| [`docs/design/test-catalogue.md`](docs/design/test-catalogue.md) | Plain-English description of every one of the 139 tests, grouped by area |
| [`docs/design/adr/`](docs/design/adr/) | Architecture Decision Records — the durable *why* behind each decision |
| [`docs/design/BUSINESS_REQUIREMENTS.md`](docs/design/BUSINESS_REQUIREMENTS.md) | Product/behaviour spec (API contract) |
| [`docs/reference/API_Aggregator_Assignment_II.md`](docs/reference/API_Aggregator_Assignment_II.md) | The evaluator's brief — overall source of truth (immutable) |
| [`docs/postman/`](docs/postman/) | Postman collection + environment for all four endpoints |
```
