# Issues & Pending Items

Pending items on top (most critical first); completed items below.

## Pending

- **Two parallelism tests are wall-clock-timing-sensitive (potential flakiness).**
  `SearchAggregatorTests.Fans_out_providers_in_parallel_so_total_time_tracks_the_slowest` and the
  `LocationAggregatorTests` equivalent assert total elapsed `< 350ms` for two 200ms-delay providers to
  distinguish parallel from sequential fan-out. Under heavy machine load (observed once immediately
  after a full `dotnet build`) they can exceed the ceiling and fail, then pass on a clean re-run. They
  prove real behaviour but are timing-coupled. Consider making them robust (e.g. assert via a gate/
  barrier that both providers were in-flight concurrently, rather than a wall-clock ceiling) so they
  can't jitter in CI. Not caused by the Program.cs refactor (the aggregators are unchanged and these
  tests bypass DI).
- **Plan 05 — live end-to-end verification pending (network-dependent).** OpenWeatherMap
  normalisation, the location composite (weather + news), parallel fan-out and the location cache/
  stats/fallback pipeline are proven by unit tests but not yet observed against the live providers
  (needs a real OpenWeatherMap key in user-secrets; NewsAPI key already configured in Plan 04). Same
  category as the Plan 03/04 items below.
- **Plan 04 — live end-to-end verification pending (network-dependent).** NewsAPI + Spotify
  normalisation, the three-provider parallel fan-out, and Spotify's token caching are proven by
  unit tests but not yet observed against the live providers (needs a real NewsAPI key and Spotify
  client id/secret in user-secrets). Same category as the Plan 03 GitHub item below.
- **Plan 03 — live end-to-end verification pending (network-dependent).** Cache-hit-on-second-call,
  `/api/stats` population, and stale-if-error fallback are proven by unit tests but not yet
  observed against live GitHub.

## Completed

### Config-validation tests made hermetic to developer user-secrets (2026-12-12)

The three fail-fast config tests (`StartupConfigValidationTests.Missing_openweathermap_api_key_fails_fast_at_startup`
and the two `JwtOptionsValidationTests` omission cases) booted a bare `WebApplicationFactory<Program>`
in the default **Development** environment, which loads the project's **user-secrets**. On a machine
with those secrets set (this one has OWM/NewsApi/Spotify keys + `Jwt:SigningKey`/`Jwt:Users`), the
"omitted" key was still supplied, so the host did not fail fast and the tests failed locally while
passing in CI. Discovered during Plan 07, not caused by it.

Fix: new `TestHelpers/ConfigValidationHost` runs the validation host in a non-Development environment
(`"Testing"`) so user-secrets are never loaded (`appsettings.json` still loads for the non-secret
shape), and exposes one complete valid secret set. Each negative test now starts from that full set
and removes/breaks exactly the one key under test, so the thrown `OptionsValidationException` is
attributable to that key. `StartupConfigValidationTests`, `JwtOptionsValidationTests`, and the new
`AnomalyMonitorOptionsValidationTests` all use the helper. Verified on this machine (user-secrets
present): **139/139 green** with no environment override needed.

### Anomaly-logging background service — Plan 07 (2026-12-12)

Implemented the bonus anomaly monitor (ADR-0011, `plan-07-anomaly-monitor.md`, architecture row 14):

- **`BackgroundServices/AnomalyMonitor`**: a hosted `BackgroundService` whose `PeriodicTimer`
  (constructed with the injected `TimeProvider`) paces calls to a synchronous, unit-testable
  `Evaluate()`. For each source it logs one structured `Warning` (via `[LoggerMessage]` source-gen —
  `source`, `recentAverageMs`, `overallAverageMs`, `ratioPercent`, `windowMinutes`) when the
  recent-window average exceeds the overall average by more than the configured threshold. Two guards:
  `OverallAverageMs > 0` (no-data/divide-by-zero) and `RecentRequests >= MinimumRequests` (noise).
- **Rolling window added to the stats store** without touching `GET /api/stats`: `ProviderStat` gained
  a `ConcurrentDictionary<long, MinuteBucket>` keyed by minute epoch (lock-free `GetOrAdd` +
  `Interlocked`, memory bounded by prune-on-read + a write-side retention cap); `InMemoryStatsStore`
  now takes `TimeProvider` and exposes `WindowSnapshot(window)` returning recent-vs-overall averages
  per source. `IStatsStore.Record`'s signature is unchanged, so the `ResilientCaching*` decorators and
  their tests were untouched (only the two that construct the store directly pass the clock they
  already had).
- **`AnomalyMonitorOptions`** (`ValidateDataAnnotations` + `ValidateOnStart`): `WindowMinutes`,
  `ThresholdPercent`, `IntervalSeconds`, `MinimumRequests`, all required and positive (no in-code
  defaults, no `Enabled` toggle). Non-secret shape in `appsettings.json`.
- +10 tests (5 `AnomalyMonitorTests`, 4 window math/concurrency cases in `InMemoryStatsStoreTests`,
  1 `AnomalyMonitorOptionsValidationTests` `[Theory]`). Build clean (0 warnings); **139 tests green**
  (after the config-validation test-isolation fix below).

Like Plan 06, the monitor is self-contained (reads the in-memory store, no external provider), so there
is **no** network-dependent live-verification follow-up for this slice.

### JWT bearer authentication — Plan 06 (2026-12-12)

Implemented the committed JWT slice (ADR-0010, `plan-06-jwt-auth.md`, architecture rows 12 & 13):

- **`Features/Auth/`**: `AuthController` (`[AllowAnonymous] POST /api/auth/token`), `TokenRequest`/
  `TokenResponse` DTOs, and `ITokenService`/`TokenService` (HS256 minting via
  `JwtSecurityTokenHandler`, `TimeProvider`-driven `iat`/`exp`, fixed-time credential compare that
  never reveals which field was wrong).
- **`[Authorize]`** on the three data controllers (`SearchController`, `LocationController`,
  `StatsController`); `POST /api/auth/token`, `/`, and `/health` stay public. `UseAuthentication`/
  `UseAuthorization` wired after HTTPS redirection and before `MapControllers`, with the logging
  middleware still outermost (401s stay correlated). JWT bearer validation params built from the
  validated `JwtOptions` (single source of truth); `ClockSkew` tightened to 30s.
- **`JwtOptions`** (fail-fast `ValidateDataAnnotations` + `ValidateOnStart`): required `SigningKey`
  (≥ 32 bytes for HS256), `Issuer`, `Audience`, positive `AccessTokenLifetimeSeconds`, and a
  non-empty `Users` list — missing/short/empty aborts startup (row 13). Non-secret shape in
  `appsettings.json`; `SigningKey` + user passwords are secrets.
- `TestWebApplicationFactory` extended with the Jwt secrets + `CreateBearerToken`/
  `CreateAuthenticatedClient` helpers; `StatsEndpointTests` updated to send a bearer. +23 tests
  (`TokenServiceTests`, `AuthControllerTests`, `AuthEndpointTests`, `JwtOptionsValidationTests`).
- Pinned **Microsoft.Bcl.Cryptography 10.0.16** to clear NU1903 (GHSA-jhxf-6qff-p2jg) pulled
  transitively via the JwtBearer package. Build clean (0 warnings); **126 tests green** (was 103).

Auth is self-contained (no external provider), so — unlike Plans 03/04/05 — there is **no
network-dependent live-verification follow-up** for this slice.

### Location endpoint + OpenWeatherMap — Plan 05 (2026-12-12)

Added the second aggregation endpoint, `GET /api/aggregate/location`, a composite dashboard, and
the fourth provider — built in the two steps requested (ADR-0009, `plan-05-location-endpoint.md`,
architecture row 3):

- **Location seam** (`Providers/`): `ILocationProvider` (sibling of `ISourceProvider`),
  `ProviderLocationQuery`, `LocationSectionResult` (typed `object? Payload`); payload records
  `WeatherData`/`NewsHeadlines`/`Headline` in `Models/LocationPayloads.cs`.
- **Step 1 — OpenWeatherMap** (`Providers/OpenWeatherMap/`): `/data/2.5/weather`; key as the
  required `appid` query param (no header option — accepted log-URL exposure); `OpenWeatherMapOptions`
  with `ApiKey` required (fail-fast). +5 tests.
- **Step 2 — endpoint**: `NewsApiLocationProvider` (reuses NewsAPI wire models, records in the same
  `news` stats bucket); `ResilientCachingLocationProvider` decorator mirroring the search pipeline
  (cache → stats → stale-if-error); `CacheKey.For(section, ProviderLocationQuery)` with a `loc|`
  prefix so location entries never collide with search; `Features/Location/` (controller +
  request/response DTOs + `LocationAggregator`). +19 tests (news provider, aggregator, location
  pipeline, cache-key isolation, controller validation, OWM fail-fast config).
- Each location provider registered wrapped in `ResilientCachingLocationProvider`; `SearchController`/
  `SearchAggregator` and the search providers unchanged. `TestWebApplicationFactory` supplies the new
  `OpenWeatherMap:ApiKey`. Build clean (0 warnings); **103 tests green** (was 74).

### Remaining search providers — Plan 04 (2026-12-12)

Implemented the two remaining **search** providers behind the existing `ISourceProvider` seam with
no controller/aggregator change (proves "easy to add an API"; makes the ≥3-APIs-in-parallel
requirement real with GitHub + NewsAPI + Spotify):

- **NewsAPI** (`Providers/NewsApi/`): `/v2/everything`; key sent as `X-Api-Key` header (kept out of
  logged URLs); `NewsApiOptions` with `ApiKey` required (fail-fast). +4 tests.
- **Spotify** (`Providers/Spotify/`): OAuth client-credentials via singleton `SpotifyTokenProvider`
  (SemaphoreSlim-guarded, `TimeProvider`-driven expiry, resolved through `IHttpClientFactory`),
  `SpotifyAuthHandler` attaches the bearer; `SpotifyOptions` with client id/secret required.
  ADR-0008 records the token-caching decision. +10 tests.
- Each registered wrapped in `ResilientCachingProvider` exactly like GitHub. `TestWebApplicationFactory`
  (new reusable test host) supplies the required secrets so integration tests boot.
- `UserSecretsId` added to the API csproj; `docs/design/configuration-guide.md` authored.
- Build clean (0 warnings); **74 tests green** (was 60).

**Scope note (resolved):** `architecture.md` §5 originally listed OpenWeatherMap in slice 4, but
`ISourceProvider` is search-only and OWM is location-only, so OWM was moved to Plan 05 (location
endpoint/seam). §5 lines 4/5 updated to match; see `plan-04-remaining-providers.md` "Scope decision".

### Cross-cutting slice — Plan 03 (2026-12-12)

Implemented the three graded cross-cutting concerns on the GitHub skeleton (ADR-0007,
`docs/design/plan-03-cross-cutting.md`, architecture rows 5, 8, 10, 11):

- **Thread-safe stats store** (`Infrastructure/Stats/`): `IStatsStore` + `InMemoryStatsStore`
  (`ConcurrentDictionary` + `Interlocked` `ProviderStat`), per-source totals/avg and
  fast/average/slow buckets; `GET /api/stats` (`Features/Stats/`).
- **Caching** (`Infrastructure/Caching/`): `ICacheService` + `InMemoryCacheService` over
  `IMemoryCache`, TimeProvider-driven expiry, `CacheKey.For(source, query)`.
- **Resilience/fallback**: HTTP-layer retry+timeout via `Microsoft.Extensions.Http.Resilience`
  (`Infrastructure/Resilience/ProviderResiliencePipeline`, added outside the logging handler so
  retries are logged); fallback as bounded `stale-if-error` in the `ResilientCachingProvider`
  decorator (`Infrastructure/Pipeline/`), surfaced as `SourceStatus.Fallback` + `StaleAsOf`.
- Config added with fail-fast validation: `Cache` (`TtlSeconds`, `FallbackMaxStaleSeconds` with a
  cross-field rule), `Resilience` (`RetryCount`, `BaseDelayMs`, `TimeoutSeconds`).
- 25 new unit tests (stats, cache, cache key, decorator, resilience pipeline); 59 total green,
  0 warnings. `SearchController`/`SearchAggregator` unchanged except one surfaced `StaleAsOf` field.

Earlier in the same effort, tightened config to remove in-code defaults from `GitHubOptions`
(`BaseUrl` now required + URI-validated; dead `DefaultPageSize` removed) and `RequestLoggingOptions`
(`MaxBodyChars` now required), both now `ValidateOnStart`.

### Logging implementation — Plan 02 (2026-12-11)

### Logging implementation — Plan 02 (2026-12-11)

Implemented all three logging concerns (ADR-0006, `docs/design/plan-02-logging.md`,
architecture rows 15–17):

- **Serilog** (`Serilog.AspNetCore` 11.0.1) via `UseSerilog`; Console sink with an
  `outputTemplate` that surfaces the correlation id; `.Enrich.FromLogContext()`.
- **Concern 2** — `Infrastructure/Logging/RequestResponseLoggingMiddleware`: method + full
  URL + response status + elapsed; per-request correlation id (log scope + `X-Correlation-Id`
  response header); no headers logged; bodies behind toggle (buffered only when on).
- **Concern 3** — `Infrastructure/Logging/ProviderLoggingHandler` (`DelegatingHandler`) on the
  GitHub typed `HttpClient`; method + full URL + status + elapsed; no headers; bodies behind
  toggle. Applies automatically to every future provider.
- `RequestLoggingOptions` + `BodyLoggingPolicy` (body default = `IsDevelopment()`, approved
  no-fallback exception recorded in project memory).
- 22 new unit tests; 34 total green; live end-to-end run verified correlated log lines.

Side fix: pinned **System.Text.Json 11.0.1** to clear NU1903 (vulnerable 11.0.0 pulled
transitively via `Serilog.Settings.Configuration → Microsoft.Extensions.DependencyModel`).

### Documentation alignment review (2026-12-11)

Verified `CLAUDE.md` and `docs/design/BUSINESS_REQUIREMENTS.md` against the
authoritative brief `docs/reference/API_Aggregator_Assignment_II.docx`. All
mandatory requirements and both optional features were covered with no contradictions.
The following gaps/inconsistencies were found and fixed:

- **Brief immutability not stated.** Neither derived doc said the evaluator's brief
  must not be modified. Added an explicit "Source of truth" section to `CLAUDE.md` and
  immutability notes to both docs.
- **Brief only available as binary `.docx`.** Created
  `docs/reference/API_Aggregator_Assignment_II.md` — a verbatim, immutable markdown
  transcript of the `.docx` — and pointed `CLAUDE.md` and `BUSINESS_REQUIREMENTS.md`
  at it. Added a quick requirements checklist to `CLAUDE.md`.
- **JWT framing inconsistent.** `BUSINESS_REQUIREMENTS.md` committed JWT to scope, but
  `CLAUDE.md` still treated it as conditional ("if JWT is implemented"). Updated
  `CLAUDE.md` to state JWT is committed scope.
- **GitHub provider missing from `CLAUDE.md`.** The config list omitted GitHub. Added
  GitHub as a named provider plus its optional personal-access token.
- **Loose cross-reference in `BUSINESS_REQUIREMENTS.md`.** `§4.5` pointed at a
  non-existent subsection; changed to `§4 item 5`.

Non-issue noted (no change): the brief mentions "a single API interface" while
`BUSINESS_REQUIREMENTS.md` exposes two aggregation endpoints — a deliberate, documented
product expansion that exceeds the requirement, not a conflict.
