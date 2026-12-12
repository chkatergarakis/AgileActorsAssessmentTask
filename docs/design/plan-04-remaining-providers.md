# Plan 04 — Remaining providers (NewsAPI, Spotify)

- Status: **Implemented** (2026-12-12). NewsAPI and Spotify both landed behind the existing
  `ISourceProvider` seam with no controller/aggregator change; build clean (0 warnings), 74 tests
  green (+4 NewsAPI, +10 Spotify). ADR-0008 (Spotify token caching) written and accepted.
  Outstanding: network-dependent live run against real NewsAPI/Spotify credentials. OpenWeatherMap
  remains deferred to Plan 05 (location endpoint/seam) per the scope decision below.
- Closes traceability rows (see `architecture.md` §4): proves **row 1** (easy to add an API —
  each provider is one `ISourceProvider` + DI registration, no controller/aggregator edit) and
  finally makes **rows 2 & 9** (≥3 external APIs fetched in parallel) real with live providers
  rather than fakes.
- Relevant ADRs: **0003** (feature/shared folders — providers live under `Providers/<Name>/`),
  **0004** (each provider owns its `internal` wire models; domain types stay in `Models/`),
  **0005** (interface seams), **0007** (every provider is wrapped in the same
  `ResilientCachingProvider` pipeline — cache → stats → fallback — just by registering it wrapped).
  A **new ADR-0008** is proposed in this slice for the Spotify client-credentials token flow.

## Goal

Add the remaining **search** providers behind the existing `ISourceProvider` seam so
`GET /api/aggregate/search` fans out over **three real external APIs in parallel** (GitHub + the
two added here). Each provider:

- implements `ISourceProvider.SearchAsync`, normalising its wire payload onto `NormalizedItem`;
- is a typed `HttpClient` with the **same** handler order as GitHub (resilience outside, logging
  inside — `Program.cs:90-95`);
- is registered **wrapped in `ResilientCachingProvider`** exactly like GitHub (`Program.cs:99-103`),
  so caching / stats / fallback apply automatically;
- ships with unit tests (normalisation + failure degradation), mocking all HTTP.

Because `SearchAggregator` depends on `IEnumerable<ISourceProvider>` and fans out with
`Task.WhenAll` (`SearchAggregator.cs:37-38`), **no controller or aggregator code changes** — that
is the point of the slice and the proof of row 1.

1. **NewsAPI** (`SourceKeys.News` = `news`) — API key in query/header; `/v2/everything`.
2. **Spotify** (`SourceKeys.Music` = `music`) — OAuth client-credentials token flow (cache the
   bearer until expiry), then `/v1/search?type=track`.

## Scope decision — OpenWeatherMap is **not** in this slice

The build order in `architecture.md` §5 lists slice 4 as "NewsAPI, Spotify, **OpenWeatherMap**".
But `ISourceProvider` is **search-only** (`SearchAsync`, `ISourceProvider.cs:18`) and OpenWeatherMap
is **location-only** — it feeds `GET /api/aggregate/location`, never `/search`
(`BUSINESS_REQUIREMENTS.md` §2, the table marks OWM `search` = —). There is no `/search` behaviour
for OWM to implement through the current seam.

**Decision: OWM moves to Plan 05**, built together with the `location` endpoint and whatever
location-capable provider seam that endpoint introduces (a `location` method on `ISourceProvider`,
or a sibling `ILocationProvider` — to be decided in Plan 05). Plan 04 therefore covers the two
genuinely search-capable remaining providers. This is a scoping refinement, not a scope cut; the
architecture §5 build-order line and the issues log should be updated to reflect it (see
"Follow-ups" below).

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                    # CHANGE: register NewsApiOptions + SpotifyOptions
│                                                 #   (ValidateDataAnnotations + ValidateOnStart);
│                                                 #   add two typed HttpClients with the same handler
│                                                 #   order as GitHub; register the Spotify token
│                                                 #   provider + auth handler; wrap each new provider
│                                                 #   in ResilientCachingProvider (mirror lines 99-103)
├── appsettings.json                              # CHANGE: NewsApi + Spotify sections (non-secret:
│                                                 #   BaseUrl[s]; secrets go in user-secrets/env — see
│                                                 #   configuration-guide). No in-code defaults.
├── Configuration/
│   ├── NewsApiOptions.cs                         # NEW: BaseUrl (required, absolute URI), ApiKey (required)
│   └── SpotifyOptions.cs                         # NEW: BaseUrl + AccountsUrl (required, absolute URI),
│                                                 #   ClientId (required), ClientSecret (required)
├── Providers/
│   ├── NewsApi/
│   │   ├── NewsApiProvider.cs                    # NEW: ISourceProvider; Source => SourceKeys.News
│   │   └── NewsApiWireModels.cs                  # NEW: internal records for /v2/everything response
│   └── Spotify/
│       ├── SpotifyProvider.cs                    # NEW: ISourceProvider; Source => SourceKeys.Music
│       ├── SpotifyWireModels.cs                  # NEW: internal records (search response + token response)
│       ├── ISpotifyTokenProvider.cs             # NEW: Task<string> GetAccessTokenAsync(ct)
│       ├── SpotifyTokenProvider.cs              # NEW: client-credentials flow; caches bearer until expiry
│       └── SpotifyAuthHandler.cs               # NEW: DelegatingHandler → attaches Bearer to search calls
└── (no changes to Features/, Models/, SearchAggregator, SearchController)

tests/ApiAggregator.Api.Tests/
├── Providers/
│   ├── NewsApiProviderTests.cs                   # normalisation + failure degradation (see Test plan)
│   └── SpotifyProviderTests.cs                   # normalisation + failure degradation
└── Spotify/
    └── SpotifyTokenProviderTests.cs              # token fetched once, reused within expiry, refetched after
```

> Reuse existing test helpers: `TestHelpers/FakeHttpMessageHandler.cs` (canned/queued responses),
> `TestHelpers/FakeTimeProvider.cs` (token-expiry timing), `TestHelpers/CapturingLogger.cs`. Do **not**
> write new HTTP-mocking helpers — extend these if needed (CLAUDE.md "reusable helpers").

## Per-provider integration detail

### NewsAPI (`news`)
- **Call:** `GET {BaseUrl}/v2/everything?q={query}&pageSize={PageSize}` plus `from`/`to`
  (`yyyy-MM-dd`) when `ProviderSearchQuery.From`/`.To` are set. API key via the **`X-Api-Key`
  header** (preferred over the `apiKey` query param so it never lands in request-URL logs — the
  provider logging handler logs full URLs, `ProviderLoggingHandler`). `Language` is ignored
  (NewsAPI `language` expects an ISO code, not a repo language — don't map it).
- **Normalise** `article → NormalizedItem`: `Title = article.title`,
  `Date = article.publishedAt`, `Url = article.url`, `Category = article.source?.name`
  (gives the category filter something meaningful for news), `Relevance = 0` (NewsAPI `/everything`
  returns no numeric score; relevance ordering across sources is by the other providers' scores).
  `Extra`: `author`, `description`, `sourceName`.
- **Failure:** non-2xx / deserialize failure → caught, `ProviderResult.Failed(Source, …)` (mirror
  `GitHubProvider.cs:47-52`). Never throws.
- **Config:** `NewsApiOptions` — `BaseUrl` required + absolute-URI validated (mirror
  `GitHubOptions`); `ApiKey` **required** (unlike GitHub's optional token — NewsAPI is unusable
  without it, so fail-fast at startup, no silent fallback).

### Spotify (`music`)
- **Auth — client-credentials flow (ADR-0008, proposed):** `POST {AccountsUrl}/api/token` with
  `grant_type=client_credentials` and HTTP Basic `client_id:client_secret`, returns
  `{ access_token, token_type, expires_in }`. `SpotifyTokenProvider` fetches and **caches the
  bearer until just before `expires_in`** (refresh with a small safety margin, e.g. −30 s),
  guarding the refresh with a `SemaphoreSlim` so concurrent fan-out calls don't stampede the token
  endpoint. `TimeProvider`-driven expiry (testable). `SpotifyAuthHandler` (a `DelegatingHandler` on
  the *search* client) calls the token provider and sets `Authorization: Bearer` per request.
- **Call:** `GET {BaseUrl}/v1/search?q={query}&type=track&limit={PageSize}`.
- **Normalise** `track → NormalizedItem`: `Title = track.name`, `Relevance = track.popularity`
  (0–100, Spotify's own signal), `Url = track.external_urls.spotify`, `Date = null` (no reliable
  item date; `album.release_date` has mixed precision — keep out of the sort key). `Category`:
  leave null (tracks have no cross-source category). `Extra`: `artists` (joined names), `album`,
  `durationMs`, `previewUrl`.
- **Failure:** token fetch failure **or** search non-2xx → caught → `ProviderResult.Failed`. A
  token failure degrades only the `music` source, not the whole request.
- **Config:** `SpotifyOptions` — `BaseUrl` + `AccountsUrl` required + absolute-URI validated;
  `ClientId` + `ClientSecret` **required** (fail-fast; secrets live in user-secrets/env per the
  configuration guide, never committed).

## Technical decisions specific to this slice

- **Same pipeline, no new seam.** Each provider is registered identically to GitHub: typed
  `HttpClient` → `AddResilienceHandler("provider-http", …)` (outside) → `AddHttpMessageHandler
  <ProviderLoggingHandler>()` (inside) → wrapped in `ResilientCachingProvider`. Caching key stays
  `CacheKey.For(Source, query)` (already per-source, collision-free — `CacheKey.cs:14`); stats,
  fallback and logging come for free. This is the structural proof of row 1 — adding a provider
  touched no `Features/` code.
- **Secrets are required config, not optional.** GitHub's token is the one genuinely optional
  credential (public search works without it). NewsAPI's key and Spotify's client id/secret are
  **mandatory** — a missing value fails fast at startup (`ValidateDataAnnotations` +
  `ValidateOnStart`), consistent with the no-silent-fallback rule (CLAUDE.md) and row 13. No memory
  exception is needed (we are *not* adding a default).
- **Spotify token caching is provider-local, not via `ICacheService`.** The bearer is a
  credential, not a search payload; keeping it in a dedicated `SpotifyTokenProvider` (semaphore +
  `TimeProvider`) keeps it off the shared cache/stats/fallback path and avoids it ever surfacing in
  a `sources` block or `/api/stats`. (ADR-0008 to record this.)
- **API key via header, not query string.** So the key never appears in the full-URL lines emitted
  by `ProviderLoggingHandler`.
- **Sub-order: NewsAPI first, then Spotify.** NewsAPI is a straight header-auth GET and lands the
  three-provider parallel fan-out quickly; Spotify adds the more involved token flow on top of a
  proven seam.

## Explicitly out of scope for this slice (lands later)

- **OpenWeatherMap** and `GET /api/aggregate/location` → **Plan 05** (see scope decision above).
- JWT auth / `[Authorize]` on the data endpoints and `POST /api/auth/token` → **Plan 06**.
- Anomaly background service (bonus) → **Plan 07**.
- README / Postman / configuration-guide updates for the new provider keys → **Plan 08** docs pass
  (the configuration-guide already enumerates the NewsAPI key and Spotify client id/secret; only
  verify it stays in sync).

## Test plan

Mock all HTTP via `FakeHttpMessageHandler`; use `FakeTimeProvider` for token expiry; never hit live
providers. Mirror the style of `GitHubProviderTests.cs`.

1. **NewsAPI — normalisation.** A canned `/v2/everything` payload with ≥2 articles maps to
   `NormalizedItem`s with correct `Title`/`Date`/`Url`/`Category`(source name)/`Extra`; `Relevance`
   is 0; `Status = Ok`; `ElapsedMs` set.
2. **NewsAPI — date bounds.** `From`/`To` set → request URL carries `from=`/`to=` in `yyyy-MM-dd`;
   unset → absent. API key is sent as `X-Api-Key` header, **not** in the URL.
3. **NewsAPI — failure degrades.** Handler returns 500 (or malformed JSON) → `ProviderResult`
   has `Status = Error`, no items, `Error` populated; no exception escapes.
4. **Spotify — token flow.** First search triggers one `POST /api/token`; a second search within
   `expires_in` reuses the cached bearer (**token endpoint hit once**). Advance `FakeTimeProvider`
   past expiry → next search refetches the token.
5. **Spotify — concurrent token fetch.** N parallel `SearchAsync` calls on a cold cache trigger the
   token endpoint **once** (semaphore guard — no stampede).
6. **Spotify — normalisation.** Canned `/v1/search?type=track` payload maps to items with
   `Title = name`, `Relevance = popularity`, joined `artists`/`album` in `Extra`, `Date = null`,
   `Authorization: Bearer <token>` on the search request.
7. **Spotify — failure degrades.** (a) token endpoint 401 → `music` source `Error`, (b) search 500
   → `music` source `Error`; neither throws.
8. **Row-1 regression guard (optional but cheap).** A test that builds the host / provider list and
   asserts GitHub + News + Music are all present as `ISourceProvider`s without any `Features/` type
   having changed — documents that adding providers needed no endpoint edit.

## Acceptance criteria

- `dotnet build` (0 warnings) and `dotnet test` succeed; all Plan-04 tests green.
- `SearchController` and `SearchAggregator` are byte-for-byte unchanged; the only edits are DI
  wiring in `Program.cs`, two new `Configuration/` options, and the new `Providers/` folders + tests.
- Running the API with real keys configured: `GET /api/aggregate/search?query=aggregator` fans out
  to GitHub + NewsAPI + Spotify; the response `sources` block shows all three with `ok` status and
  per-source `elapsedMs`; `GET /api/stats` reports three sources.
- Omitting `NewsApi:ApiKey` or either Spotify credential makes startup throw (fail-fast); GitHub
  token remains optional.
- Forcing one provider to fail (bad base URL / revoked key) degrades only that source to
  `error`/`fallback` while the request still returns 200 with the other two sources — the existing
  `ResilientCachingProvider` behaviour, now demonstrated across three live providers.

## Verification

```
dotnet build
dotnet test
# user-secrets (never commit): NewsApi:ApiKey, Spotify:ClientId, Spotify:ClientSecret
dotnet run --project src/ApiAggregator.Api
# GET /api/aggregate/search?query=aggregator
#   observe: sources { code, news, music } each ok with elapsedMs; merged/sorted items
# GET /api/stats
#   observe: three sources with totalRequests / averageResponseMs / buckets
```

## Follow-ups (after the slice lands)

- Update `architecture.md` §5 build-order line 4 to read "NewsAPI, Spotify" and move OWM to the
  line-5 `location` slice (reflecting the scope decision above).
- Remove the Plan-04 pending line(s) from `Issues - Pending Items.md` and add a completed entry.
- Write **ADR-0008** (Spotify client-credentials token caching) once the approach is confirmed.
