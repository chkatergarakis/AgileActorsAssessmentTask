# ADR-0010: JWT bearer authentication — stateless HS256, config-defined users, fail-fast
- Status: Accepted
- Date: 2026-12-12

## Context

The brief lists JWT bearer auth as *optional*, but we committed it to scope
(`BUSINESS_REQUIREMENTS.md` §3.4/§4 item 5, `CLAUDE.md`). Plans 01–05 shipped the three data
endpoints — `GET /api/aggregate/search`, `GET /api/aggregate/location`, `GET /api/stats` —
unauthenticated. Slice 6 (`plan-06-jwt-auth.md`) must put them behind `[Authorize]` and add the one
public endpoint, `POST /api/auth/token`, that issues a token in exchange for valid credentials.

The contract is fixed by `BUSINESS_REQUIREMENTS.md` §3.4: an HS256-signed JWT carrying at least a
`sub` (username) claim plus standard `iat`/`exp`; request `{ username, password }`; response
`{ accessToken, tokenType: "Bearer", expiresIn }`; `401` on bad credentials **without revealing
whether the username or the password was wrong**. Credentials are a fixed set of username/password
pairs defined in configuration — no database, no registration.

Several forces shape the decision:

1. **The "no silent config fallback" rule (`CLAUDE.md`) is explicit for auth here.** §3.4 says that if
   no users or no signing secret is configured the service must **fail fast at startup** rather than
   fall back to a default user. This is the one place where a missing secret is most tempting to
   paper over, and most dangerous to.
2. **The graded concern is thread-safety and correctness, not a user-management system.** This is an
   assessment with a fixed, config-defined user set. Effort spent on password hashing, refresh
   tokens, or revocation is effort not spent on the graded aggregation/stats/resilience work.
3. **Validation must be stateless and uniform.** §4 item 5 requires every request to be validated on
   signature + expiry with no stored token state — a natural fit for standard bearer middleware, so
   we should not hand-roll validation.
4. **`/` and `/health` must stay public.** They are minimal-API endpoints already outside the
   controllers (see the anticipating comment at `Program.cs:254`); the authorization policy must not
   capture them.

The decision: **how do we issue, validate, and configure the token, and where does the auth code
live?**

## Decision

**1. Standard ASP.NET Core bearer stack: `Microsoft.AspNetCore.Authentication.JwtBearer` for
validation, `System.IdentityModel.Tokens.Jwt` (`JwtSecurityTokenHandler`) for issuance.** HS256 with
a symmetric `SigningKey`. We do not hand-roll token parsing or signature checks — the framework
middleware validates issuer, audience, lifetime and signature on every request, statelessly. This
directly satisfies §4 item 5 ("validated on every request; no token state is stored").

**2. A feature slice `Features/Auth/` behind an `ITokenService` seam (ADR-0003, ADR-0005).**
`AuthController` ([`AllowAnonymous`] `POST /api/auth/token`) holds no crypto; it delegates to
`ITokenService`, which (a) authenticates a username/password against the configured user set and
(b) mints the JWT. The DTOs (`TokenRequest`, `TokenResponse`) are co-located in the feature folder
(ADR-0004). Keeping credential-checking and signing behind the seam makes both unit-testable without
spinning up the host.

**3. Config-defined users, bound and validated fail-fast via `JwtOptions` (ADR, no fallback).** A
`Jwt` section provides the non-secret `Issuer`, `Audience`, `AccessTokenLifetimeSeconds`; the
`SigningKey` and the `Users` list (`{ Username, Password }` pairs) are **secrets** supplied via
user-secrets / environment variables, never committed. `JwtOptions` is registered with
`ValidateDataAnnotations` + `ValidateOnStart`, so a missing/short signing key or an empty user list
**throws at startup** — never a default user (consistent with `CLAUDE.md`; no memory exception is
needed because no default is introduced).

**4. Credential check leaks nothing and is timing-safe.** `Authenticate` returns a single opaque
failure for both unknown-user and wrong-password, and compares the password with
`CryptographicOperations.FixedTimeEquals` so a timing side-channel cannot distinguish the two cases.
The `401` body carries a generic message only (§3.4).

**5. Tightened `ClockSkew`.** `TokenValidationParameters.ClockSkew` defaults to 5 minutes; we set it
small (~30s) so `exp` is meaningful and an "expired token → 401" test is deterministic rather than
passing only because of the default grace window.

**6. Middleware order.** `UseAuthentication()` then `UseAuthorization()`, placed after
`UseHttpsRedirection()`/routing and **before** `MapControllers()`. The request/response logging
middleware (ADR-0006) stays outermost so even a `401` is logged with its correlation id. `[Authorize]`
goes on the three data controllers; `/` and `/health`, being outside the controllers, stay anonymous
and are asserted so in tests.

## Alternatives

- **Hand-rolled token validation (manually parse/verify the JWT in a filter or middleware).**
  Rejected: re-implements well-trodden, security-sensitive code the framework already does correctly,
  and is easy to get subtly wrong (algorithm confusion, skew, audience). The standard middleware is
  the lower-risk choice and is what a reviewer expects.
- **Store a default/built-in user when none is configured.** Rejected outright — it is exactly the
  silent-fallback the project rule and §3.4 forbid; fail-fast at startup is mandatory.
- **Salted password hashing (e.g. PBKDF2/bcrypt) for the config users.** Deferred, not implemented: a
  real system would store a salted hash, but with a fixed, operator-supplied, secret-held user set for
  an assessment, plaintext-in-secrets compared with `FixedTimeEquals` is an accepted, documented scope
  limit. Building a hashing/provisioning pipeline adds surface area without exercising a graded
  requirement. (Flagged here so the choice is visible, not an oversight.)
- **Refresh tokens / revocation list / server-side sessions.** Rejected as out of scope: §4 item 5
  asks for stateless validation and stores no token state; refresh/revocation would reintroduce
  exactly the state the requirement excludes. Short-lived access tokens (configurable lifetime) are
  sufficient.
- **Asymmetric signing (RS256) with a key pair.** Rejected for now: HS256 with a shared secret is
  what the brief specifies (§3.4) and is simplest for a single service that both issues and validates
  its own tokens. RS256 earns its keep only when issuer and validator are separated — not the case
  here.
- **Default `ClockSkew` (5 min).** Rejected: it would make expiry fuzzy and the expired-token test
  non-deterministic (a just-expired token would still validate).

## Consequences

- The three data endpoints reject tokenless/invalid/expired requests with `401` and otherwise behave
  exactly as before; `POST /api/auth/token`, `/`, and `/health` stay public — satisfying rows 12 and
  completing the config fail-fast of row 13 for auth.
- Validation is stateless: no store, no session, nothing to keep thread-safe; a process restart needs
  no token recovery. This keeps the only graded concurrency surface the stats store (ADR-0007), not
  auth.
- **Existing integration tests that hit a now-protected endpoint must send a bearer.** We extend
  `TestWebApplicationFactory` to supply the `Jwt` secrets (so the host still boots) and a
  token-minting helper, and update those tests in this slice; at least one test asserts the tokenless
  `401`.
- `TokenService` is unit-testable without the host: assert `sub`/`iat`/`exp`/alg/issuer/audience on
  the decoded token, that both bad-credential cases return the same failure, and expiry via a short
  lifetime / injected `TimeProvider`.
- **Accepted scope limits, documented:** plaintext passwords in secrets (no hashing), no refresh/
  revocation, HS256 symmetric key. Each is a deliberate fit-for-assessment choice; a production
  hardening pass (hashing, RS256, refresh) would supersede this ADR rather than edit it.
- Adding a second auth scheme or role/scope-based authorization later builds on this seam (policies
  on `AddAuthorization`, claims minted in `TokenService`) without touching the providers or the
  aggregation pipeline.
