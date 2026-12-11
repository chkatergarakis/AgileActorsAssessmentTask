# Project Instructions for Claude Code

This is a **C#/ASP.NET Core** assessment project: an API Aggregator service that
fans out to several third-party APIs in parallel, normalises their responses, and
exposes combined results. See `docs/design/BUSINESS_REQUIREMENTS.md` for product behaviour and
`docs/reference/API_Aggregator_Assignment_II.md` for the technical obligations the assessment
imposes. Where they overlap, the brief (`API_Aggregator_Assignment_II.md`) wins on
technical rules; the business requirements file wins on product/behaviour decisions.

### Source of truth — read this first, every session

- `docs/reference/API_Aggregator_Assignment_II.md` is the **overall source of truth**:
  a verbatim markdown transcript of the evaluator's official brief
  `API_Aggregator_Assignment_II.docx`. Read the `.md` at the start of any task to know
  exactly what the assessment requires — do not rely on memory or on this summary alone.
- **Both the `.docx` and its `.md` transcript are IMMUTABLE. Never edit, paraphrase,
  or "correct" either one.** They are the fixed brief handed down by the evaluating
  company. The `.docx` is the ultimate original; the `.md` is the working reference
  (because it is plain text and diff-able). If they ever disagree, the `.docx` wins and
  the `.md` must be regenerated from it.
- Everything else in this repo — this `CLAUDE.md`, `BUSINESS_REQUIREMENTS.md`, code,
  tests, docs — is **derived from** that brief and may be changed freely.

**What the brief requires (quick checklist — the `.md` is authoritative):**
- ASP.NET Core API aggregation service; architecture that makes adding a new API easy.
- Fetch from **≥3 external APIs in parallel**; expose an endpoint returning the
  aggregated data, with **filter + sort** (date, relevance, category).
- **Error handling + graceful transient-failure handling + fallback** when a provider
  is unavailable.
- **Unit tests**; documentation of endpoints, I/O formats, and setup/configuration.
- **Caching** to cut redundant calls; **parallelism** to cut response time.
- **Stats endpoint**: per API, total requests + average response time, grouped into
  performance buckets (`fast <100ms`, `average 100–200ms`, `slow >200ms` — indicative,
  tweakable); in-memory store, **thread-safe/concurrency-safe**.
- **Optional (we treat JWT as committed — see below):** JWT bearer auth; background
  service logging performance anomalies (provider's 5-min average >50% over its overall
  average).
- Delivery via a Git repository.

## Conversation Logging (automated)

Every exchange in this folder is logged automatically to disk. **You (Claude)
do not need to write log entries manually** — a `Stop` hook handles it after
every turn. Do not append to the log files yourself; that would create
duplicates.

**How it works:**
- The `Stop` hook in `.claude/settings.local.json` runs
  `.claude/scripts/log-conversation.ps1` after each turn.
- The script reads the session transcript and appends the latest question and
  answer to a daily log.

**Where:** `conversation-logs/` in the project root, one file per day named
`YYYY-MM-DD.md` (e.g. `conversation-logs/2026-12-11.md`).

**Local-only — never committed.** `conversation-logs/` is git-ignored. These logs
are for the user's benefit only and must stay out of the delivered repository; a
reviewer should never see logged AI-conversation transcripts in the assessment repo.

**Entry format** (written by the script):

```
## [HH:MM] <first line of the question>

**Q:** <the user's question>

**A:** <Claude's answer text>

---
```

**Notes:**
- The script de-duplicates on the assistant turn, so re-running it is safe.
- It strips injected `<system-reminder>` blocks from the logged question.
- If logging ever stops working, check that the `Stop` hook is still present
  (run `/hooks`) and that the script path in `settings.local.json` is correct.

## Documentation & project structure

**The graded deliverable is the running service: code + unit tests + a root
`README.md`.** Spend effort there first. The assessment brief explicitly scores
documentation of "endpoints, input/output formats, and setup/configuration
instructions", so treat the root `README.md` as the primary document a reviewer
opens: quick-start / run instructions, configuration (API keys), an endpoint
summary with input/output examples, and links out to any deeper docs.

- Keep `docs/design/BUSINESS_REQUIREMENTS.md` as the product/behaviour source of
  truth (our authored API-contract spec). The official brief from the evaluating
  company — `docs/reference/API_Aggregator_Assignment_II.md` (verbatim transcript of
  `API_Aggregator_Assignment_II.docx`) — is the overall source of truth and wins on
  technical obligations. Both the `.md` and the `.docx` are immutable (see "Source of
  truth" above).
- `docs/design/architecture.md` is a lean, **tracked** design doc: solution/folder
  structure, the provider integration table, and a requirement→implementation→test
  traceability matrix that doubles as the build checklist. Keep it in sync as the
  implementation lands. (It is deliberately lean — distinct from the on-hold heavier
  apparatus below.)
- `docs/design/adr/` holds **Architecture Decision Records** — the durable *why* behind each
  significant technical decision (context / decision / alternatives / consequences), and
  `docs/design/plan-NN-*.md` holds **per-slice build plans** — the *what next*. Both are
  **tracked** (see ADR-0001). Write an ADR when a decision a third reader would question is
  made; create/refresh the slice's plan doc before starting each build slice. Never edit an
  accepted ADR to reverse it — add a superseding ADR.
- The remaining heavier apparatus (`docs/design/project-design.md`,
  `docs/design/project-functions.md`) stays **on hold, local-only, and git-ignored**; it
  will be re-examined once the application is built; don't invest in it unless asked.
  (Per-slice `plan-NN-*.md` docs and `docs/design/adr/` are the exception — now tracked.)
- The configuration guide (`docs/design/configuration-guide.md`) and reference
  material (`docs/reference/`) remain tracked and useful — they support the graded
  documentation.

## API endpoints & Postman

- Every API endpoint must be accompanied by a Postman collection. Keep the Postman
  files under `docs/postman/` together with environment json files.
- The four endpoints to cover: `GET /api/aggregate/search`,
  `GET /api/aggregate/location`, `GET /api/stats`, and `POST /api/auth/token`. JWT
  bearer auth is **committed scope**, not optional: the three `/api/*` data endpoints
  are protected and require a valid token; `POST /api/auth/token` is the one public
  endpoint that issues it. (The brief lists JWT as optional; we have decided to
  implement it — see `BUSINESS_REQUIREMENTS.md` §3.4/§4.)

## configuration-guide

**Providers (4):** NewsAPI, OpenWeatherMap, Spotify, and **GitHub**. GitHub is a
first-class provider (public-repo search) implemented as its own `ISourceProvider`
like the others; see `BUSINESS_REQUIREMENTS.md` §2. GitHub calls work unauthenticated
but support an **optional** personal-access token to raise rate limits.

If asked to create a configuration guide, create it at
`docs/design/configuration-guide.md` and explain the following for this project's
configuration (NewsAPI key, OpenWeatherMap key, Spotify OAuth client id/secret,
**GitHub optional personal-access token**, JWT signing secret, cache TTL, stats bucket
thresholds):

- If multiple configuration sources exist (appsettings.json, environment variables,
  user secrets, CLI params), explain each and their **priority order**.
- The purpose and use of each configuration variable.
- How the user can obtain the value (e.g. where to register for each provider key).
- The recommended approach for storing/managing it (e.g. user secrets / env vars for
  secrets, never committed).
- The available options for the variable and what each means for the project.
- Any default value for the parameter.
- For configuration parameters that expire (e.g. API keys, OAuth secrets, tokens),
  propose adding a companion parameter to capture the value's **expiration date**, so
  the service can proactively warn before it lapses.

## Configuration: no silent fallbacks

- Never create fallback solutions for configuration settings. If a required
  configuration setting is not provided, raise the appropriate exception (fail fast,
  ideally at startup). Never substitute a missing config value with a default or a
  fallback value.
- If I ask you to make an exception to this rule, record the exception in the
  project's memory file **before** implementing it.
- **Note — two different "fallbacks":** this rule is about *missing configuration*.
  It is distinct from the *runtime provider fallback* behaviour in
  `docs/design/BUSINESS_REQUIREMENTS.md` §4, where a failing external provider degrades to a
  `fallback`/`error` status without failing the whole request. That runtime
  degradation is required and intended.

## Coding conventions (C# / .NET)

- All application and tool code is **C# targeting .NET** (ASP.NET Core). This is a
  .NET project — do not introduce other languages for application code.
- **Target framework is `net10.0`** (.NET 10, current LTS) for every project in the
  solution — the API, the `*.Tests` project, and any tooling. The build machine has
  the .NET 10 SDK (10.0.x) and ASP.NET Core 10 runtime installed. Pin the SDK with a
  `global.json` and state the required SDK version in the root `README.md`.
- Use async/await for all I/O (every external provider call is async); nullable
  reference types enabled; dependency injection for providers and services.
- Adding a new external API = implement one `ISourceProvider` with no endpoint
  changes (see the "easy to add an API" requirement).
- **Thread-safety is explicitly graded.** The in-memory stats store is written
  concurrently by parallel provider calls, so it must be concurrency-safe by
  construction (e.g. `ConcurrentDictionary`, `Interlocked`, or appropriate locking) —
  never a plain `Dictionary`/`List` mutated from multiple requests. Treat correct
  concurrency handling in the stats store as a review focus, not an afterthought.

## Reusable test & tooling helpers

- Ad-hoc test/probe scripts go in a `test_scripts/` folder (create it if missing).
  Formal automated tests belong in a dedicated `*.Tests` project (xUnit/NUnit).
- **Unit tests are a graded criterion — cover the behaviours the assessment names,
  not just happy paths.** At minimum: per-provider response normalisation onto the
  common item shape; resilience/fallback (a provider that fails or times out degrades
  to `fallback`/`error` without failing the whole request); stats recording,
  bucketing (`fast`/`average`/`slow`) and thread-safety under concurrent writes;
  JWT issue + validation (valid token, expired/invalid token → 401); and the
  fail-fast behaviour when required configuration is missing. Mock external HTTP so
  tests don't hit live providers.
- Before writing a new script, check whether existing project helpers already cover
  the need. If so, extend the existing helper; otherwise write a generic, reusable
  version rather than a one-off. The goal is a consistent, reusable toolset (for
  testing, data generation, information collection) as the project grows.
- Document any reusable tool/helper you create in this CLAUDE.md so it can be reused
  consistently.

## Issue tracking

- Maintain `Issues - Pending Items.md` at the project root. Register any issue,
  pending item, inconsistency, or discrepancy you detect there. When you fix a
  defect, check this file and remove the corresponding item.
- Organise it with pending items on top (most critical/important first) and completed
  items after.

## Working conventions

- When I ask you to locate code, give me the folder, file name, class, and line
  number together with the code extract.
- Don't perform any version control operation unless I explicitly request it.
