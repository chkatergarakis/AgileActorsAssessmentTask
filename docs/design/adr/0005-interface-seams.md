# ADR-0005: Interface at infrastructure seams; concrete in the core
- Status: Accepted
- Date: 2026-12-11

## Context

We want infrastructure like caching to be swappable later (e.g. in-memory now, Redis if the
service were distributed) without touching call sites. At the same time, putting an
interface in front of *everything* adds indirection and ceremony that hurts readability. We
need a stated principle for where an abstraction earns its place, applied consistently.

## Decision

Define an interface **at infrastructure seams and external boundaries**, and use concrete
types for pure internal logic:

| Abstraction        | Implementation now           | Why it's a seam |
|--------------------|------------------------------|-----------------|
| `ISourceProvider`  | GitHub / News / Spotify / OWM | the brief's "easy to add an API" extension point |
| `ICacheService`    | `InMemoryCacheService` (`IMemoryCache`) | swap for a distributed cache with no call-site change |
| `IStatsStore`      | `InMemoryStatsStore`         | isolates the thread-safe store; easy to assert in tests |
| clock / time       | inject `TimeProvider`        | makes TTL expiry and the 5-min anomaly window testable |

Feature **aggregators** also get interfaces (`ISearchAggregator`, `ILocationAggregator`) —
not for substitution but so controllers can be unit-tested against a mock.

**Principle:** add an interface when there is a real substitution seam (infrastructure,
external dependency) **or** it materially aids testing. Do *not* add one for internal logic
with a single trivial implementation and no foreseeable second one.

## Alternatives

- **Interface everything.** Rejected: speculative abstractions and one-implementation
  interfaces add noise and obscure the real seams.
- **Concrete everything.** Rejected: cache could not be swapped without editing callers, and
  controllers/time-dependent logic would be hard to test in isolation.

## Consequences

- Caching, stats, providers, and time are all mockable; unit tests avoid live HTTP and real
  clocks.
- The stats store stays **in memory** as the brief requires; the interface documents the
  seam without changing that decision.
- Reviewers see interfaces exactly where extension/substitution is intended, not everywhere.
