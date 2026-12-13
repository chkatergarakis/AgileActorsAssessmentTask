# ADR-0006: Logging strategy — Serilog, three concerns, configurable body capture
- Status: Accepted
- Date: 2026-12-11

## Context

The service needs observability on three distinct levels:

1. **Classic application logging** (info / warning / error / …) from our own code.
2. **An audit of every inbound API request and its response.**
3. **A record of every outbound call to each external provider and the provider's response.**

The brief does not mandate general logging, but it does require graceful transient-failure
handling and a (bonus) background anomaly monitor — both far easier to build and demonstrate
on top of a real logging substrate. We must pick a logging library and a strategy that is
**structured**, **correlatable end-to-end**, and **does not leak secrets** (the JWT bearer,
the GitHub token, the Spotify client secret).

Two sub-decisions a reader will question: *which logging library*, and *how to handle
request/response bodies* — valuable for debugging, dangerous in production (size + secrets).

## Decision

**Library: Serilog** (`Serilog.AspNetCore`, `UseSerilog` host integration), writing to **both a
Console sink and a rolling-daily File sink** by default (every event goes to both). Rationale vs
NLog under *Alternatives*.

> **Implementation note (as built).** The File sink (`Serilog.Sinks.File`, bundled with
> `Serilog.AspNetCore` — no extra package) is configured in `appsettings.json` alongside the
> Console sink: `logs/log-.txt`, `rollingInterval: Day`, `retainedFileCountLimit: 31`,
> `shared: true`, with the same human-readable `outputTemplate` as the console (plus a full
> date + offset timestamp) so the file mirrors console output line-for-line. The `logs/`
> directory is git-ignored (runtime output, never committed). A structured JSON file (e.g.
> `CompactJsonFormatter`) remains a one-line swap of the File sink's `formatter`/`outputTemplate`
> if machine-readable logs are later wanted; readable text was chosen as the default because a
> reviewer eyeballing the log benefits more from it than from JSON.

**Three concerns, three mechanisms:**

| Concern | Mechanism | Why this seam |
|---------|-----------|---------------|
| 1. Classic app logging         | `ILogger<T>` + `LoggerMessage` source-gen        | already in use; Serilog plugs in under `Microsoft.Extensions.Logging`, no call-site change |
| 2. Inbound API request/response| **custom middleware** `RequestResponseLoggingMiddleware` | full control of format, a per-request **correlation id**, precise redaction (option B, not the built-in `UseHttpLogging`) |
| 3. Outbound provider request/response | **`DelegatingHandler`** on each typed `HttpClient` | runs for every provider automatically; idiomatic .NET seam; a new provider gets it for free |

**Correlation id.** The middleware generates one id per request and pushes it onto *every*
event in that request — classic logs and provider logs alike — so one request's whole fan-out
is traceable end to end.

> **Implementation note (as built).** Rather than writing to Serilog's `LogContext` directly,
> the middleware propagates the id via a `Microsoft.Extensions.Logging` **`BeginScope`**, which
> Serilog captures as a structured property through its shared scope provider. This keeps the
> middleware provider-agnostic (no direct Serilog dependency) and directly unit-testable, while
> producing the same result: the id lands on every event in the request, including the provider
> `DelegatingHandler`'s logs. `.Enrich.FromLogContext()` is still enabled in the Serilog config
> for any code that uses `LogContext` directly. This is a refinement of the mechanism, not a
> reversal of the decision.

**No headers are logged, anywhere.** The inbound middleware logs method + **full URL** +
(optionally) bodies only. The provider handler logs method + full URL + status code +
elapsed ms + (optionally) bodies. Request/response **headers are never logged**, which
structurally removes any risk of leaking the `Authorization` bearer (JWT), the GitHub token,
or the Spotify client secret.

**Bodies are opt-in and environment-defaulted.** Body capture is controlled by
`RequestLogging:IncludeApiBodies` and `RequestLogging:IncludeProviderBodies` (both `bool?`),
with `RequestLogging:MaxBodyChars` (default `4096`; bodies truncated past it). When a flag is
**unset** it defaults to `IHostEnvironment.IsDevelopment()` — on in Debug/Development, off in
Release/Production — but either can be explicitly set to `true` to enable body logging **in
Production**, or `false` to disable it in Development. This computed default is a deliberate,
documented exception to the project's "no silent config fallback" rule (which targets
*required* external config); it is recorded in the project memory file.

## Alternatives

**Serilog vs NLog (library choice) — chose Serilog:**

- **Structured-first.** Serilog was designed around structured events / message templates
  from day one — the same `{Named}` placeholder style we already use with `ILogger`. NLog is
  historically text/layout-oriented and gained structured logging later as a layered feature.
- **Enricher model fits the correlation-id need exactly.** `LogContext` +
  `.Enrich.FromLogContext()` is the turnkey way to attach the middleware's correlation id to
  every downstream event — the single most important capability for tracing a fan-out.
- **ASP.NET Core integration & mindshare.** `UseSerilog` is the most widely documented modern
  path and the de-facto community standard for structured logging in .NET, so a reviewer sees
  an idiomatic setup.
- **Turnkey structured sinks.** `CompactJsonFormatter` gives machine-readable JSON file logs
  in one line; the `WriteTo` fluent / `appsettings` config is lighter than NLog's XML config
  model for a small service.
- NLog's strengths (very mature, powerful XML config, marginally higher raw throughput in
  some benchmarks) don't outweigh the structured-first fit here, and its XML config is a
  heavier mental model for this project's needs.

**Option A `UseHttpLogging` (for concern 2).** Rejected in favour of custom middleware: the
built-in component can't inject our correlation id into the log scope and gives less control
over formatting and redaction. It remains a reasonable fallback if the custom middleware ever
becomes a maintenance burden.

**Logging inside each provider (for concern 3).** Rejected: it would duplicate the same code
in every `ISourceProvider` and could miss calls. A `DelegatingHandler` is written once and
applies to all current and future providers.

**Always-log-bodies / never-log-bodies.** Rejected both: always-on leaks secrets and bloats
production logs; never-on removes the debugging value. The environment-defaulted, overridable
toggle keeps the debugging value by default in dev while staying safe (and overridable) in prod.

## Consequences

- One Serilog dependency set is added; every event is written to both the Console and a
  rolling-daily text File sink (`logs/log-YYYYMMDD.txt`, 31-day retention), with a structured
  JSON formatter one config swap away.
- Every log line in a request carries the same correlation id → end-to-end tracing across
  concerns 1–3.
- No header is ever logged → the JWT bearer, GitHub token, and Spotify secret cannot leak via
  logs.
- Body logging is safe-by-default (off in production) but can be deliberately turned on in
  production for a short debugging window via config/env var, and off in development if noisy.
- The `DelegatingHandler` keeps "add a new API" a one-file change *and* makes it automatically
  observable.
- A small, documented exception to the no-silent-fallback rule exists for the body-logging
  default (recorded in project memory); all other config still fails fast when missing.
