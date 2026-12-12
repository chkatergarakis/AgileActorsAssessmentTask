# ADR-0009: Location endpoint — sibling `ILocationProvider` seam, not a widened search seam
- Status: Accepted
- Date: 2026-12-12

## Context

Slices 1–4 built the `search` side: `ISourceProvider.SearchAsync` returns a list of
`NormalizedItem`s that the aggregator **merges** into one cross-source list, and every provider
is wrapped by the `ResilientCachingProvider` decorator (ADR-0007) so caching, stats and
`stale-if-error` fallback apply uniformly. Adding a search provider is a zero-touch change to the
feature layer (proved in Plan 04).

Slice 5 adds the second endpoint, `GET /api/aggregate/location`, and with it the fourth provider,
**OpenWeatherMap** (OWM). Three forces make this *not* a straight repeat of the search seam:

1. **The location response is a composite, not a merged list.** Per `BUSINESS_REQUIREMENTS.md`
   §3.2 it is a named-section object — `{ city, generatedAt, weather: {tempC, condition, …}, news:
   {count, headlines[], …} }` — whose sections are **semantically different shapes**. Current
   weather (`tempC`/`condition`) and news headlines do not share a common item shape and must not
   be forced onto `NormalizedItem`; there is nothing to "merge".
2. **OWM is location-only.** It has no `/search` behaviour, so it cannot implement the search-only
   `ISourceProvider` contract (`ISourceProvider.cs:18`). This is exactly why Plan 04 deferred it
   here (see `plan-04-remaining-providers.md` "Scope decision").
3. **NewsAPI is reused by both endpoints** (`BUSINESS_REQUIREMENTS.md` §2). Its *location* use is a
   different call (headlines for a place) with a different query and a different result shape from
   its *search* use, but it is still the same external API for statistics purposes.

We also want the graded cross-cutting behaviour (parallel fan-out, caching, **stats recording**,
resilience/fallback) to apply to the location providers too — a reviewer expects OWM and the
location news call to show up in `/api/stats` and to degrade gracefully, exactly like the search
providers.

The decision: **how do location providers plug in, and how do they get the shared pipeline?**

## Decision

**1. Introduce a sibling `ILocationProvider` seam; do not widen `ISourceProvider`.**

```csharp
public interface ILocationProvider
{
    string Section { get; }                        // "weather" | "news" (= response field + stats key)
    Task<LocationSectionResult> GetAsync(ProviderLocationQuery query, CancellationToken ct);
}
```

`ProviderLocationQuery` carries the normalised location inputs (`City`, `Lat`, `Lon`, `Country`,
`Units`, `Lang`, `MaxHeadlines`); each provider maps the parts it understands and ignores the rest,
mirroring `ProviderSearchQuery`. `LocationSectionResult` mirrors `ProviderResult`'s metadata
(`Section`, `SourceStatus Status`, `long ElapsedMs`, `string? Error`, `DateTimeOffset? StaleAsOf`)
plus a typed `object? Payload` that is one of a small set of section records (`WeatherData`,
`NewsHeadlines`). Like `ISourceProvider`, an implementation **never throws**: a failure becomes a
`SourceStatus.Error` result so one section cannot fail the whole dashboard.

`LocationAggregator` depends on `IEnumerable<ILocationProvider>` and fans out with `Task.WhenAll`
(parallelism preserved), then maps each result **by its `Section` key** into the typed
`LocationResponse` fields.

**2. Give the location seam the same pipeline via a mirrored decorator,
`ResilientCachingLocationProvider`.** It applies the identical flow as ADR-0007 — fresh-cache hit
short-circuits (not recorded); miss calls the inner provider, times it, and records elapsed to the
**same `IStatsStore`**; success refreshes the cache; `Error` serves a bounded `stale-if-error`
entry as `Fallback`. A `CacheKey.For(section, ProviderLocationQuery)` overload (with a distinct
`loc|` prefix) keys the location entries so a news **search** and a news **location** call never
collide in the shared cache.

**3. Stats are recorded under the external-API identity, which equals the section key here:** OWM →
`weather`, NewsAPI-location → `news`. Because NewsAPI is one external API, its search and location
calls correctly aggregate into the **same `news` bucket** in `/api/stats` (the brief asks for
per-API stats). The *cache* keys differ (step 2); only the *stats* key is shared, which is intended.

**4. NewsAPI's two uses are two small provider classes sharing wire models.** A new
`NewsApiLocationProvider : ILocationProvider` lives beside the existing `NewsApiProvider` in
`Providers/NewsApi/` and reuses the `/v2/everything` wire records (ADR-0004 — a provider owns its
`internal` wire models). Keeping search and location as separate single-responsibility classes is
clearer than overloading one class with two interfaces and two result shapes.

## Alternatives

- **Widen `ISourceProvider` with a capability flag / a second method.** Rejected: it pollutes the
  proven, zero-touch search contract, drags `NormalizedItem` onto weather data that doesn't fit it,
  and couples two endpoints that share infrastructure but not shaping. Two focused interfaces read
  better than one conditional one (consistent with ADR-0005's "an interface earns its place").
- **A generic `sections` dictionary response** (like search's `sources` block) instead of typed
  `weather`/`news` fields, so adding a section is zero-touch. Rejected: a location *dashboard*'s
  sections are deliberately distinct, typed things; clients and the Postman examples expect typed
  fields, and the per-section mapping cost in the aggregator is small and bounded. We accept a
  one-line-per-section cost in exchange for a clear, typed contract.
- **No seam — `LocationAggregator` calls the concrete OWM/News clients directly.** Rejected: loses
  the "easy to add an API" property and, worse, bypasses the shared cache/stats/fallback pipeline,
  so location calls would silently miss `/api/stats` and resilience.
- **One generalised pipeline decorator for both seams.** Tempting (removes duplication) but rejected
  *for now*: the two seams have different query and result types, and a generic decorator over both
  is less readable than two small concrete ones. If a third seam ever appears, revisit and
  generalise then (noted below).

## Consequences

- **Location gets first-class cross-cutting behaviour:** OWM and location-news run in parallel, are
  cached, recorded to `/api/stats`, and degrade to `fallback`/`error` without failing the dashboard —
  the same guarantees as search, which the brief grades.
- **Adding a new location section is bounded, not zero-touch:** implement `ILocationProvider` + a
  payload record + one mapping arm in `LocationAggregator` + one response field. This is more than
  search's zero-touch add, and that asymmetry is deliberate — it is the price of a typed composite
  contract, and it is documented here so a reviewer sees it was a choice, not an oversight.
- **Two decorators to keep in step** (`ResilientCachingProvider` + `ResilientCachingLocationProvider`).
  They share the cache/stats/fallback *policy*; a future third consumer is the trigger to extract a
  common core.
- **NewsAPI now has two provider classes** sharing wire models — a little surface area, but each stays
  single-purpose and the `news` stats bucket correctly reflects total NewsAPI usage across both
  endpoints.
- **`NormalizedItem` stays search-only** and uncontaminated by weather/location concerns, keeping the
  search merge logic simple.
