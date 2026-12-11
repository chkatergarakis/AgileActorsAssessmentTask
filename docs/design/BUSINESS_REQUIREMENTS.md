# API Aggregator — Business Requirements

> Companion to the technical requirements in `docs/reference/API_Aggregator_Assignment_II.md`
> (the verbatim, **immutable** transcript of the evaluator's brief
> `API_Aggregator_Assignment_II.docx`). That brief defines **what** the assessment
> requires (technical/architectural rules) and is the overall source of truth; it must
> never be edited. **This** document defines the **business behaviour** we commit to
> building and is the source of truth we follow during implementation. Where the two
> overlap, the brief wins on technical obligations; this file wins on product/behaviour
> decisions we have made.

## 1. Vision

Build an ASP.NET Core service that sits in front of several unrelated third‑party
APIs, calls them **in parallel**, normalises their very different responses, and
exposes the combined result through our own endpoints. The value is in the
aggregation plumbing — parallel fan‑out, normalisation, resilience, caching and
statistics — not in the meaning of the underlying data.

## 2. External providers (4)

| Provider        | Domain            | Used by `search` | Used by `location` | Auth style            |
|-----------------|-------------------|:----------------:|:------------------:|-----------------------|
| NewsAPI         | News articles     | ✅               | ✅                 | API key (query param) |
| GitHub          | Public repos      | ✅               | —                  | None / optional token |
| Spotify         | Tracks            | ✅               | —                  | OAuth client creds    |
| OpenWeatherMap  | Current weather   | —                | ✅                 | API key (query param) |

Four providers feeding two endpoints, with NewsAPI deliberately **reused** by both.
This exceeds the "≥3 external APIs" bar and proves the "easy to add a new API"
architecture requirement: adding a provider = implement one `ISourceProvider`, no
endpoint changes.

> **GitHub scope (decided):** GitHub search is **global** across all public repos,
> not account‑scoped. We support time/language qualifiers only. **Geographic/location
> filtering of repositories is explicitly out of scope** — GitHub repos have no
> location field (only free‑text, self‑reported user profile location, which is
> unreliable). No "repos in city X" feature.

## 3. Endpoints

We expose **two distinct aggregation endpoints** (not combined) plus a statistics
endpoint. They share all underlying infrastructure (providers, parallel fan‑out,
Polly resilience, caching, stats recording) and differ only in their final
aggregation/shaping step.

All three endpoints below are **protected** and require a valid JWT bearer token
(see §3.4 and §4 item 5). A token is obtained from the `POST /api/auth/token` endpoint,
which is itself public.

### 3.1 `GET /api/aggregate/search` — unified keyword search (merged list)

One search term is fanned out to News + Spotify + GitHub; every result is projected
onto a **common item shape** so the merged list can be sorted/filtered across
sources.

| Parameter   | Type     | Req | Default          | Meaning / mapping                                                        |
|-------------|----------|:---:|------------------|--------------------------------------------------------------------------|
| `query`     | string   | ✅  | —                | Search term sent to every selected source.                               |
| `sources`   | csv      |     | `news,music,code`| Subset of `news` (NewsAPI), `music` (Spotify), `code` (GitHub).          |
| `sortBy`    | enum     |     | `relevance`      | `relevance` \| `date` \| `title`. Applied to the **merged** list.        |
| `order`     | enum     |     | `desc`           | `asc` \| `desc`.                                                         |
| `from`      | date     |     | —                | Lower date bound → NewsAPI `from`, GitHub `created:>=`. Ignored by music. |
| `to`        | date     |     | —                | Upper date bound → NewsAPI `to`, GitHub `created:<=`. Ignored by music.   |
| `language`  | string   |     | —                | GitHub repo language filter (`code` source only); ignored by others.     |
| `category`  | string   |     | —                | Post‑merge filter on the normalised `category` field.                    |
| `page`      | int      |     | `1`              | Paging over the merged list.                                             |
| `pageSize`  | int      |     | `10` (max `50`)  | Max items **per source** before merge.                                   |

**Normalised item shape** (same for every source):
`{ source, title, category, date, relevance, url, extra }`
where `extra` carries source‑specific fields (author, artist/album, stars, etc.).

**Response envelope:**
```jsonc
{
  "query": "...",
  "generatedAt": "<utc>",
  "sources": { "news": {"status","count","elapsedMs"}, "music": {...}, "code": {...} },
  "totalCount": <int>,
  "items": [ { "source","title","category","date","relevance","url","extra" } ]
}
```
Per‑source `status` is one of `ok` | `fallback` | `error`; a failed source must **not**
fail the whole response (see §4).

### 3.2 `GET /api/aggregate/location` — location dashboard (composite object)

| Parameter      | Type   | Req | Default    | Meaning / mapping                                             |
|----------------|--------|:---:|------------|--------------------------------------------------------------|
| `city`         | string | ✅* | —          | City name, e.g. `Athens`. *Required unless `lat`+`lon` given.|
| `lat` / `lon`  | double |     | —          | Alternative to `city` (geo coordinates).                     |
| `country`      | string |     | —          | ISO‑3166 code to disambiguate the city and scope news.       |
| `units`        | enum   |     | `metric`   | `metric` \| `imperial` (weather).                            |
| `lang`         | string |     | `en`       | Language for weather description and news.                   |
| `maxHeadlines` | int    |     | `5` (max 20)| Number of news headlines to include.                        |

**Response (composite, named field per source):**
```jsonc
{
  "city": "...",
  "generatedAt": "<utc>",
  "weather": { "status", "tempC", "condition", "elapsedMs" },
  "news":    { "status", "count", "headlines": [ ... ], "elapsedMs" }
}
```

### 3.3 `GET /api/stats` — request statistics

| Parameter | Type   | Req | Default | Meaning                              |
|-----------|--------|:---:|---------|--------------------------------------|
| `source`  | string |     | all     | Optional filter to one provider.     |

**Response:** per external provider — total number of requests, average response
time, and counts grouped into performance buckets:
`fast < 100ms`, `average 100–200ms`, `slow > 200ms` (thresholds configurable).
Source data stored **in memory**, thread‑safe.

### 3.4 `POST /api/auth/token` — issue a JWT (public)

Issues a signed JWT bearer token in exchange for valid credentials. This is the one
public endpoint; all `/api/aggregate/*` and `/api/stats` routes require the token it
returns.

**Credential model:** a fixed set of username/password pairs defined in
configuration (no database, no user registration). Per the no‑fallback config rule,
if no users (or no JWT signing secret) are configured the service fails fast at
startup rather than falling back to a default user.

**Request body:**
```jsonc
{ "username": "...", "password": "..." }
```

**Response `200 OK`:**
```jsonc
{
  "accessToken": "<jwt>",
  "tokenType":   "Bearer",
  "expiresIn":   <seconds>   // token lifetime; configurable
}
```
The JWT is signed (HS256) with the configured signing secret and carries at least a
`sub` (username) claim and standard `exp`/`iat` claims.

**Response `401 Unauthorized`:** credentials do not match any configured user. The
response must not reveal whether the username or the password was wrong.

## 4. Cross‑cutting behaviour (applies to every provider call)

1. **Parallelism** — all provider calls for a request run concurrently; total latency
   ≈ the slowest provider, not the sum.
2. **Resilience** — transient failures retried (Polly); a provider that still fails or
   times out degrades to `fallback`/`error` in its `status` block while the rest of
   the response succeeds. No single provider can fail the whole request.
3. **Caching** — responses cached per provider + normalised parameters for a short TTL
   to avoid redundant external calls; cache hits are not counted as external requests
   in stats.
4. **Statistics recording** — every real external call records provider, outcome and
   elapsed time into the in‑memory stats store feeding `/api/stats`.
5. **Authentication** — all `/api/aggregate/*` and `/api/stats` endpoints are behind
   `[Authorize]` and reject requests without a valid JWT bearer token with
   `401 Unauthorized`. `POST /api/auth/token` is the only public endpoint. Tokens are
   validated on every request (signature + expiry); no token state is stored.

## 5. Optional (bonus) features

> JWT bearer auth was previously listed here as optional; it is now **committed
> scope** — see §3.4 and §4.5.

- **Anomaly background service** — periodically inspects stats and logs an anomaly
  when a provider's average response time over the last 5 minutes exceeds its overall
  average by more than 50%.

## 6. Out of scope

- No UI / front‑end (backend service only).
- No persistent database — stats and cache are in memory.
- No GitHub geographic/location filtering (see §2).
- Providers are not semantically joined; `search` interleaves heterogeneous items,
  `location` composes named sections.

## 7. Delivery

Source delivered via a Git repository (GitHub/GitLab) with documentation covering
endpoints, input/output formats, and setup/configuration (API keys, run instructions).
