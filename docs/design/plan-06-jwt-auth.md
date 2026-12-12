# Plan 06 — JWT bearer auth (`POST /api/auth/token` + `[Authorize]`)

- Status: **Implemented** (2026-12-12). Build order slice 6 (`architecture.md` §5). Closed the one
  remaining committed-but-unimplemented feature: the three data endpoints are protected behind JWT
  and tokens are issued from a single public endpoint. Build clean (0 warnings), **126 tests green**
  (was 103; +23 — `TokenServiceTests`, `AuthControllerTests`, `AuthEndpointTests`,
  `JwtOptionsValidationTests`). ADR-0010 accepted. Auth is self-contained (no external provider), so
  unlike Plans 03/04/05 there is **no network-dependent live-verification follow-up**.
- Closes traceability rows (see `architecture.md` §4): **row 12** (JWT bearer auth: valid token →
  200; missing/expired/invalid → 401; token issue) and **row 13** (fail-fast on missing required
  config — here, JWT signing secret and configured users). Row 13 already holds for provider keys;
  this slice extends it to the auth config.
- Governing ADR: **ADR-0010** (JWT authentication — *to be written with this slice*, `Proposed` →
  `Accepted`). Relies on **0002** (single project), **0003** (feature folder — `Features/Auth/`),
  **0004** (DTOs co-located in the feature folder; no shared contracts folder), **0005** (interface
  seam — `ITokenService` so the controller is unit-testable).
- Committed scope, not optional: the brief lists JWT as optional, but we committed it
  (`CLAUDE.md`, `BUSINESS_REQUIREMENTS.md` §3.4/§4 item 5, §5 note). This slice makes that real.

## Goal

Add `POST /api/auth/token` — the **one public** endpoint — which exchanges a configured
username/password for a signed HS256 JWT, and put `[Authorize]` on the three data endpoints
(`/api/aggregate/search`, `/api/aggregate/location`, `/api/stats`) so they reject tokenless or
invalid requests with `401`. Contract (`BUSINESS_REQUIREMENTS.md` §3.4):

```jsonc
// POST /api/auth/token   (public)
// request
{ "username": "...", "password": "..." }

// 200 OK
{
  "accessToken": "<jwt>",
  "tokenType":   "Bearer",
  "expiresIn":   3600        // token lifetime in seconds; configurable
}

// 401 Unauthorized — credentials do not match any configured user.
// The response must NOT reveal whether the username or the password was wrong.
```

The JWT is signed **HS256** with the configured signing secret and carries at least `sub` (username)
plus standard `iat`/`exp` claims. Tokens are validated on every request (signature + expiry); **no
token state is stored** — stateless bearer validation only.

## Credential & config model (per `BUSINESS_REQUIREMENTS.md` §3.4 + the no-fallback rule)

- A **fixed set of username/password pairs defined in configuration** — no database, no registration.
- Per the "no silent config fallback" rule (`CLAUDE.md`): if **no users** or **no signing secret**
  is configured, the service **fails fast at startup** — never a default/built-in user. No memory
  exception is needed (no default is being introduced).
- The signing secret and the user passwords are **secrets** → user-secrets / environment variables,
  never committed. `appsettings.json` holds only the non-secret `Jwt` shape (issuer, audience,
  lifetime); the `Users` list and `SigningKey` come from secrets.

> **Password storage note:** this is an assessment with a fixed, config-defined user set, so
> plaintext-in-secrets passwords (compared with a fixed-time `CryptographicOperations.
> FixedTimeEquals`) are acceptable and documented. Call this out in ADR-0010 as a deliberate scope
> limit (a real system would store a salted hash); do not build password hashing in this slice.

## Seam introduced this slice (per ADR-0005)

- `ITokenService` — `TokenResult Issue(string username)` (claims + signing) and
  `AuthResult Authenticate(string username, string password)` so the controller holds no crypto and
  is unit-testable. Shape TBD during build; keep credential-checking and token-minting behind it.
- `JwtOptions` — strongly-typed config bound from the `Jwt` section, validated at startup
  (`ValidateDataAnnotations` + `ValidateOnStart`), mirroring `NewsApiOptions`.

## Scope — files to create / change

```
src/ApiAggregator.Api/
├── Program.cs                                    # CHANGE:
│                                                 #  - AddOptions<JwtOptions>().Bind(...)
│                                                 #    .ValidateDataAnnotations().ValidateOnStart()
│                                                 #  - AddAuthentication(JwtBearerDefaults...)
│                                                 #    .AddJwtBearer(...) with TokenValidationParameters
│                                                 #    (ValidateIssuer/Audience/Lifetime/SigningKey,
│                                                 #     ClockSkew tightened) sourced from JwtOptions
│                                                 #  - AddAuthorization()
│                                                 #  - app.UseAuthentication(); app.UseAuthorization();
│                                                 #    ordered AFTER UseRouting/UseHttpsRedirection and
│                                                 #    BEFORE MapControllers; "/" and "/health" stay
│                                                 #    anonymous (already outside controllers)
│                                                 #  - register ITokenService -> TokenService
├── appsettings.json                              # CHANGE: non-secret Jwt section
│                                                 #   { Issuer, Audience, AccessTokenLifetimeSeconds }
│                                                 #   SigningKey + Users are secrets (NOT here)
├── Configuration/
│   └── JwtOptions.cs                             # NEW: Issuer, Audience, SigningKey (required, min
│                                                 #   length for HS256), AccessTokenLifetimeSeconds
│                                                 #   (required, > 0), Users (required, non-empty list
│                                                 #   of {Username, Password}); IValidatableObject
└── Features/
    └── Auth/
        ├── AuthController.cs                     # NEW: [AllowAnonymous] POST /api/auth/token
        ├── TokenRequest.cs                       # NEW: { Username, Password } ([Required])
        ├── TokenResponse.cs                      # NEW: { AccessToken, TokenType="Bearer", ExpiresIn }
        ├── ITokenService.cs                      # NEW: seam (authenticate + issue)
        └── TokenService.cs                       # NEW: fixed-time credential check + HS256 minting

src/ApiAggregator.Api/Features/Search/SearchController.cs      # CHANGE: add [Authorize]
src/ApiAggregator.Api/Features/Location/LocationController.cs  # CHANGE: add [Authorize]
src/ApiAggregator.Api/Features/Stats/StatsController.cs        # CHANGE: add [Authorize]

tests/ApiAggregator.Api.Tests/
├── Features/
│   └── AuthControllerTests.cs                    # NEW: valid creds -> 200 + token; bad creds -> 401
├── Infrastructure/ (or Features/Auth/)
│   └── TokenServiceTests.cs                      # NEW: claims (sub/iat/exp), HS256, lifetime, wrong
│                                                 #   user/password both -> same failure (no leak)
├── Configuration/
│   └── JwtOptionsValidationTests.cs              # NEW: missing SigningKey / empty Users -> start throws
└── TestHelpers/
    ├── TestWebApplicationFactory.cs              # CHANGE: supply Jwt:SigningKey + at least one
    │                                             #   Jwt:Users entry so the host boots; expose a helper
    │                                             #   to mint a valid bearer for authorized-endpoint tests
    └── (existing integration tests for search/location/stats) # CHANGE: attach a valid bearer, since
                                                  #   those endpoints are now protected
```

> **Reuse existing helpers** (CLAUDE.md "reusable helpers"): extend `TestWebApplicationFactory` with
> the Jwt secrets and a token-minting helper rather than adding a new host or a bespoke auth mock.
> Any existing integration test that calls a now-protected endpoint must send the bearer — update
> them in this slice; a tokenless call there must assert `401` in at least one dedicated test.

## Technical decisions specific to this slice

- **`Microsoft.AspNetCore.Authentication.JwtBearer`** for validation and
  **`System.IdentityModel.Tokens.Jwt`** (`JwtSecurityTokenHandler`) for issuance — the standard
  ASP.NET Core stack, HS256 with a symmetric `SigningKey`. Record the package choice in ADR-0010.
- **`[AllowAnonymous]` on the token endpoint, `[Authorize]` on the three data controllers.** `"/"`
  and `"/health"` are minimal-API endpoints outside the controllers and already anonymous (see the
  comment at `Program.cs:254`); they need no change but must be verified to still work tokenless.
- **Middleware order:** `UseAuthentication()` then `UseAuthorization()`, placed after
  `UseHttpsRedirection()`/routing and **before** `MapControllers()`. The request/response logging
  middleware stays outermost (runs first) so 401s are still logged with a correlation id.
- **No username/password leak on failure** (§3.4): authenticate returns a single opaque failure for
  both unknown-user and wrong-password; compare passwords with `CryptographicOperations.
  FixedTimeEquals` to avoid timing differences. The 401 body carries a generic message only.
- **Tightened `ClockSkew`.** Default `TokenValidationParameters.ClockSkew` is 5 minutes; set it small
  (e.g. 30s) so an "expired token → 401" test is deterministic and expiry is meaningful.
- **Fail-fast, no fallback.** Missing `Jwt:SigningKey`, empty `Jwt:Users`, or a signing key too short
  for HS256 → startup throws via `ValidateOnStart`. Consistent with CLAUDE.md and row 13.
- **Stateless.** No refresh tokens, no revocation list, no server-side session — out of scope and not
  required; note it in ADR-0010.

## Explicitly out of scope for this slice (lands later)

- Anomaly background service (bonus) → **Plan 07**.
- README auth section + Postman `POST /api/auth/token` request, a saved bearer environment variable,
  and collection-level auth so the protected requests carry the token → **Plan 08** docs pass. (This
  slice may add a note; the full Postman wiring is the docs slice.)
- Roles/scopes/claims-based authorization, refresh tokens, password hashing — not required.

## Test plan

Mock all HTTP as before; never hit live providers. For issuance/validation, assert on the decoded
token and on endpoint status codes via `TestWebApplicationFactory`.

1. **Token issue — happy path.** Valid configured creds → `200`, body has `accessToken`,
   `tokenType = "Bearer"`, `expiresIn` = configured lifetime.
2. **Token claims.** Decoded JWT has `sub = username`, `iat`, `exp ≈ iat + lifetime`, alg `HS256`,
   configured issuer/audience.
3. **Bad credentials — no leak.** Unknown username and known-username/wrong-password both → `401`
   with the **same** generic body (no indication which field was wrong).
4. **Protected endpoint, no token → 401.** `GET /api/aggregate/search` (and location, and stats)
   without an `Authorization` header → `401`.
5. **Protected endpoint, valid token → 200.** Same endpoints with a freshly minted bearer → `200`.
6. **Expired token → 401.** Token minted with a past `exp` (via the service/`TimeProvider` or short
   lifetime) → `401`; relies on tightened `ClockSkew`.
7. **Invalid signature → 401.** Token signed with a different key → `401`.
8. **Public endpoints stay anonymous.** `POST /api/auth/token`, `GET /`, `GET /health` reachable with
   no token.
9. **Fail-fast config.** Missing `Jwt:SigningKey` → host start throws; empty `Jwt:Users` → throws;
   signing key shorter than the HS256 minimum → throws.

## Acceptance criteria

- `dotnet build` (0 warnings) and `dotnet test` succeed; all Plan-06 tests green and the existing
  suite stays green (integration tests updated to carry a bearer).
- The three data endpoints return `401` without a valid token and behave exactly as before **with**
  one; `POST /api/auth/token`, `/`, and `/health` remain public.
- `POST /api/auth/token` with configured creds returns a decodable HS256 JWT bearing `sub`/`iat`/`exp`
  and the configured issuer/audience; wrong creds return `401` without leaking which field failed.
- Omitting the signing secret or the user list makes startup throw (fail-fast).
- The only edits outside new files are `Program.cs` (options + auth wiring + middleware order), the
  `[Authorize]` attributes on the three controllers, `appsettings.json` (non-secret `Jwt`), and the
  test host/integration-test updates.

## Verification

```
dotnet build
dotnet test
# user-secrets (never commit): Jwt:SigningKey  and  Jwt:Users:0:Username / Jwt:Users:0:Password
dotnet run --project src/ApiAggregator.Api
# POST /api/auth/token  { "username": "...", "password": "..." }   -> 200 { accessToken, tokenType, expiresIn }
# GET  /api/aggregate/search?query=...            (no token)       -> 401
# GET  /api/aggregate/search?query=...  Authorization: Bearer <t>  -> 200
# GET  /  and  GET /health                        (no token)       -> 200
```

## Follow-ups (after the slice lands)

- Update `architecture.md` §5 build-order line 6 status and §4 traceability rows 12 & 13 to "done".
- Remove nothing from `Issues - Pending Items.md` (no defect fixed); if integration verification is
  network-independent here (auth is self-contained, no external provider), no new "live verification"
  pending item is needed — note that in the completed entry.
- Write **ADR-0010** (JWT authentication) and mark it `Accepted`: package choice, HS256 + symmetric
  key, config-defined users, plaintext-password-in-secrets scope limit, stateless (no refresh/
  revocation), tightened `ClockSkew`, middleware ordering.
- Confirm `configuration-guide.md` documents `Jwt:SigningKey`, `Jwt:Users`, issuer/audience, and
  lifetime (it already lists a JWT signing secret — verify it stays in sync).
- Flag the Postman + README auth wiring as the first item for the **Plan 08** docs pass.
