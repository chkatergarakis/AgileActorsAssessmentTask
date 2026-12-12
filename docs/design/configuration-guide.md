# Configuration Guide

How to configure the API Aggregator service: where to get each credential, how to set it, the
priority order of configuration sources, and the theory (Microsoft's guidance) behind the
recommended storage. This is the reference the root `README.md` and `architecture.md` point at.

> **Status.** All four providers (GitHub, NewsAPI, Spotify, OpenWeatherMap) and JWT authentication
> are implemented and read by the running service (Plans 01–06).

---

## 1. Quick start — configure and run

The service fails fast: if a **required** setting is missing or invalid, the host throws at
startup rather than running in a half-configured state (see §4). The minimum to boot today is a
**NewsAPI key** (GitHub works with no credential).

```powershell
# 1. From the repo root, register the one required secret for local dev:
dotnet user-secrets set "NewsApi:ApiKey" "<your-newsapi-key>" --project src/ApiAggregator.Api

# 2. (Optional) a GitHub token to raise the rate limit:
dotnet user-secrets set "GitHub:Token" "<your-github-pat>" --project src/ApiAggregator.Api

# 3. Run:
dotnet run --project src/ApiAggregator.Api

# 4. Verify (second call is served from cache; stats show per-source timings):
#    GET https://localhost:<port>/api/aggregate/search?query=aggregator
#    GET https://localhost:<port>/api/stats
```

`user-secrets` requires the `UserSecretsId` that is already present in
`src/ApiAggregator.Api/ApiAggregator.Api.csproj` — no extra setup needed.

---

## 2. Settings reference

Each setting lists: **where it comes from**, **what it's for**, **how to get the value**,
**required/optional**, and **default**. Secrets must come from a secret source (§3), never
`appsettings.json`.

### 2.1 Providers

#### GitHub — `GitHub` section

| Key              | Purpose                                              | Required | Default (`appsettings.json`) |
|------------------|------------------------------------------------------|----------|------------------------------|
| `GitHub:BaseUrl` | Base address of the GitHub REST API; must be absolute URI | **Yes**  | `https://api.github.com`     |
| `GitHub:Token`   | Personal-access token; **only raises the rate limit** | No       | *(none — unauthenticated)*   |

- **How to get the token:** GitHub → *Settings → Developer settings → Personal access tokens →
  Fine-grained tokens* (or classic). Public-repo search needs **no scopes**; a token just lifts
  the unauthenticated rate limit (10 → 30 req/min for search). Create at
  <https://github.com/settings/tokens>.
- **Why `Token` is optional (not a silent fallback):** GitHub public search works without
  credentials, so absence genuinely means "no token", not a missing default. It is the one
  provider credential that is nullable. Everything else required is validated (§4).

#### NewsAPI — `NewsApi` section

| Key               | Purpose                                            | Required | Default (`appsettings.json`) |
|-------------------|----------------------------------------------------|----------|------------------------------|
| `NewsApi:BaseUrl` | Base address of NewsAPI; must be absolute URI      | **Yes**  | `https://newsapi.org`        |
| `NewsApi:ApiKey`  | NewsAPI key, sent as the `X-Api-Key` **header**    | **Yes**  | *(none — must be supplied)*  |

**How to get the key:**
1. Go to <https://newsapi.org/register>.
2. Sign up (name + email + password) — it's free.
3. Your **API key** (32-char hex) is shown on registration and always at
   <https://newsapi.org/account>.

**Free ("Developer") plan limits** — fine for this assessment, but note: ~100 requests/day,
results delayed ~24h, `/v2/everything` limited to the **last month** of articles, and
**localhost-only** (requests from a deployed domain are rejected on the free plan). None of this
blocks local development.

> The key is sent as the `X-Api-Key` header, never in the query string, so it does not appear in
> the full-URL lines written by the provider logging handler.

#### Spotify — `Spotify` section

| Key                      | Purpose                                             | Required | Default (`appsettings.json`)   |
|--------------------------|-----------------------------------------------------|----------|--------------------------------|
| `Spotify:BaseUrl`        | Web API base; must be absolute URI                  | **Yes**  | `https://api.spotify.com`      |
| `Spotify:AccountsUrl`    | Token endpoint base; must be absolute URI           | **Yes**  | `https://accounts.spotify.com` |
| `Spotify:ClientId`       | OAuth client id (client-credentials flow)           | **Yes**  | *(none — must be supplied)*    |
| `Spotify:ClientSecret`   | OAuth client secret                                 | **Yes**  | *(none — must be supplied)*    |

- **How to get client id/secret:**
  1. Go to <https://developer.spotify.com/dashboard> and **log in** (any free or premium Spotify
     account works). Accept the Developer Terms on first use.
  2. Click **Create app** and fill in the form:
     - *App name* / *App description* — anything (e.g. "API Aggregator Assessment").
     - *Redirect URI* — **the form requires one even though this service never uses it.** We use
       the server-to-server **client-credentials** flow, which does not redirect, so enter a
       harmless placeholder such as `http://localhost:5000/callback` and move on.
     - *Which API/SDKs* — tick **Web API**.
  3. Save, then open the app's **Settings** → copy the **Client ID** and click *View client secret*
     to reveal the **Client Secret**.

  The client-credentials flow reaches only **public catalog** data (track search), which is all
  this service needs. If the secret is leaked or rotated, regenerate it in the dashboard and re-run
  the `user-secrets set` command below with the new value.
- **Set them locally:**
  ```powershell
  dotnet user-secrets set "Spotify:ClientId" "<id>" --project src/ApiAggregator.Api
  dotnet user-secrets set "Spotify:ClientSecret" "<secret>" --project src/ApiAggregator.Api
  ```
- The service exchanges these for a short-lived bearer at `{AccountsUrl}/api/token` and caches it
  until just before it expires (ADR-0008); you only ever configure the id/secret.

#### OpenWeatherMap — `OpenWeatherMap` section *(Planned — Plan 05, location endpoint)*

| Key                       | Purpose                                      | Required |
|---------------------------|----------------------------------------------|----------|
| `OpenWeatherMap:BaseUrl`  | API base (`https://api.openweathermap.org`)  | **Yes**  |
| `OpenWeatherMap:ApiKey`   | API key (query param on current-weather call)| **Yes**  |

- **How to get the key:** <https://home.openweathermap.org/users/sign_up> → *API keys* tab. A new
  key can take up to ~2 hours to activate.

### 2.2 Security — `Jwt` section

| Key                        | Purpose                                                      | Required | Secret |
|----------------------------|--------------------------------------------------------------|----------|--------|
| `Jwt:SigningKey`           | HS256 secret used to sign/validate bearer tokens (≥ 32 bytes)| **Yes**  | Yes    |
| `Jwt:Users:N:Username`     | Username of a configured credential pair (`N` = 0, 1, …)     | **Yes** (≥ 1 user) | No |
| `Jwt:Users:N:Password`     | Password for that user                                       | **Yes**  | Yes    |
| `Jwt:Issuer`               | Expected token issuer (`iss`)                                | **Yes**  | No     |
| `Jwt:Audience`             | Expected token audience (`aud`)                              | **Yes**  | No     |

- **No default user, fail-fast:** a missing signing key, a key shorter than 32 bytes, or an empty
  `Jwt:Users` list aborts startup (`BUSINESS_REQUIREMENTS.md` §3.4, ADR-0010) — there is no built-in
  user to fall back to.
- **Only `SigningKey` and the `Users` passwords are secrets** → user-secrets / environment variables,
  never committed. `Issuer`, `Audience`, and `AccessTokenLifetimeSeconds` (§2.3) are non-secret and
  live in `appsettings.json`.
- **How to get the signing key:** you generate it — it is a shared secret, not obtained from a third
  party. Use a long random value, e.g.
  `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`.
- **Set them locally:**
  ```powershell
  dotnet user-secrets set "Jwt:SigningKey" "<32+ byte secret>" --project src/ApiAggregator.Api
  dotnet user-secrets set "Jwt:Users:0:Username" "alice" --project src/ApiAggregator.Api
  dotnet user-secrets set "Jwt:Users:0:Password" "<password>" --project src/ApiAggregator.Api
  # Add more users by incrementing the index (Jwt:Users:1:…, Jwt:Users:2:…):
  dotnet user-secrets set "Jwt:Users:1:Username" "bob" --project src/ApiAggregator.Api
  dotnet user-secrets set "Jwt:Users:1:Password" "<password>" --project src/ApiAggregator.Api
  ```
- **Obtaining a token:** `POST /api/auth/token` with `{ "username", "password" }` returns
  `{ accessToken, tokenType: "Bearer", expiresIn }`; send `Authorization: Bearer <accessToken>` to
  the three `/api/*` data endpoints.

### 2.3 Behaviour (non-secret, live in `appsettings.json`)

These are **not secrets** but still have **no in-code defaults** — they are committed in
`appsettings.json` and validated at startup, so they are tweakable without being silently
defaulted in code.

| Key                              | Purpose                                                        | Default |
|----------------------------------|----------------------------------------------------------------|---------|
| `Cache:TtlSeconds`               | Fresh window: how long a cached result short-circuits a provider call | `60`    |
| `Cache:FallbackMaxStaleSeconds`  | Max age a stale entry may still be served as fallback on failure (must be `>= TtlSeconds`) | `600`   |
| `Stats:FastMaxMs`                | Upper bound (exclusive) of the `fast` bucket, ms               | `100`   |
| `Stats:SlowMinMs`                | Lower bound (exclusive) of the `slow` bucket, ms (`>= FastMaxMs`) | `200`   |
| `Resilience:RetryCount`          | Retry attempts after first failure (exp. backoff + jitter)     | `3`     |
| `Resilience:BaseDelayMs`         | Base delay before first retry, ms                              | `200`   |
| `Resilience:TimeoutSeconds`      | Per-call timeout, seconds                                      | `10`    |
| `Jwt:AccessTokenLifetimeSeconds` | Issued-token lifetime, seconds (the `expiresIn` returned to callers) | `3600`  |
| `RequestLogging:MaxBodyChars`    | Truncation length for logged bodies                            | `4096`  |
| `RequestLogging:IncludeApiBodies`      | Log inbound bodies; **unset ⇒ on in Development, off in Production** | *(env)* |
| `RequestLogging:IncludeProviderBodies` | Log outbound provider bodies; same env-defaulting             | *(env)* |

> The two `Include…Bodies` flags are the **single documented exception** to the no-silent-fallback
> rule: left unset they default to the environment (ADR-0006).

### 2.4 Settings that expire — companion expiry parameter

Per the project convention, any credential that can expire (provider keys, OAuth secrets, JWT
signing key) should have a companion `…ExpiresOn` setting (ISO-8601 date) so the service can warn
before it lapses — e.g. `NewsApi:ApiKeyExpiresOn`, `Spotify:ClientSecretExpiresOn`. The storage
mechanism (§3) never expires; only the **value's validity at the provider** does. These companion
parameters are proposed; wire them up when each provider's startup validation is finalised.

---

## 3. Configuration sources, priority, and storage

### 3.1 Priority order (highest wins)

ASP.NET Core layers configuration providers; later sources override earlier ones. For this
service, effective precedence is:

1. **Command-line arguments** — `--NewsApi:ApiKey=…`
2. **Environment variables** — `NewsApi__ApiKey` (double underscore `__` = the `:` separator)
3. **User secrets** — `secrets.json` (Development environment only, by default)
4. **`appsettings.{Environment}.json`** — e.g. `appsettings.Development.json`
5. **`appsettings.json`** — committed, non-secret baseline

So `appsettings.json` holds non-secret baselines (`BaseUrl`s, cache/stats/resilience values); a
user-secret or environment variable supplies/overrides secrets without touching the repo.

### 3.2 Where each value should live

| Value kind                             | Recommended source                          |
|----------------------------------------|---------------------------------------------|
| Secrets (API keys, client secret, JWT signing key) | **User secrets** (local dev) / **environment variables** (CI, container, deploy) |
| Non-secret URLs & tuning (BaseUrls, cache/stats/resilience) | `appsettings.json` (committed)      |
| Per-environment non-secret overrides   | `appsettings.{Environment}.json`            |

**Never commit a secret to `appsettings.json` or any file in the repo.**

### 3.3 Setting secrets locally — user secrets

```powershell
# Set / overwrite a secret:
dotnet user-secrets set "NewsApi:ApiKey" "<your-key>" --project src/ApiAggregator.Api

# List everything currently stored:
dotnet user-secrets list --project src/ApiAggregator.Api

# Remove one key, or clear all:
dotnet user-secrets remove "NewsApi:ApiKey" --project src/ApiAggregator.Api
dotnet user-secrets clear --project src/ApiAggregator.Api
```

### 3.4 Setting secrets for CI / deployment — environment variables

```powershell
$env:NewsApi__ApiKey = "<your-key>"     # double underscore maps to the ":" separator
dotnet run --project src/ApiAggregator.Api
```

Environment variables outrank user secrets (§3.1), so a deploy/CI value cleanly overrides a local
one without editing files.

---

## 4. Fail-fast: no silent configuration fallbacks

Every required setting is bound with `AddOptions<T>().Bind(...).ValidateDataAnnotations()
.ValidateOnStart()`. If a required value is missing or invalid the **host throws at startup** —
it never substitutes a default. This is a deliberate project rule: a misconfiguration surfaces
immediately and loudly, not as puzzling runtime behaviour.

Examples that will stop startup:

- `NewsApi:ApiKey` not set → `OptionsValidationException` (`ApiKey` is `[Required]`).
- `Cache:FallbackMaxStaleSeconds` < `Cache:TtlSeconds` → cross-field validation error.
- `Stats:SlowMinMs` < `Stats:FastMaxMs`, or any of the tuning values ≤ 0 → range error.
- A `BaseUrl` that is not an absolute URI → validation error.

The only intentional exception is the pair of `RequestLogging:Include…Bodies` flags, which default
to the environment when unset (§2.3, ADR-0006). Runtime **provider** fallback (a failing external
API degrading to `fallback`/`error` without failing the whole request) is a separate, intended
behaviour (ADR-0007) — not a configuration fallback.

---

## 5. Theory & Microsoft guidance — how user secrets work

Understanding the mechanism explains why the recommendations above are safe.

- **What the Secret Manager is.** `dotnet user-secrets` (the Secret Manager tool) stores
  development secrets **outside the project tree** so they cannot be accidentally committed. It
  is a development convenience, **not an encryption or production secret store** — Microsoft is
  explicit that user secrets are **not encrypted** and must not be used for production secrets.

- **Where they are stored (Windows).** A per-user, per-project plaintext JSON file:

  ```
  %APPDATA%\Microsoft\UserSecrets\<UserSecretsId>\secrets.json
  ```

  i.e. `C:\Users\<you>\AppData\Roaming\Microsoft\UserSecrets\<id>\secrets.json`. On Linux/macOS it
  is `~/.microsoft/usersecrets/<UserSecretsId>/secrets.json`.

- **The `UserSecretsId` link.** The GUID in `ApiAggregator.Api.csproj`
  (`<UserSecretsId>…</UserSecretsId>`) is what ties the project to that folder. It is just a key —
  not a secret itself — and is safe to commit. Different projects with different ids keep their
  secrets separate.

- **How the app reads them.** `WebApplication.CreateBuilder` automatically adds the user-secrets
  configuration provider **when the environment is Development**, so `IConfiguration` /
  `IOptions<T>` see the values with no extra code. In Production the provider is not added — hence
  environment variables are the deployment mechanism.

- **Lifetime — they do not expire.** There is no TTL on a stored secret. Values persist across
  builds, reboots, and `git clean` (they live outside the repo) until you `remove`/`clear` them or
  delete the file. They are **per Windows user** and do not roam to other machines or accounts.
  (The *value* can still be revoked/rotated by the provider — that is independent of the storage,
  and the reason for the companion expiry parameters in §2.4.)

- **Why this matches our storage rules (§3.2).** Because the store is plaintext and
  development-only, secrets belong in user secrets **for local dev** and in environment variables
  (or a real secret manager) **for CI/production** — never in committed files.

**Reference:** Microsoft Learn — *Safe storage of app secrets in development in ASP.NET Core*
(<https://learn.microsoft.com/aspnet/core/security/app-secrets>).
