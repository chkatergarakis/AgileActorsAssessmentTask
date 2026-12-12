# ADR-0004: Separate public DTOs, domain models, and provider wire models
- Status: Accepted
- Date: 2026-12-11
- Note (2026-12-13): the shared domain-models folder was renamed `Models/` → `Domain/`
  (cosmetic — the three-way separation decided here is unchanged).

## Context

An initial structure lumped every type into a single `Models/` folder. But this service has
**three distinct kinds** of data type, each with a different audience and lifecycle, and
conflating them leaks external quirks into our core and our public contract:

1. **Public contract DTOs** — what callers send and receive (`SearchRequest`,
   search envelope, `LocationResponse`, stats response, token request/response). Their shape
   is our API's promise.
2. **Internal domain models** — `NormalizedItem`, enums, aggregation results. The common
   shape every provider normalises onto; used across features.
3. **Provider wire models** — the JSON shapes we deserialize from each external API (a
   GitHub repo, a NewsAPI article, a Spotify track). These mirror a third party's contract,
   which we do not control.

## Decision

Keep the three kinds physically separate:

- **Public contract DTOs** live in their **feature folder** (`Features/Search/`, etc.),
  co-located with the controller that serves them — consistent with ADR-0003.
- **Internal domain models** live in `Domain/` and are shared.
- **Provider wire models** live **beside each provider** (`Providers/<Provider>/…`) and are
  `internal` to that provider — never referenced outside it.

Mapping happens at two boundaries: each provider maps *its wire model → `NormalizedItem`*
(domain); each feature maps *domain → its response DTO*. No wire model is ever serialized to
a client, and no public DTO is ever used as an external request body.

## Alternatives

- **One `Models/` bag for everything.** Rejected: a change to a third party's JSON would
  ripple into our public contract; domain logic would depend on external field names.
- **Shared `Contracts/` folder for all public DTOs (layer-based).** Rejected only because it
  conflicts with the feature-folder choice (ADR-0003); the separation principle is the same.

## Consequences

- External API changes are contained at a provider's mapping step; our domain and public
  contract are insulated.
- Slightly more mapping code (wire→domain, domain→response) — an accepted cost that keeps
  boundaries explicit and the normalisation logic unit-testable per provider.
