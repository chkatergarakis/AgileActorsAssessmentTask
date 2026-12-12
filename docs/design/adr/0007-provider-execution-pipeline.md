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

**Fallback source — fresh-TTL cache only (option (b)).** On the `Error` branch the decorator
serves the **existing fresh cache entry if it is still within `Cache:Ttl`**, relabelled
`Fallback`; if no unexpired entry exists for that key it returns `Error`. No separate
long-lived snapshot is kept — fallback reuses the one cache entry the caching concern already
maintains, so it costs nothing extra and serves only recent data (bounded staleness ≤ `Cache:Ttl`).
Fallback is therefore query-specific and time-bounded: a down provider with no recent identical
call simply degrades to `Error`. Served items are tagged `Fallback` (not `Ok`) so a consumer can
tell the data is a recent cached snapshot, not live. The last-known-good alternative (a) was
rejected to avoid serving arbitrarily stale data and a second cache entry.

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

**Fallback source — options weighed (chose (b)):**
- **(a) Last-known-good cache entry** — on each success, also write a long-/no-expiry snapshot;
  on failure serve it as `Fallback`, else `Error`. Demonstrates "fallback when a provider is
  unavailable" even after long outages, but costs a second cache entry and can serve arbitrarily
  stale data. *Rejected* in favour of bounded staleness.
- **(b) Fresh-TTL cache only — CHOSEN.** Fall back to the unexpired cache entry if one exists;
  nothing outside the `Cache:Ttl` window. Reuses the single entry the caching concern already
  keeps (no extra storage), and guarantees fallback data is at most `Cache:Ttl` old. Limitation
  accepted: fallback only works for `Cache:Ttl` after the last successful identical call; beyond
  that the source degrades to `Error`.
- **(c) Empty degraded result** — no cached data; failure is always `Error` with empty items and
  an error note. Simplest of all; arguably doesn't satisfy the brief's "fallback mechanism".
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
- Fallback is bounded to `Cache:Ttl` (option (b)): data served on failure is at most one TTL old,
  but a provider down longer than `Cache:Ttl` (or never successfully called for that query)
  degrades to `Error` rather than `Fallback`. This is an accepted limitation; if longer-outage
  coverage is needed later, switching to a last-known-good store (option (a)) is a localised
  change to the decorator's `Error` branch and would be recorded as a superseding ADR.
```
