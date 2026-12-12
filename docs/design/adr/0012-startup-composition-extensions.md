# ADR-0012: Program.cs composition via slice-owned registration extensions
- Status: Accepted
- Date: 2026-12-12

## Context

`Program.cs` had grown to ~326 lines: one linear top-level-statements script that inlined **every**
DI registration — Serilog, controllers/JSON/OpenAPI/health, the clock, stats, the anomaly monitor,
caching, request/response logging, resilience options, all four providers (each with a typed
`HttpClient`, a resilience handler, a logging handler, and a `ResilientCaching*` wrapper), the two
aggregators, JWT auth — followed by the whole middleware pipeline. It worked and all 139 tests
passed, but it was hard to scan, and the provider blocks repeated the same handler-wiring boilerplate
four times.

Two forces specific to this codebase shape the decision:

1. **The "easy to add an API" requirement (brief; ADR-0003).** Adding a provider *still* forced an
   edit to the single central file in two or three places (the `HttpClient` block **and** the
   `ISourceProvider` wrapper registration). That is exactly the central-edit coupling the vertical-slice
   architecture is meant to avoid.
2. **Vertical-slice philosophy (ADR-0003/0004).** Features and providers already own their controllers,
   DTOs, wire models and tests in their own folders. Their **DI registration** was the one piece still
   living centrally, against the grain of the rest of the codebase.

The decision: **how to decompose `Program.cs` so it reads as a short table of contents, without
hiding wiring behind over-abstraction.**

## Decision

**1. Each provider and feature owns its own registration extension, in its own folder.** A provider is
registered by an `Add<Provider>Provider(this IServiceCollection, IConfiguration)` extension that lives
beside the provider and does everything that provider needs — bind+validate its options, configure its
typed `HttpClient`, and register its `ResilientCaching*` wrapper:
`Providers/GitHub/GitHubRegistration.cs`, `Providers/NewsApi/NewsApiRegistration.cs`,
`Providers/Spotify/SpotifyRegistration.cs`, `Providers/OpenWeatherMap/OpenWeatherMapRegistration.cs`.
Features do the same: `Features/Search/SearchRegistration.cs`, `Features/Location/LocationRegistration.cs`,
`Features/Auth/AuthRegistration.cs` (`AddJwtAuth`).

**2. A thin grouping extension composes the per-provider ones.** `Providers/ProviderRegistration.cs`
exposes `AddSearchProviders` / `AddLocationProviders`, each calling the individual provider extensions.
Adding a provider is therefore **one new file plus one line** in this grouping method — no controller,
aggregator, or `Program.cs` change.

**3. Shared provider HTTP wiring is defined once.** `Providers/ProviderHttpClientExtensions.cs` holds
`AddProviderResilienceAndLogging(this IHttpClientBuilder)` — the resilience handler (added first, so it
sits **outside**) then the provider logging handler. This removes the four-times-repeated boilerplate
and makes the handler order a single, documented decision (ADR-0006/0007). Spotify's search client
chains one extra `AddHttpMessageHandler<SpotifyAuthHandler>()` after it (innermost).

**4. Cross-cutting infrastructure is grouped, not slice-owned.** `Infrastructure/InfrastructureRegistration.cs`
exposes `AddCrossCuttingInfrastructure` (clock, stats, anomaly monitor, cache, request/response logging,
resilience options). These are plumbing shared by every request, not vertical slices, so one cohesive
extension is the honest home rather than five micro-files.

**5. Host-level composition lives in `Startup/`.** `Startup/HostingExtensions.cs` holds the pieces that
belong to no slice: `UseApiAggregatorSerilog` (host builder), `AddApiAggregatorCore`
(controllers/JSON/OpenAPI/health), and `UseApiAggregatorPipeline` (the middleware + endpoint mapping,
including the `/` and `/health` operational endpoints).

**6. `Program.cs` becomes a ~25-line table of contents.** It news up the builder, calls the Serilog
host extension, chains the service-registration extensions (one commented line each), builds the app,
calls the pipeline extension, and runs. The top-level statements + `public partial class Program;`
(for `WebApplicationFactory<Program>`) stay in this file — they must.

**7. Behaviour is identical.** This is a pure move/extract refactor: same registrations, same order,
same handler nesting, same middleware sequence. The 139 existing tests — which boot the whole app via
`WebApplicationFactory<Program>` and exercise options validation, routing, auth and the endpoints — are
the regression harness and stay green.

## Alternatives

**Slice-owned (chosen) vs. layer-grouped.** A lighter split into a handful of extension files by layer
(providers / infrastructure / auth / pipeline) would shrink `Program.cs` just as much with fewer files.
Rejected as the primary structure because it leaves the central-edit coupling in place — adding a
provider would still edit a shared "providers" file's body rather than dropping in a self-contained
file. Slice-ownership is the better fit for this codebase's stated architecture and directly strengthens
the graded "easy to add an API" property. (Infrastructure, which is *not* a slice, is still
layer-grouped under force 4 — a deliberate, limited exception.)

**Assembly scanning / convention-based auto-registration** (reflect over `ISourceProvider` and register
all implementations). Rejected: it is "magic" that hides what is wired and in what order, makes the
handler nesting and the per-provider options binding implicit, and is harder for a reviewer to follow.
The explicit one-line-per-provider grouping keeps discoverability while still being a one-file add.

**Leave `Program.cs` as one script.** Rejected: readability and the repeated boilerplate were the
trigger, and the inline form kept fighting the vertical-slice grain.

**A single `AddApiAggregator()` mega-extension.** Rejected: it would just move the 300 lines wholesale
into one other file — no gain in cohesion or discoverability, and it hides the composition order that
`Program.cs` should show at a glance.

## Consequences

- **`Program.cs` reads as intent**: ~25 lines, one commented line per concern, composition order
  visible at a glance.
- **Adding a provider is now genuinely one file + one line** (its `Add…Provider` extension + a line in
  `ProviderRegistration`), with no `Program.cs` edit — the "easy to add an API" requirement is stronger
  than before.
- **Handler-order boilerplate exists once** (`AddProviderResilienceAndLogging`), so the
  resilience-outside-logging rule can't drift between providers.
- **Trade-off — indirection:** the wiring is no longer linear in one file; a reader opens the relevant
  extension to see detail. Mitigated by the one-line comments in `Program.cs` and by each extension
  living in the obvious folder (the provider's/feature's own).
- **New folder `Startup/`** holds host-composition helpers; `architecture.md` §2 is updated to list it
  and the per-slice registration files.
- A future change to how a provider is wired is a local edit to that provider's registration file,
  not a scroll through a 300-line script.
