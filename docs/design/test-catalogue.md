# Test Catalogue

A plain-English list of every automated test in `tests/ApiAggregator.Api.Tests`, grouped by the
area it covers. Each line says, in everyday language, what the test checks. **139 tests total**;
all external HTTP is faked, so the suite runs offline and fast (`dotnet test`).

> A few tests are data-driven (xUnit `[Theory]`): one test method runs several input cases. Those
> are noted as "runs N cases" and the count below reflects every case.

---

## Search aggregation — `SearchAggregatorTests` (9)

The engine that fans out to the search providers, merges their results into one list, then sorts,
filters and pages it.

- **Sorts by title ascending, case-insensitively** — results come back in A→Z order regardless of capitalisation.
- **Sorts by relevance descending** — most relevant/popular items appear first.
- **Sorts by date ascending** — oldest-to-newest ordering works.
- **Pages the merged list and reports the total before paging** — page 2 returns the right slice, and the reported total still counts everything, not just the page.
- **Filters by category after merge** — asking for one category returns only items in that category.
- **Fans out to every selected provider and reports each in `sources`** — every provider contributes items and gets its own status entry (`ok`).
- **`sources` CSV selects a subset of providers** — passing `sources=code` queries only that provider and ignores the rest.
- **A failing provider does not fail the request** — if one source errors, the others still return and the response is still successful; the failed one is marked `error`.
- **Fans out providers in parallel so total time tracks the slowest** — two 200 ms providers finish in ~200 ms (parallel), not ~400 ms (sequential).

## Location aggregation — `LocationAggregatorTests` (5)

The engine behind the location dashboard (weather + local news composed into named sections).

- **Composes named sections from each provider** — the weather and news sections are filled in correctly from their providers.
- **A failing section does not fail the other** — if weather errors, the news section still returns normally (and vice versa).
- **Clamps max headlines to the cap before calling providers** — asking for 500 headlines is capped at 20 before the provider is called.
- **Uses coordinates as the city label when no city is given** — when you pass lat/lon instead of a city name, the response labels the place as `"lat,lon"`.
- **Fans out sections in parallel so total time tracks the slowest** — weather and news are fetched at the same time, not one after the other.

---

## Provider: GitHub — `GitHubProviderTests` (4)

- **Maps repo fields onto the normalized item** — a GitHub repo is correctly translated into our common item shape (title, stars as relevance, language, URL, created date, owner).
- **Builds the query with language and date qualifiers** — filters like language and date range are turned into the right GitHub search syntax, and page size is honoured.
- **Returns `error` status on an HTTP error without throwing** — a 500 from GitHub becomes a clean `error` result, not a crash.
- **Returns `error` status on a transport exception** — a network failure (connection dropped) also becomes a clean `error` result.

## Provider: NewsAPI (search) — `NewsApiProviderTests` (4)

- **Maps article fields onto the normalized item** — a news article is translated into our common shape (title, source as category, author, URL, published date).
- **Builds the `everything` URL with query, date bounds and page size** — search term, from/to dates and page size land in the request, and the API key is *not* in the URL (it goes in a header).
- **Returns `error` status on an HTTP error without throwing** — a server error becomes a clean `error` result.
- **Returns `error` status on a transport exception** — a network failure becomes a clean `error` result.

## Provider: Spotify (search) — `SpotifyProviderTests` (4)

- **Maps track fields onto the normalized item** — a Spotify track is translated into our common shape (title, popularity as relevance, artists, album, duration; no date/category).
- **Builds the track-search URL with query and limit** — the search term, `type=track` and result limit are in the request.
- **Returns `error` status on an HTTP error without throwing** — a server error becomes a clean `error` result.
- **Returns `error` status on a transport exception** — a network failure becomes a clean `error` result.

## Provider: OpenWeatherMap — `OpenWeatherMapProviderTests` (5)

- **Maps weather fields onto the weather payload** — the API response is translated into our temperature + condition shape.
- **Builds a city URL with country, units, language and app id** — a city lookup includes country, units, language and the API key, and does not use coordinates.
- **Uses coordinates when lat and lon are supplied** — a lat/lon lookup uses coordinates and omits the city query.
- **Returns `error` status on an HTTP error without throwing** — a "not found" becomes a clean `error` result.
- **Returns `error` status on a transport exception** — a network failure becomes a clean `error` result.

## Provider: NewsAPI (location/headlines) — `NewsApiLocationProviderTests` (4)

- **Maps articles onto headlines** — articles are translated into the headline shape (title, URL, source, published date).
- **Caps headlines at max and sends page size and language** — the result is trimmed to the requested count, the request carries page size and language, and the key stays out of the URL.
- **Combines city and country into the search term** — a city + country becomes a single search phrase (e.g. "Athens GR").
- **Returns `error` status on an HTTP error without throwing** — a server error becomes a clean `error` result.

## Spotify token handling — `SpotifyTokenProviderTests` (4)

Spotify needs an OAuth token before searching; this caches it.

- **Fetches the token once and reuses it within expiry** — the second call reuses the cached token instead of asking Spotify again.
- **Refetches the token after it expires** — once the token is near expiry, a fresh one is fetched.
- **Concurrent cold calls fetch the token only once** — 50 simultaneous first-time callers trigger just one token fetch, not 50 (no stampede).
- **Propagates failure when the token endpoint errors** — if Spotify's token endpoint rejects us, the error surfaces rather than being swallowed.

## Spotify auth handler — `SpotifyAuthHandlerTests` (2)

- **Attaches the bearer token to the outgoing request** — every Spotify search call automatically gets the `Authorization: Bearer …` header.
- **Propagates a token failure so the provider can degrade** — if the token can't be obtained, the failure flows up so the music source degrades gracefully.

---

## Caching — `InMemoryCacheServiceTests` (6)

- **Misses when the key was never set** — asking for something never cached returns "not found".
- **Returns the value within the TTL window** — a freshly cached value is served while still fresh.
- **Misses once the TTL has elapsed** — once the fresh window passes, the cache no longer serves it proactively.
- **Serves a past-fresh entry within the stale window** — an expired-but-not-too-old entry can still be fetched explicitly as fallback, tagged with its original fetch time.
- **Misses once the stale window has elapsed** — a very old entry is no longer available even as fallback.
- **Entries under different keys do not collide** — two different keys keep their own separate values.

## Cache keys — `CacheKeyTests` (14)

Making sure two requests share a cache entry only when they truly are the same request.

- **Identical queries produce the same key** — same inputs → same cache key (so the second call hits the cache).
- **Query text is normalised for casing and whitespace** — `"Aggregator"` and `"  aggregator "` are treated as the same query.
- **Any meaningful difference produces a different key** *(runs 4 cases)* — a different source, search term, language or page size each produces a distinct key.
- **Different date bounds produce a different key** — changing the from/to dates changes the key.
- **Location key does not collide with a search key for the same source** — a "news" search and a "news" location lookup never share a cache entry (location keys are prefixed `loc|`).
- **Identical location queries produce the same key** — same location inputs → same key.
- **Any meaningful location difference produces a different key** *(runs 5 cases)* — a different city, country, units, language or headline count each produces a distinct key.

## Resilience / retry — `ProviderResiliencePipelineTests` (2)

- **Retries transient failures then succeeds** — two "service unavailable" responses are retried and the third (successful) attempt wins.
- **Gives up after exhausting retries** — after the configured number of retries all fail, it stops and returns the failure (original attempt + the allowed retries).

## Resilience + caching pipeline (search) — `ResilientCachingProviderTests` (5)

The wrapper that adds caching, stats and fallback around a search provider.

- **A fresh cache hit short-circuits the provider and is not recorded** — the second identical call is served from cache, doesn't call the provider, and isn't counted in stats.
- **A cold successful call records stats and reports measured elapsed** — a first-time call runs the provider and records one stats entry.
- **A provider error with a stale entry serves it as fallback** — when the provider fails but old cached data exists, that stale data is returned (status `fallback`, tagged with its age).
- **A provider error with no cached entry degrades to error** — when the provider fails and nothing is cached, the result is `error` (and the failed attempt is still recorded in stats).
- **A provider error past the stale window degrades to error** — if the cached data is too old to serve, a provider failure degrades to `error`.

## Resilience + caching pipeline (location) — `ResilientCachingLocationProviderTests` (4)

The same wrapper for location providers.

- **A fresh cache hit short-circuits the provider and is not recorded** — second identical call served from cache, provider not called, not counted.
- **A cold successful call records stats under the section key** — a first-time call records one stats entry under the right section (e.g. `weather`).
- **A provider error with a stale entry serves it as fallback** — a failure falls back to old cached data (status `fallback`, tagged with its age).
- **A provider error with no cached entry degrades to error** — a failure with nothing cached returns `error`.

---

## Stats store — `InMemoryStatsStoreTests` (8)

The thread-safe, in-memory store behind `GET /api/stats`.

- **Records total requests and average response time** — counts calls and computes the correct average.
- **Classifies calls into buckets at the threshold boundaries** — each call is placed in the right `fast` / `average` / `slow` bucket, including exactly on the boundary values.
- **Unknown source has no entry until recorded** — a source nobody has called yet simply doesn't appear.
- **Concurrent writes do not lose updates** — 16 threads writing 1,000 times each to two sources all land correctly, with no lost counts (proves thread-safety).
- **Window snapshot separates recent calls from the overall average** — the rolling window reports the recent average separately from the all-time average.
- **Window snapshot excludes calls older than the window but keeps them in overall** — old calls drop out of the recent window but still count toward the overall average.
- **Window snapshot includes the current minute and the preceding window** — the recent window correctly spans the last N minutes up to now.
- **Window snapshot concurrent writes within the window are not lost** — heavy concurrent writes are all counted correctly in the rolling window too.

## Anomaly monitor (bonus) — `AnomalyMonitorTests` (5)

The background service that logs a warning when a provider suddenly gets slower.

- **Logs a single warning when the recent average exceeds the overall by more than the threshold** — a source running 200% over its normal speed produces one warning naming that source.
- **Does not log when the recent average is within the threshold** — a source only 40% slower (below the 50% threshold) is not flagged.
- **Does not log when recent requests are below the minimum** — a big slowdown measured from too few calls is suppressed as noise.
- **Does not log when there is no overall average** — with no historical data it neither divides by zero nor raises a false alarm.
- **Flags only the breaching source when several are present** — among several sources, only the genuinely anomalous one is reported.

---

## Logging: inbound requests — `RequestResponseLoggingMiddlewareTests` (6)

- **Logs the request and response with method, full URL, status and elapsed time** — each request produces a request log and a response log with the expected fields.
- **Sets a correlation header and stamps every log with the same id** — one id is generated per request, returned in a response header, and attached to every related log line.
- **Never logs request headers** — a secret in the `Authorization` header never appears in any log (headers are deliberately not logged).
- **With body logging off, delivers the response and omits body properties** — the caller still gets the full response, but request/response bodies are not logged.
- **With body logging on, captures bodies and still delivers the response** — bodies are logged when enabled, and the caller still receives the untouched response.
- **A body longer than the limit is truncated** — oversized logged bodies are cut off and marked "truncated".

## Logging: outbound provider calls — `ProviderLoggingHandlerTests` (6)

- **Logs the request and response with method, URL, status and elapsed time** — each outbound provider call is logged with the expected fields at `Information` level.
- **A non-success response is logged at warning** — a provider returning 500 is logged as a `Warning`.
- **A transport failure is logged at error and rethrown** — a network failure is logged as an `Error` (with the exception) and still propagates.
- **Never logs request headers** — a secret token in the outgoing header never appears in any log.
- **Logs the response body when enabled and leaves the content readable** — when body logging is on, the body is logged *and* the provider can still read the response.
- **Does not log the body when disabled** — with body logging off, no response body is logged.

## Logging: body policy — `BodyLoggingPolicyTests` (10)

The rule that decides whether to log bodies and how to truncate them.

- **`IncludeApiBodies` resolves flag then environment** *(runs 4 cases)* — when unset it follows the environment (on in Development, off in Production); when explicitly set, that wins.
- **`IncludeProviderBodies` resolves flag then environment** *(runs 4 cases)* — same rule for outbound provider bodies.
- **Truncate leaves a short body unchanged** — a body under the limit is logged as-is.
- **Truncate caps a long body and marks it** — a body over the limit is cut to the limit and marked "truncated".

---

## Security: token service — `TokenServiceTests` (5)

The component that checks credentials and mints JWTs.

- **Valid credentials issue a bearer token** — correct username/password returns a signed token with the right type and lifetime.
- **The issued token carries subject, issued-at, expiry and is HS256** — the token's contents (user, issuer, audience, algorithm, timestamps) are correct and deterministic.
- **Bad credentials return null** *(runs 3 cases)* — wrong password, unknown user, or both wrong all fail to produce a token.

## Security: auth controller — `AuthControllerTests` (5)

The `POST /api/auth/token` endpoint logic.

- **Valid credentials return 200 with the token** — a good login returns the issued token.
- **Invalid credentials return 401** — a bad login is rejected as unauthorized.
- **Missing fields return 400 without calling the service** *(runs 3 cases)* — a blank username or password is rejected as a bad request before any authentication is attempted.

## Security: end-to-end auth — `AuthEndpointTests` (10)

Runs the real app and checks the public/protected boundary across all endpoints.

- **The token endpoint issues a JWT for valid credentials** — logging in over HTTP returns a real bearer token.
- **Bad credentials return 401 without revealing which field was wrong** — unknown user and wrong password both return the same generic 401 (no hint which was wrong).
- **Protected endpoints return 401 without a token** *(runs 3 cases)* — search, location and stats all reject requests that have no token.
- **A protected endpoint returns 200 with a valid token** — with a proper token, a protected endpoint works.
- **Public endpoints are reachable without a token** *(runs 2 cases)* — the welcome page `/` and `/health` work with no token.
- **An expired token is rejected with 401** — a correctly-signed but expired token is refused.
- **A token signed with a different key is rejected with 401** — a forged token (wrong signing key) is refused.

---

## Configuration fail-fast — `StartupConfigValidationTests` (1)

- **A missing OpenWeatherMap API key fails fast at startup** — if a required provider key is absent, the app refuses to start rather than running half-configured.

## Configuration fail-fast: JWT — `JwtOptionsValidationTests` (3)

- **A missing signing key fails fast at startup** — no JWT signing key → the app won't start.
- **No configured users fails fast at startup** — an empty user list → the app won't start (no default user to fall back to).
- **A signing key too short for HS256 fails fast at startup** — a key shorter than the security minimum → the app won't start.

## Configuration fail-fast: anomaly monitor — `AnomalyMonitorOptionsValidationTests` (4)

- **A non-positive setting fails fast at startup** *(runs 4 cases)* — a zero/invalid window, threshold, interval or minimum-requests value → the app won't start.

---

## Feature: location controller — `LocationControllerTests` (3)

Input validation for `GET /api/aggregate/location`.

- **Returns 400 when neither city nor coordinates are supplied** — a request with no location is rejected before doing any work.
- **Returns 200 for a city** — a city request is accepted and processed.
- **Returns 200 for coordinates without a city** — a lat/lon request is accepted and processed.

## Feature: stats endpoint — `StatsEndpointTests` (1)

- **`GET /api/stats` returns the recorded per-source shape** — after recording some calls, the real endpoint returns the correct totals, averages and bucket counts per source.
