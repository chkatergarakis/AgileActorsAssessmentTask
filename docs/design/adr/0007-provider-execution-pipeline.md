# ADR-0007: Provider execution pipeline — decorator over `ISourceProvider`; two-layer resilience
- Status: Accepted
- Date: 2026-12-12

## Context

Plan 03 adds three cross-cutting concerns to every provider call: **caching** (cut redundant
calls), **stats recording** (per-source count + latency, thread-safe), and **resilience**
(retry transient faults; fall back when a provider is unavailable). The brief grades all three,
plus "architecture that makes adding a new API easy".

The constraint that shapes everything: a new provider must stay a **one-file change** (ADR-0003)
— so none of these three concerns may be re-implemented inside each `ISourceProvider`. They have
to live in a shared path that wraps *every* provider automatically.

Two sub-questions a reader will raise:

1. **Where does the shared path live** — inside the aggregator, or around each provider?
2. **How is resilience layered** — given that providers today never throw. `GitHubProvider`
   (and every future provider, per the `ISourceProvider` contract) already catches its own
   exceptions and returns `ProviderResult.Failed` with `SourceStatus.Error`
   (`GitHubProvider.cs:47`). So a classic "retry/fallback around the call" policy would never
   see an exception to act on — the failure arrives as a *return value*, not a throw.

## Decision

**1. A pipeline decorator over `ISourceProvider`, not logic in the aggregator.**
Introduce `ResilientCachingProvider : ISourceProvider` that wraps a single real provider and
adds cache → stats → fallback around its `SearchAsync`. Each provider is registered **wrapped**
in DI, so `SearchAggregator` — which already fans out over `IEnumerable<ISourceProvider>` with
`Task.WhenAll` — runs the full pipeline per provider, in parallel, with **no change to the
controller or aggregator**. The decorator is the shared path; the aggregator stays pure merge /
sort / page logic.

**2. Two-layer resilience — retry at the HTTP layer, fallback in the decorator.**

| Fault handling | Where | Why there |
|----------------|-------|-----------|
| Transient retry + per-try/total timeout | **HTTP resilience handler** on the typed `HttpClient` (`Microsoft.Extensions.Http.Resilience`, Polly v8) | This is the only layer that sees real transient faults — 5xx, 408, timeouts, socket errors — as exceptions/HTTP results Polly can classify and retry. Sits inside the logging handler so retries are logged. |
| Fallback when unavailable | **`ResilientCachingProvider` decorator**, driven by `ProviderResult.Status` | Providers return failure as a value, not a throw, so fallback must branch on `result.Status == Error`, not catch an exception. This is also what finally exercises the `SourceStatus.Fallback` value. |

So: the HTTP handler exhausts retries; if the call still fails the provider returns `Error`; the
decorator then decides whether a fallback payload exists and relabels the result `Fallback`,
otherwise leaves it `Error`. A failing provider never fails the whole request (the aggregator
still returns 200 with that source degraded).

**3. Stats and cache rules fixed by this pipeline (detail in Plan 03):** the decorator measures
wall-clock around the inner call and is the single source of truth for elapsed (records to
`IStatsStore` and overwrites `ProviderResult.ElapsedMs`); **cache hits and fallback-from-cache
are not recorded** (no outbound call occurred).

**Fallback source — bounded `stale-if-error` (two windows on one entry).**

> **Why not "fresh-TTL only" (the originally-recorded option (b)).** That design was
> self-contradictory: with a single fresh-TTL entry and *short-circuit on hit*, the error-path
> "serve the unexpired entry" branch is **unreachable**. If a fresh entry existed, the cache hit
> already returned it and the provider was never called; if the provider *was* called, the entry
> had already missed — so the same lookup misses again on the error path. Pure fresh-TTL caching
> therefore masks an outage only *while the cache is fresh* and produces **no** `Fallback` status
> at all. A real "serve cached data when the origin fails" needs the entry retained **past** its
> fresh lifetime — exactly the HTTP `stale-if-error` pattern.

So one cached entry is governed by **two ages measured from when it was written**:

- **Fresh window** (`Cache:TtlSeconds`) — within it, a cache hit short-circuits and returns `Ok`
  (the redundant-call optimisation; an outage here is invisible because live data isn't needed).
- **Stale-if-error window** (`Cache:FallbackMaxStaleSeconds`, must be `>= TtlSeconds`) — past
  fresh but within this age, the entry is **not** served proactively (so stale data is never
  returned on the happy path), but **is** served on the `Error` branch, relabelled `Fallback`.
- **Beyond** `FallbackMaxStaleSeconds` the entry is evicted; a down provider then degrades to
  `Error`.

This keeps the single-entry simplicity (no second store) while making the `Fallback` path
genuinely reachable and bounding how stale fallback data can be. Served fallback items are tagged
`Fallback` (not `Ok`) and carry the entry's original fetch time so a consumer can see the data is
cached-stale, not live. The cache service therefore exposes two reads: a fresh `TryGet` (for the
short-circuit) and a `TryGetStale` (used only on the error branch).

## Alternatives

**Shared path location — decorator (chosen) vs. executor in the aggregator vs. per-provider.**
- *Executor the aggregator calls* (`executor.Execute(provider, query)`): works, but puts
  cross-cutting plumbing into the aggregator and couples it to cache/stats/resilience. Rejected
  to keep the aggregator a pure merge and the wrapping uniform.
- *Logic inside each provider*: rejected outright — duplicates cache/stats/retry in every
  `ISourceProvider` and breaks the one-file-per-provider rule (ADR-0003).
- *Decorator* (chosen): one shared class, providers registered wrapped, aggregator untouched,
  every future provider gets all three concerns for free.

**Resilience layering — two-layer (chosen) vs. single policy around the provider call.**
A single Polly pipeline wrapped around `provider.SearchAsync` would never fire its retry,
because the provider swallows the exception and returns `Error` — the policy sees a successful
return. We would have had to make providers re-throw, abandoning the "never throws" contract and
its resilience guarantee. Splitting the layers keeps the contract and puts each concern where it
can actually observe the fault.

**Fallback source — options weighed (chose bounded `stale-if-error`):**
- **(a) Unbounded last-known-good** — retain a no-expiry snapshot; serve it on failure however old.
  Demonstrates fallback even after long outages, but can serve *arbitrarily* stale data. *Rejected*
  in favour of a bounded staleness window.
- **(b) Fresh-TTL cache only** — serve only an entry still within `Cache:Ttl`. *Rejected as
  unimplementable:* combined with short-circuit-on-hit the error-path lookup is unreachable (see
  the boxed note under Decision), so it yields caching with **no** real fallback.
- **bounded `stale-if-error` — CHOSEN.** One entry, two windows: fresh (`TtlSeconds`) for the
  short-circuit, and `FallbackMaxStaleSeconds` (`>= TtlSeconds`) during which the entry may be
  served on error as `Fallback`. Single store (no second snapshot), a reachable `Fallback` path,
  and a hard cap on how stale fallback data can be. This is essentially (a) with a bound — the
  standard HTTP `stale-if-error` semantics.
- **(c) Empty degraded result** — no cached data; failure is always `Error` with empty items.
  Simplest, but doesn't satisfy the brief's "fallback mechanism".
- **(d) Static/placeholder payload** — return a canned per-source placeholder. Cheap, but
  misleading data; rejected as not useful for this service.

## Consequences

- `SearchController` / `SearchAggregator` are unchanged; adding a provider stays a one-file change
  that automatically gains caching, stats, retry, and fallback.
- The `SourceStatus.Fallback` value (unused since Plan 01) becomes live and testable.
- Retries are observable (they run inside the logging `DelegatingHandler` from ADR-0006).
- Stats latency reflects externally-observed, post-retry wall-clock — consistent with what the
  response's `sources` block reports, by construction.
- One new dependency (`Microsoft.Extensions.Http.Resilience`).
- A decorator adds one indirection layer per provider — acceptable and mockable in tests; the
  decorator is unit-tested directly against fake inner providers.
- Fallback data served on error is **at most `Cache:FallbackMaxStaleSeconds` old**: a provider
  down longer than that (or never successfully called for that query) degrades to `Error` rather
  than `Fallback`. Widening the outage coverage is a config change (raise
  `FallbackMaxStaleSeconds`), not a code change.
- The cache from Plan 03 step 2 (`InMemoryCacheService`, built fresh-TTL-only) must be extended in
  step 3: retain entries until `FallbackMaxStaleSeconds` instead of evicting at `TtlSeconds`, and
  add a `TryGetStale` read. `CacheOptions` gains `FallbackMaxStaleSeconds` with a cross-field
  `>= TtlSeconds` rule (so it now implements `IValidatableObject`).
```
