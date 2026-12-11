# ADR-0003: Organise source by feature; providers & infrastructure shared
- Status: Accepted
- Date: 2026-12-11

## Context

The service has two independent "jobs" — keyword **search** and the **location** dashboard —
plus **stats** and **auth**. Each job owns a controller, its request/response DTOs, an
aggregator, and mapping logic. They all share the same providers and cross-cutting
infrastructure (caching, resilience, stats recording). We must decide how to group the
source: by technical kind (layer-based) or by feature (vertical slice).

A subtlety: providers are **not** owned by a single feature — NewsAPI is used by both
search and location — and infrastructure wraps *every* provider call. So "group by feature"
cannot mean "put everything under a feature".

## Decision

Group the source into **feature folders** for per-job code, with **shared** folders for
capabilities used across features:

```
src/ApiAggregator.Api/
├── Features/            one folder per job: Search/ Location/ Stats/ Auth/
│                        (each owns its controller + request/response DTOs + aggregator + mapping)
├── Providers/           SHARED: ISourceProvider + the four providers (+ each provider's wire DTOs)
├── Infrastructure/      SHARED: Caching/ Resilience/ Stats/  (the cross-cutting seams)
├── Models/              shared internal DOMAIN types (NormalizedItem, enums)
└── Configuration/       Options + fail-fast validation
```

A thing lives under `Features/<Job>/` only if it belongs to exactly one job. Anything used
by more than one job (providers, cache, resilience, stats store, `NormalizedItem`) is
shared.

## Alternatives

- **Layer-based** (`Controllers/`, `Aggregation/`, `Contracts/`, `Models/`, …). Rejected:
  everything about "search" is scattered across many folders, so adding or reading an
  endpoint means hopping between them. It also diverges from our vertical-slice build order.
- **Everything under features, including providers.** Rejected: NewsAPI is shared by two
  features; duplicating or arbitrarily assigning it would break the "add a provider in one
  place" property.

## Consequences

- High cohesion: a reviewer testing "easy to add an endpoint" sees one new folder under
  `Features/`; "easy to add a provider" (the brief's explicit requirement) is one new file
  under `Providers/`.
- Matches the vertical-slice build order in `architecture.md` §5.
- Requires discipline about the feature-vs-shared line; this ADR is the rule to point at.
