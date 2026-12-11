# ADR-0001: Documentation approach (architecture.md + ADRs + plan docs)
- Status: Accepted
- Date: 2026-12-11

## Context

The graded deliverable is the running service (code + unit tests + root `README.md`), but
during development we also want (a) a durable record of *why* each technical decision was
made, understandable by a third reader, and (b) a per-task plan before each build slice so
the work — which creates many files at once — is not undocumented. The immutable brief and
`BUSINESS_REQUIREMENTS.md` already cover *what* to build; neither captures rationale or the
build sequence.

## Decision

Use three design docs with distinct, non-overlapping roles:

- **`docs/design/architecture.md`** — the living map: solution/folder structure, provider
  table, and the requirement→implementation→test traceability matrix.
- **`docs/design/adr/NNNN-*.md`** — one ADR per significant decision: context, decision,
  alternatives, consequences. Durable; superseded rather than edited away.
- **`docs/design/plan-NN-*.md`** — one plan per build slice: goal, files to create, test
  plan, acceptance criteria, traceability rows closed.

ADRs and plan docs are **tracked in Git** (previously plan docs were git-ignored; that is
reversed here). The root `README.md` remains the reviewer-facing documentation and gets the
primary polish.

## Alternatives

- **One growing design document.** Rejected: mixes stable rationale with volatile task
  plans; hard to see what was decided vs. what is merely current.
- **No rationale docs, code comments only.** Rejected: comments explain local *how*, not the
  cross-cutting *why* or the alternatives rejected — exactly the "third reader" gap.
- **Keep plan docs local-only/git-ignored (prior stance).** Rejected: we decided to publish
  the design reasoning with the repo.

## Consequences

- Clear home for every kind of documentation; low chance of duplication.
- Small ongoing cost: an ADR per real decision and a plan doc per slice.
- `.gitignore` and `CLAUDE.md` updated so plan docs + ADRs are tracked; the heavier
  `project-design.md` / `project-functions.md` apparatus stays on hold.
