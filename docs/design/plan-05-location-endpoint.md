# Plan 05 — Location endpoint (`GET /api/aggregate/location`) + OpenWeatherMap

- Status: **Implemented** (2026-12-12). Built in two steps — (1) the OpenWeatherMap provider + the
  `ILocationProvider` seam, (2) the `/api/aggregate/location` endpoint (NewsAPI location provider,
  `ResilientCachingLocationProvider`, `LocationAggregator`/controller). Build clean (0 warnings),
  **103 tests green** (was 74; +5 OWM, +24 endpoint/pipeline/cache/controller/config). Outstanding:
  network-dependent live run against real OpenWeatherMap/NewsAPI credentials (same category as the
  Plan 03/04 items). ADR-0009 accepted.
- Closes traceability rows (see `architecture.md` §4): completes **row 3** (second aggregation
  endpoint returning a composite object) and makes the fourth provider real. Reinforces **rows 2 &
  9** (parallel fan-out) and **rows 5, 8, 10, 11** (resilience/fallback, caching, stats, thread-safe
  stats) on a second, differently-shaped endpoint.
- Governing ADR: **ADR-0009** (location endpoint seam — sibling `ILocationProvider`, mirrored
  pipeline decorator). Also relies on **0003** (provider/feature folders), **0004** (wire models
  internal to the provider; DTOs in the feature folder; domain in `Domain/`), **0005** (interface
  seams — `ILocationProvider` and `ILocationAggregator`), **0007** (the decorator pipeline this
  slice mirrors).

## Goal

Add `GET /api/aggregate/location`, a **composite** dashboard for a place, fanning out in parallel
to **OpenWeatherMap** (current weather) and **NewsAPI** (local headlines), each wrapped in the same
cache → stats → fallback pipeline as the search providers. Response shape (`BUSINESS_REQUIREMENTS.md`
§3.2):

```jsonc
{
  "city": "Athens",
  "generatedAt": "<utc>",
  "weather": { "status": "ok", "tempC": 12.4, "condition": "Clear", "elapsedMs": 83 },
  "news":    { "status": "ok", "count": 5, "headlines": [ /* … */ ], "elapsedMs": 141 }
}
```

A failed section degrades to `fallback`/`error` in its own block while the other section still
returns — same resilience contract as search.

## Seam introduced this slice (per ADR-0009)

- `ILocationProvider` — `string Section { get; }` + `Task<LocationSectionResult> GetAsync(
  ProviderLocationQuery, CancellationToken)`. Never throws (failure → `SourceStatus.Error`).
- `ProviderLocationQuery` — `City`, `Lat`, `Lon`, `Country`, `Units`, `Lang`, `MaxHeadlines`.
- `LocationSectionResult` — `Section`, `SourceStatus Status`, `long ElapsedMs`, `string? Error`,
  `DateTimeOffset? StaleAsOf`, `object? Payload` (one of the section records below). Factory helpers
  `Ok(section, payload, elapsedMs)` / `Failed(section, elapsedMs, error)` mirror `ProviderResult`.
- Section payload records (domain, `Domain/`): `WeatherData { double TempC; string Condition }` and
  `NewsHeadlines { IReadOnlyList<Headline> Items }` with `Headline { string Title; string? Url;
  DateTimeOffset? PublishedAt; string? Source }`.
- `ResilientCachingLocationProvider` — decorator mirroring `ResilientCachingProvider` (cache → stats
  → `stale-if-error` fallback) over `ILocationProvider`.
- `CacheKey.For(string section, ProviderLocationQuery)` — overload with a `loc|` prefix so location
  entries never collide with search entries in the shared cache.

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                    # CHANGE: register OpenWeatherMapOptions
│                                                 #   (ValidateDataAnnotations + ValidateOnStart);
│                                                 #   add OWM typed HttpClient (same handler order:
│                                                 #   resilience OUTSIDE logging); register the two
│                                                 #   ILocationProviders each wrapped in
│                                                 #   ResilientCachingLocationProvider; register
│                                                 #   ILocationAggregator -> LocationAggregator
├── appsettings.json                              # CHANGE: OpenWeatherMap section (non-secret:
│                                                 #   BaseUrl). ApiKey is a secret → user-secrets/env.
├── Configuration/
│   └── OpenWeatherMapOptions.cs                  # NEW: BaseUrl (required, absolute URI),
│                                                 #   ApiKey (required — OWM unusable without it)
├── Models/
│   └── LocationPayloads.cs                       # NEW: WeatherData, NewsHeadlines, Headline records
├── Providers/
│   ├── ILocationProvider.cs                      # NEW: the location seam (ADR-0009)
│   ├── ProviderLocationQuery.cs                  # NEW: normalised location input
│   ├── LocationSectionResult.cs                  # NEW: per-section result + metadata (domain)
│   ├── OpenWeatherMap/
│   │   ├── OpenWeatherMapProvider.cs             # NEW: ILocationProvider; Section => Weather
│   │   └── OpenWeatherMapWireModels.cs           # NEW: internal records for /data/2.5/weather
│   └── NewsApi/
│       └── NewsApiLocationProvider.cs            # NEW: ILocationProvider; Section => News;
│                                                 #   reuses existing NewsApi wire models
├── Infrastructure/
│   ├── Pipeline/
│   │   └── ResilientCachingLocationProvider.cs   # NEW: decorator mirroring ResilientCachingProvider
│   └── Caching/
│       └── CacheKey.cs                           # CHANGE: add For(section, ProviderLocationQuery)
└── Features/
    └── Location/
        ├── LocationController.cs                 # NEW: GET /api/aggregate/location
        ├── LocationRequest.cs                    # NEW: [FromQuery] city/lat/lon/country/units/lang/maxHeadlines
        ├── LocationResponse.cs                   # NEW: composite { city, generatedAt, weather, news }
        ├── ILocationAggregator.cs               # NEW: seam so the controller is unit-testable (ADR-0005)
        └── LocationAggregator.cs                # NEW: fan-out + map each Section into the response

tests/ApiAggregator.Api.Tests/
├── Providers/
│   ├── OpenWeatherMapProviderTests.cs            # normalisation (metric/imperial) + failure degradation
│   └── NewsApiLocationProviderTests.cs           # headline normalisation + maxHeadlines cap + failure
├── Features/
│   └── LocationAggregatorTests.cs                # composite shaping; one section fails -> other still ok
├── Infrastructure/
│   └── ResilientCachingLocationProviderTests.cs  # cache hit / stats record / stale-if-error fallback
└── (reuse TestWebApplicationFactory for any host-boot/integration assertions)
```

> Reuse existing test helpers — `TestHelpers/FakeHttpMessageHandler.cs`,
> `TestHelpers/FakeTimeProvider.cs`, `TestHelpers/CapturingLogger.cs`, and
> `TestWebApplicationFactory` — do **not** add new HTTP-mocking helpers (CLAUDE.md "reusable
> helpers"). `TestWebApplicationFactory` must be extended to supply the required
> `OpenWeatherMap:ApiKey` so the host still boots.

## Per-provider integration detail

### OpenWeatherMap (`weather`)
- **Call:** `GET {BaseUrl}/data/2.5/weather?{q=city[,country] | lat=&lon=}&units={units}&lang={lang}
  &appid={ApiKey}`. OWM only accepts the key as the `appid` **query** param — there is no header
  option. This is an accepted exception to the "key out of logged URLs" preference used for NewsAPI;
  record the reasoning in the plan/PR, and note that the provider logging handler will show `appid`
  in the URL for OWM. (Alternative considered: redact `appid` in `ProviderLoggingHandler` — deferred;
  do not add redaction logic for one param in this slice.)
- **Normalise** `→ WeatherData`: `TempC = main.temp` (OWM returns temp already in the requested unit
  system; when `units=imperial` the value is °F — store the numeric as returned and let `units` in
  the request document the scale; field name stays `tempC` per the committed response shape, with a
  note), `Condition = weather[0].main`. Consider also surfacing `description`, `humidity`, `windSpeed`
  in a small `extra`-style section if cheap — optional.
- **Failure:** non-2xx (e.g. 404 city-not-found, 401 bad key) / deserialize failure → caught →
  `LocationSectionResult.Failed(Weather, …)`. Never throws.
- **Config:** `OpenWeatherMapOptions` — `BaseUrl` required + absolute-URI validated (mirror
  `GitHubOptions`/`NewsApiOptions`); `ApiKey` **required** (fail-fast; OWM is unusable without it).

### NewsAPI location (`news`)
- **Call:** reuse `/v2/everything?q={city}` (optionally AND the country/`language=lang`), `pageSize =
  MaxHeadlines`, key via the existing `X-Api-Key` header (unchanged). Reuses the NewsAPI typed client
  and wire models already registered in Plan 04.
- **Normalise** `article → Headline`: `Title`, `Url`, `PublishedAt = publishedAt`,
  `Source = source?.name`. Cap at `MaxHeadlines` (default 5, max 20).
- **Failure:** non-2xx / deserialize failure → `LocationSectionResult.Failed(News, …)`. Never throws.
- **Stats note:** this records under the **`news`** key — the same bucket as NewsAPI search, which is
  correct (one external API). Only the **cache** key differs (the `loc|` prefix), so a news search and
  a news location call do not share a cache entry.

## Technical decisions specific to this slice

- **Sibling seam, mirrored pipeline (ADR-0009).** Location providers do not implement
  `ISourceProvider`; `LocationAggregator` fans out over `IEnumerable<ILocationProvider>` and maps by
  `Section`. Each provider is registered wrapped in `ResilientCachingLocationProvider`, so caching,
  stats and fallback come for free — the location endpoint is not a second-class citizen w.r.t. the
  graded cross-cutting concerns.
- **`city` XOR `lat`/`lon` validation in the controller.** `city` is required *unless* both `lat`
  and `lon` are supplied; neither present → `400`. Mirrors `SearchController`'s up-front
  `BadRequest` guard rather than pushing validation into the aggregator.
- **OWM key in the query string is unavoidable.** Documented above; no new redaction logic this
  slice.
- **Sub-order: OWM first, then NewsAPI-location, then the endpoint.** Land the new provider + seam
  with unit tests, then the reused-News location path, then wire the controller/aggregator and
  compose the response.
- **Secrets are required config (no silent fallback).** `OpenWeatherMap:ApiKey` missing → startup
  throws (`ValidateDataAnnotations` + `ValidateOnStart`), consistent with CLAUDE.md and row 13. No
  memory exception needed (no default is being added).

## Explicitly out of scope for this slice (lands later)

- JWT auth / `[Authorize]` on the data endpoints + `POST /api/auth/token` → **Plan 06**. (The
  location endpoint ships unauthenticated in this slice and is protected in Plan 06 alongside the
  others — same as search today.)
- Anomaly background service (bonus) → **Plan 07**.
- README / Postman collection for `/api/aggregate/location` → **Plan 08** docs pass (the
  configuration-guide already covers the OpenWeatherMap key; only verify it stays in sync).

## Test plan

Mock all HTTP via `FakeHttpMessageHandler`; `FakeTimeProvider` for cache/stale timing; never hit
live providers. Mirror the style of `GitHubProviderTests` / `NewsApiProviderTests` and
`ResilientCachingProviderTests`.

1. **OWM — normalisation (metric).** Canned `/data/2.5/weather` payload → `WeatherData` with correct
   `TempC`/`Condition`; `Status = Ok`; `ElapsedMs` set.
2. **OWM — query building.** `city`+`country` → `q=city,country`; `lat`/`lon` path → `lat=&lon=`;
   `units`/`lang`/`appid` present in the URL.
3. **OWM — failure degrades.** 404/401/malformed JSON → `Status = Error`, `Payload` null, `Error`
   populated; no exception escapes.
4. **NewsAPI-location — normalisation + cap.** Canned `/v2/everything` with > `MaxHeadlines`
   articles → exactly `MaxHeadlines` `Headline`s with correct `Title`/`Url`/`PublishedAt`/`Source`.
5. **NewsAPI-location — failure degrades.** 500 → `Status = Error`, no headlines; no throw.
6. **LocationAggregator — composite shaping.** Both sections `ok` → response has `city`,
   `generatedAt`, typed `weather` and `news` blocks with per-section `status`/`elapsedMs`.
7. **LocationAggregator — partial failure.** Weather `Error`, news `Ok` (and vice-versa) → the failed
   block shows `error`, the other still returns data; endpoint would be `200`.
8. **LocationAggregator — parallelism.** Two providers each delayed by *d* → total ≈ *d*, not 2*d*
   (mirror the search concurrency test).
9. **ResilientCachingLocationProvider.** (a) fresh cache hit short-circuits (inner not called, stats
   not recorded); (b) miss records elapsed to the stats store under the section key; (c) inner
   `Error` with a bounded-stale entry → served as `Fallback` with `StaleAsOf`; (d) `loc|` cache key
   does not collide with a search key for the same source.
10. **Controller validation.** No `city` and no `lat`/`lon` → `400`; `lat`+`lon` only → `200`.
11. **Fail-fast config.** Missing `OpenWeatherMap:ApiKey` → host start throws (via
    `TestWebApplicationFactory` without the secret).

## Acceptance criteria

- `dotnet build` (0 warnings) and `dotnet test` succeed; all Plan-05 tests green.
- `SearchController`/`SearchAggregator` and the existing providers' search paths are unchanged; the
  only edits outside new files are `Program.cs` DI wiring, `appsettings.json`, and the `CacheKey`
  overload.
- With real keys configured, `GET /api/aggregate/location?city=Athens` returns the composite object
  with both `weather` and `news` sections `ok` and per-section `elapsedMs`; `GET /api/stats` now
  reports a `weather` source and the `news` bucket reflects both search and location usage.
- Omitting `OpenWeatherMap:ApiKey` makes startup throw (fail-fast).
- Forcing one section to fail (bad key / bad city) degrades only that section to `error`/`fallback`
  while the request still returns `200` with the other section.

## Verification

```
dotnet build
dotnet test
# user-secrets (never commit): OpenWeatherMap:ApiKey   (NewsApi:ApiKey already set in Plan 04)
dotnet run --project src/ApiAggregator.Api
# GET /api/aggregate/location?city=Athens
#   observe: { city, generatedAt, weather {ok, tempC, condition, elapsedMs}, news {ok, count, headlines[], elapsedMs} }
# GET /api/aggregate/location?lat=37.98&lon=23.73
# GET /api/stats
#   observe: weather source present; news totals include location calls
```

## Follow-ups (after the slice lands)

- Update `architecture.md` §5 build-order line 5 status and the §4 traceability (row 3) to "done".
- Remove the Plan-05 line from `Issues - Pending Items.md` pending section and add a completed entry;
  as with Plans 03/04, add a network-dependent "live end-to-end verification" pending item (OWM +
  location composite proven by unit tests, not yet observed against live OWM).
- Mark **ADR-0009** `Accepted` is already done; no superseding needed unless the seam changes.
- Confirm `configuration-guide.md` OpenWeatherMap section stays in sync (it already enumerates the
  key).
