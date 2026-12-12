# ADR-0008: Spotify access-token caching — provider-local, not via the shared cache
- Status: Accepted
- Date: 2026-12-12

## Context

Spotify is the first provider whose auth is not a static key. Its Web API uses the OAuth
**client-credentials** flow: exchange `client_id` + `client_secret` at
`POST {AccountsUrl}/api/token` for a short-lived bearer token (`expires_in`, typically 3600s),
then send that bearer on each `/v1/search` call. GitHub (optional static token) and NewsAPI
(static key header) need nothing like this.

Two questions a reader will raise:

1. **Where does the bearer get cached?** We already have a shared `ICacheService` (ADR-0007) that
   caches *search payloads* with a fresh-TTL + `stale-if-error` policy, feeds `/api/stats`, and
   drives the `Fallback` path. Should the token ride on it?
2. **How is a token refresh made safe under the parallel fan-out?** The aggregator fans out with
   `Task.WhenAll`, so on a cold or just-expired token several Spotify calls can demand a token at
   the same instant.

## Decision

**1. Cache the bearer in a dedicated singleton `SpotifyTokenProvider`, not in `ICacheService`.**
The token is a *credential*, not a search result. Keeping it in its own component keeps it off the
shared cache/stats/fallback path entirely: it never becomes a cache entry, never surfaces in a
`sources` block or `/api/stats`, and can never be served as `stale-if-error` fallback data. The
token's lifetime rule (expiry-driven) is also different from the search cache's rule (fresh TTL +
bounded stale window), so conflating them would overload one component with two policies.

**2. Resolve the HttpClient from `IHttpClientFactory` (named client), don't capture one.**
`SpotifyTokenProvider` is a **singleton** (so the cached token is shared across all requests), but
a singleton must not capture a typed/transient `HttpClient` — that would pin a single handler chain
and defeat factory handler rotation. So it holds `IHttpClientFactory` and calls
`CreateClient("spotify-accounts")` per fetch. The named client carries the base address and the
HTTP Basic (`client_id:client_secret`) header, configured in `Program.cs`, and gets the same
resilience + logging handlers as every other provider client.

**3. Guard refresh with a `SemaphoreSlim(1,1)` + double-check.** `GetAccessTokenAsync` first reads
the cached token lock-free; on miss/expiry it takes the semaphore, re-checks (a peer may have
refreshed while it waited), and only then fetches. A burst of N concurrent cold calls therefore
triggers **exactly one** token request.

**4. Refresh 30s before actual expiry**, measured with an injected `TimeProvider`. The safety
margin avoids presenting a token that expires mid-flight; `TimeProvider` makes expiry
deterministically testable (no wall-clock sleeps).

**5. Attach the bearer with a `SpotifyAuthHandler` (`DelegatingHandler`), not inline in the
provider.** The handler sits innermost on the search client and sets `Authorization: Bearer` per
request, so a resilience **retry re-attaches** the (cached) token automatically and `SpotifyProvider`
stays credential-agnostic. If the token can't be obtained, the exception propagates into the
provider's existing try/catch and degrades **only** the music source to `Error` — never failing the
whole request (consistent with the `ISourceProvider` "never throws outward" contract).

## Alternatives

- **Cache the token via `ICacheService`.** Rejected: mixes a credential into the search-payload
  cache, risking it appearing on the stats/fallback paths, and forces two different expiry policies
  into one component. No upside — the token has a single consumer.
- **Inject a typed `HttpClient` into the singleton token provider.** Rejected: a captured
  `HttpClient` in a singleton pins one handler chain (no rotation) — the documented anti-pattern for
  long-lived consumers. `IHttpClientFactory` is the Microsoft-recommended seam here.
- **Fetch a fresh token per request (no cache).** Rejected: an extra round-trip (and rate-limit
  pressure) on every music search, for no benefit — the token is valid for ~an hour.
- **Lock-free / `Lazy<Task<string>>` token holder.** Workable, but expiry-driven invalidation plus
  re-fetch is clearer with an explicit semaphore + double-check; a cached `Lazy` must be swapped on
  expiry anyway, which reintroduces the same race the semaphore closes.
- **Set the bearer inline in `SpotifyProvider`.** Rejected: duplicated on any future authed
  provider, and a retry at the HTTP layer would reuse the already-built request without re-running
  provider code; a handler re-attaches cleanly on each attempt.

## Consequences

- Spotify auth stays isolated: the shared cache/stats/fallback behaviour (ADR-0007) is untouched and
  the token never leaks into observability output.
- One token request per ~hour per process, and exactly one under a concurrent cold-start burst.
- The token provider is unit-testable without live Spotify: a stub `IHttpClientFactory` + a
  manually-advanced `TimeProvider` prove fetch-once, reuse-within-expiry, refresh-after-expiry, and
  single-fetch-under-concurrency.
- Adding another OAuth client-credentials provider later can follow this same shape (token provider
  singleton + auth handler); if a third one appears, consider generalising it — not warranted for
  one provider today.
- The token is held in process memory only; a process restart simply re-fetches on first use.
