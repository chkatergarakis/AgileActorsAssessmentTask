# ADR-0002: Single ASP.NET Core project, not a multi-project split
- Status: Accepted
- Date: 2026-12-11

## Context

A common way to structure a .NET service is to split it into several projects
(e.g. `*.Domain`, `*.Application`, `*.Infrastructure`, `*.Api`) so that compile-time
references enforce the dependency direction. The alternative is a single Web API project
whose internal boundaries are expressed as folders/namespaces. We need to pick one before
scaffolding, because it shapes the solution and every `using`.

## Decision

Ship a **single** ASP.NET Core Web API project, `ApiAggregator.Api`, with one companion
test project, `ApiAggregator.Api.Tests`. Internal separation is expressed with folders and
namespaces (see ADR-0003), not with multiple compiled projects.

## Alternatives

- **Multi-project clean/onion architecture.** Rejected for this assessment: the extra
  projects add solution and reference ceremony out of proportion to the problem size (4
  providers, 4 endpoints, in-memory stores). The layering benefit is largely achievable
  with disciplined folders, and the code stays easier for a reviewer to open and run.
- **Single project, flat (no folders).** Rejected: loses all structure the brief grades
  under "code structure, readability, maintainability".

## Consequences

- Fast to clone, build, and run; one `csproj` for the app.
- Dependency direction is a **convention**, not compiler-enforced — we keep it honest via
  folder boundaries (ADR-0003) and review, not project references.
- If the service outgrew the assessment, the folders map cleanly onto future projects, so
  extracting `Infrastructure`/`Domain` later is mechanical.
