# Plan 02 — Logging (Serilog; three concerns; correlation id)

- Status: Done (2026-12-11) — build clean (0 warnings), 34 tests green (22 new); live
  end-to-end verified: one GitHub search produced correlated inbound + provider log lines
  sharing a single correlation id, no headers logged, bodies shown in Development
- Closes traceability rows (see `architecture.md` §4): 15, 16, 17
- Relevant ADRs: 0006 (logging strategy), 0005 (interface seams — the `HttpClient` seam), 0003 (feature/shared folders)

## Goal

Add a structured logging substrate to the walking skeleton and satisfy the three logging
concerns the user asked for, with a single correlation id tying them together per request:

1. **Classic app logging** — `ILogger<T>` everywhere, backed by Serilog.
2. **Inbound API request/response** — custom middleware (method + **full URL** + request &
   response; **no headers**; bodies behind a toggle).
3. **Outbound provider request/response** — a `DelegatingHandler` on every typed `HttpClient`
   (method + full URL + status + elapsed ms; **no headers**; bodies behind a toggle).

This slice adds no new endpoints and no new provider — it is pure cross-cutting infrastructure
laid on the Plan-01 skeleton, ahead of the stats/caching/resilience slice (now Plan 03) which
will build on the same correlation-id enrichment.

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                        # CHANGE: UseSerilog host integration;
│                                                     #   register middleware + ProviderLoggingHandler;
│                                                     #   .AddHttpMessageHandler on GitHub client
├── appsettings.json                                  # CHANGE: Serilog section + RequestLogging section
├── Configuration/
│   └── RequestLoggingOptions.cs                      # NEW: IncludeApiBodies?, IncludeProviderBodies?, MaxBodyChars
└── Infrastructure/
    └── Logging/
        ├── RequestResponseLoggingMiddleware.cs       # NEW: concern 2 — inbound audit + correlation id
        ├── CorrelationId.cs                          # NEW: const header/property name "CorrelationId"
        ├── ProviderLoggingHandler.cs                 # NEW: concern 3 — outbound provider audit
        └── BodyLoggingPolicy.cs                      # NEW: resolves IncludeApi/ProviderBodies (?? IsDevelopment) + truncation

tests/ApiAggregator.Api.Tests/
├── Logging/
│   ├── RequestResponseLoggingMiddlewareTests.cs      # NEW
│   ├── ProviderLoggingHandlerTests.cs                # NEW
│   └── BodyLoggingPolicyTests.cs                     # NEW
└── TestHelpers/
    └── CapturingLogger.cs                            # NEW reusable: captures log records (level, template, props)
```

## Technical decisions specific to this slice

- **Serilog** via `Serilog.AspNetCore`; `builder.Host.UseSerilog(...)`; Console sink always on;
  an optional `CompactJsonFormatter` file sink wired from config. `.Enrich.FromLogContext()`
  so the correlation id propagates to every event. (ADR-0006.)
- **Correlation id** is generated in the middleware (`Guid.NewGuid("N")`), pushed via
  `LogContext.PushProperty("CorrelationId", id)` for the lifetime of the request, and also
  written to the response as an `X-Correlation-Id` header (header is *set*, not *logged*).
- **No headers logged, anywhere** — satisfies "no request headers" and removes all secret-leak
  surface (JWT bearer, GitHub token, Spotify secret). The middleware logs method + full URL;
  the handler logs method + full URL + status + elapsed ms.
- **Body logging** resolved by `BodyLoggingPolicy`: `IncludeApiBodies ?? env.IsDevelopment()`
  and `IncludeProviderBodies ?? env.IsDevelopment()`; bodies truncated at `MaxBodyChars`
  (default 4096). Overridable to force-on in Production or force-off in Development. This is the
  approved exception to the no-silent-fallback rule — scoped to these two flags only (ADR-0006;
  recorded in project memory).
- **Reading the inbound body** without breaking model binding: `Request.EnableBuffering()` then
  read + rewind; response body captured via a swapped buffering stream, only when the toggle is on
  (zero overhead when off).
- **Provider body logging** reads `HttpResponseMessage` content as a buffered string only when the
  toggle is on, so the provider's own deserialization is unaffected.
- Existing ad-hoc `_logger.LogWarning` in `GitHubProvider.cs:50` stays (concern 1); it now flows
  through Serilog and carries the correlation id automatically.

## Explicitly out of scope for this slice

- Stats recording, caching, Polly resilience/fallback → **Plan 03** (will reuse this correlation id).
- The anomaly background service (bonus, brief row 14) → later plan; it is a *consumer* of stats,
  not of this logging slice, though it will log through Serilog.
- Log shipping / external aggregation (Seq, ELK): a structured JSON file sink is provided; actual
  shipping is out of scope for the assessment.

## Test plan

Mock all HTTP (reuse `FakeHttpMessageHandler`); assert on captured log records via
`CapturingLogger` — never hit live providers or inspect console text.

1. **Middleware — shape.** A request logs one "received" and one "completed" record with
   method, full URL (incl. query string), status code, and elapsed ms present as structured
   properties.
2. **Middleware — correlation id.** Both records (and any app log emitted mid-request) carry the
   same `CorrelationId` property; the response carries an `X-Correlation-Id` header.
3. **Middleware — no headers.** Given a request with an `Authorization` header, assert that no
   log record contains the header name or its value.
4. **Handler — shape.** An outbound provider call logs method + full URL + status + elapsed ms.
5. **Handler — failure path.** A thrown/5xx response logs at Warning/Error with the URL and
   elapsed ms, and the exception is rethrown (provider resilience still owns the fallback).
6. **Handler — no headers.** The GitHub token / auth header never appears in any record.
7. **BodyLoggingPolicy — default by environment.** Unset flag → `true` in Development, `false`
   in Production; explicit `true`/`false` overrides the environment either way.
8. **Body truncation.** A body longer than `MaxBodyChars` is truncated and marked as truncated;
   when the toggle is off, no body property is emitted at all.

## Acceptance criteria

- `dotnet build` and `dotnet test` succeed; all Plan-02 tests green.
- Running the API and calling `GET /api/aggregate/search?query=aggregator&sources=code` produces,
  for one request: inbound received/completed lines, a provider request/response line, all sharing
  one correlation id; **no header values** appear in any line.
- In Development bodies appear; setting `RequestLogging:IncludeApiBodies=false` (env var) suppresses
  the inbound body while leaving the rest intact; setting it `true` under `ASPNETCORE_ENVIRONMENT=Production`
  shows bodies in production.

## Verification

```
dotnet build
dotnet test
dotnet run --project src/ApiAggregator.Api
# then: GET http://localhost:<port>/api/aggregate/search?query=aggregator&sources=code
#   observe: correlated inbound + provider log lines; no headers; bodies per environment/toggle
$env:RequestLogging__IncludeApiBodies="false"; dotnet run --project src/ApiAggregator.Api   # toggle check
```
