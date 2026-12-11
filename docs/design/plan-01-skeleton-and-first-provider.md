# Plan 01 — Walking skeleton + first provider (GitHub)

- Status: Done (2026-12-11) — build + 12 tests green; live GitHub search verified end-to-end
- Closes traceability rows (see `architecture.md` §4): 1, 2 (partial), 3 (search only), 4 (partial)
- Relevant ADRs: 0002 (single project), 0003 (feature folders), 0004 (DTO separation), 0005 (interface seams)

## Goal

Prove the architecture end-to-end with the smallest real vertical slice: a running API
whose `GET /api/aggregate/search` fans out to **one** real provider (GitHub), normalises the
response onto the common item shape, and returns a merged envelope — with unit tests green.
No cross-cutting concerns yet; those land on this skeleton in Plans 02 (logging) and 03
(stats/caching/resilience).

GitHub is chosen as the first provider because it needs **no credentials** (unauthenticated
public-repo search works), so the slice is runnable by a reviewer with zero setup.

## Scope — files to create

```
global.json                                  # pin .NET 10 SDK
ApiAggregator.sln
src/ApiAggregator.Api/
├── ApiAggregator.Api.csproj                 # net10.0, nullable enabled
├── Program.cs                               # DI, controllers, Swagger
├── appsettings.json                         # GitHub base URL, pageSize defaults
├── Features/Search/
│   ├── SearchController.cs                  # GET /api/aggregate/search
│   ├── SearchRequest.cs                     # bound query params (query, sources, sortBy, order, from, to, page, pageSize)
│   ├── SearchResponse.cs                    # envelope DTO (query, generatedAt, sources{}, totalCount, items[])
│   ├── ISearchAggregator.cs
│   └── SearchAggregator.cs                  # parallel fan-out (Task.WhenAll) + merge + sort/filter/page
├── Providers/
│   ├── ISourceProvider.cs                   # the extension point
│   └── GitHub/
│       ├── GitHubProvider.cs                # ISourceProvider; typed HttpClient; maps wire → NormalizedItem
│       └── GitHubWireModels.cs              # internal records matching GitHub search JSON
├── Models/
│   ├── NormalizedItem.cs                    # { source, title, category, date, relevance, url, extra }
│   ├── SourceResult.cs                      # { status, count, elapsedMs } per source
│   └── Enums.cs                             # SourceStatus (ok|fallback|error), SortBy, SortOrder
└── Configuration/
    └── GitHubOptions.cs                     # base URL, optional token (unused this slice)

tests/ApiAggregator.Api.Tests/
├── ApiAggregator.Api.Tests.csproj           # xUnit; reference the API project
├── GitHubProviderTests.cs                   # normalisation: sample GitHub JSON → NormalizedItem
├── SearchAggregatorTests.cs                 # merge + sort (date/relevance/title) + order + paging
└── TestHelpers/FakeHttpMessageHandler.cs    # reusable: canned HTTP responses, no live calls
```

## Technical decisions specific to this slice

- **HTTP:** GitHub via a **typed `HttpClient`** registered with `IHttpClientFactory`
  (`AddHttpClient<GitHubProvider>`); handler is swapped for a fake in tests (no live calls).
- **JSON:** `System.Text.Json` with source-generation-friendly records for the wire models.
- **Controllers** (not Minimal APIs) — matches the four-controller layout in the docs and
  keeps `[Authorize]` attribution straightforward when auth lands in Plan 06.
- **Provider contract:** `ISourceProvider` exposes `Source` (enum/key) + a `SearchAsync`
  that returns normalised items; the aggregator never knows a provider's wire shape (ADR-0004).
- GitHub maps: `title = full_name`, `date = created_at`, `relevance = stargazers_count`,
  `category = language`, extras (stars, owner) into `extra`.

## Explicitly out of scope for this slice (lands later)

- Logging (Serilog, request/response middleware, provider handler, correlation id) → **Plan 02**.
- Caching, Polly resilience/fallback, stats recording → **Plan 03**.
- NewsAPI / Spotify / OpenWeatherMap providers → **Plan 04**.
- `GET /api/aggregate/location` → **Plan 05**.
- JWT auth + fail-fast config validation → **Plan 06**. (This slice's endpoint is
  temporarily open; it will be put behind `[Authorize]` then.)
- Anomaly background service → **Plan 07**.

For now a provider throwing simply yields a `SourceResult` with `status = error` and an empty
item list (the final resilience/retry behaviour is Plan 03) — proving the "one source must
not fail the whole response" shape from day one.

## Test plan

1. **GitHubProvider normalisation** — feed canned GitHub search JSON through the fake
   handler; assert the `NormalizedItem` fields map correctly, including `extra`.
2. **GitHubProvider error path** — handler returns 500 / throws; provider surfaces
   `status = error`, empty items, does not throw.
3. **SearchAggregator merge + sort** — given items from a fake provider, assert sort by
   `date`, `relevance`, `title`, each in `asc`/`desc`.
4. **SearchAggregator paging** — `page`/`pageSize` slice the merged list correctly.
5. **Parallel fan-out shape** — with two fake providers, both are awaited and both appear in
   the `sources` block (full timing assertion deferred until >1 real provider in Plan 03).

## Acceptance criteria

- `dotnet build` and `dotnet test` succeed; all Plan-01 tests green.
- `GET /api/aggregate/search?query=aggregator&sources=code` returns a populated, correctly
  shaped envelope from live GitHub (manual check).
- Adding a second provider later requires **no** change to `SearchController` or
  `SearchAggregator` (verified structurally — the aggregator depends on `IEnumerable<ISourceProvider>`).

## Verification

```
dotnet build
dotnet test
dotnet run --project src/ApiAggregator.Api
# then: GET http://localhost:<port>/api/aggregate/search?query=aggregator&sources=code
```
