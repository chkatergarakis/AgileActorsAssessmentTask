# Issues & Pending Items

Pending items on top (most critical first); completed items below.

## Pending

_None._

## Completed

### Documentation alignment review (2026-12-11)

Verified `CLAUDE.md` and `docs/design/BUSINESS_REQUIREMENTS.md` against the
authoritative brief `docs/reference/API_Aggregator_Assignment_II.docx`. All
mandatory requirements and both optional features were covered with no contradictions.
The following gaps/inconsistencies were found and fixed:

- **Brief immutability not stated.** Neither derived doc said the evaluator's brief
  must not be modified. Added an explicit "Source of truth" section to `CLAUDE.md` and
  immutability notes to both docs.
- **Brief only available as binary `.docx`.** Created
  `docs/reference/API_Aggregator_Assignment_II.md` — a verbatim, immutable markdown
  transcript of the `.docx` — and pointed `CLAUDE.md` and `BUSINESS_REQUIREMENTS.md`
  at it. Added a quick requirements checklist to `CLAUDE.md`.
- **JWT framing inconsistent.** `BUSINESS_REQUIREMENTS.md` committed JWT to scope, but
  `CLAUDE.md` still treated it as conditional ("if JWT is implemented"). Updated
  `CLAUDE.md` to state JWT is committed scope.
- **GitHub provider missing from `CLAUDE.md`.** The config list omitted GitHub. Added
  GitHub as a named provider plus its optional personal-access token.
- **Loose cross-reference in `BUSINESS_REQUIREMENTS.md`.** `§4.5` pointed at a
  non-existent subsection; changed to `§4 item 5`.

Non-issue noted (no change): the brief mentions "a single API interface" while
`BUSINESS_REQUIREMENTS.md` exposes two aggregation endpoints — a deliberate, documented
product expansion that exceeds the requirement, not a conflict.
