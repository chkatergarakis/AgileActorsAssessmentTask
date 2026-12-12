# Architecture Decision Records (ADRs)

This folder records **why** we made each significant technical decision, so a reader who
never attended the design discussions can understand the reasoning, the alternatives we
weighed, and the consequences we accepted.

## What gets an ADR

Create an ADR whenever a decision would make a reasonable third reader ask *"why did they
do it this way?"* — structural choices, cross-cutting patterns, trade-offs between
alternatives. Small, obvious, or easily-reversed choices do **not** need one.

Roles of the three design docs (see also `../architecture.md`):

| Doc | Question it answers | Lifetime |
|-----|---------------------|----------|
| `architecture.md`     | *What* is the shape + the requirement→test traceability map | living |
| `adr/NNNN-*.md`       | *Why* we made a given decision                               | durable; superseded, not deleted |
| `../plan-NN-*.md`     | *What next* — the plan for one build slice                   | per slice |

## Format

Each ADR is a short file `NNNN-kebab-title.md` with:

```
# ADR-NNNN: <title>
- Status: Proposed | Accepted | Superseded by ADR-XXXX
- Date: YYYY-MM-DD

## Context        — the forces at play, what we're deciding and why now
## Decision       — what we chose, stated plainly
## Alternatives   — what else we considered and why we rejected it
## Consequences   — what this makes easy, what it costs, what to watch
```

A decision is never silently changed: to reverse one, add a new ADR that supersedes the
old, and mark the old one `Superseded by ADR-XXXX`.

## Index

| ADR | Title | Status |
|-----|-------|--------|
| [0001](0001-documentation-approach.md) | Documentation approach (architecture.md + ADRs + plan docs) | Accepted |
| [0002](0002-single-project.md) | Single ASP.NET Core project, not a multi-project split | Accepted |
| [0003](0003-feature-folder-organization.md) | Organise source by feature; providers & infrastructure shared | Accepted |
| [0004](0004-dto-domain-separation.md) | Separate public DTOs, domain models, and provider wire models | Accepted |
| [0005](0005-interface-seams.md) | Interface at infrastructure seams; concrete in the core | Accepted |
| [0006](0006-logging-strategy.md) | Logging strategy — Serilog, three concerns, configurable body capture | Accepted |
| [0007](0007-provider-execution-pipeline.md) | Provider execution pipeline — decorator over `ISourceProvider`; two-layer resilience | Accepted |
| [0008](0008-spotify-token-caching.md) | Spotify access-token caching — provider-local singleton, not the shared cache | Accepted |
| [0009](0009-location-endpoint-seam.md) | Location endpoint — sibling `ILocationProvider` seam, mirrored pipeline decorator | Accepted |
| [0010](0010-jwt-authentication.md) | JWT bearer authentication — stateless HS256, config-defined users, fail-fast | Accepted |
| [0011](0011-rolling-window-stats-anomaly-monitor.md) | Rolling-window stats + anomaly monitor — per-minute buckets, lock-free, logging-only | Accepted |
