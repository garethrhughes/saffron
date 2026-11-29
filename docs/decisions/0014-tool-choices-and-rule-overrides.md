# 0014 — Tool choices and overrides of the shared rules

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001); "Yes" to log retention of
14 daily files and "Delete them" for the empty npm files (D-11). Keeping the privacy guard as a
Node script: confirmed by Gareth Hughes, 2026-11-30 ("Confirming the above").
**Amends / Supersedes:** settles the `AGENTS.md` line "tool choices ... are defaults until the
architect's plan picks them". Overrides the rules listed below for this project.
**Privacy:** screening all No · **Risks:** none raised
**Proposal:** [0001 §12](../proposals/0001-architecture-plan.md#12-cross-cutting),
[§13](../proposals/0001-architecture-plan.md#13-stale-instructions)

## Context

The shared skillset under `.claude/` assumes a web server and a browser UI. It is an upstream
copy and is not edited here, so each place it does not fit a local desktop app needs an override
this project owns. FluentAssertions, the overlay's default, now needs a paid licence for
commercial use, which the developer rules do not allow.

## Options Considered

- **A — Record overrides here and summarise them in `AGENTS.md`.**
- **B — Edit the files under `.claude/`.** The next skillset update would overwrite them.

## Decision

> Tools: Serilog behind `ILogger<T>`, xUnit, NSubstitute, and **Shouldly** in place of
> FluentAssertions. The privacy guard stays the skillset's Node script, run as
> `node --test scripts/__tests__/privacy-screening.test.mjs`; the repository has no
> `package.json`.
>
> Overrides:
>
> | Rule | Says | Here |
> |---|---|---|
> | `rules/dotnet.md` Testing | FluentAssertions | Shouldly |
> | `rules/dotnet.md` Testing | `WebApplicationFactory`, Testcontainers | The engine against a real SQLite file and a fake provider |
> | `rules/dotnet.md` Logging; `RULES.md` Logging | `UseSerilog()` from `appsettings.json`; a request correlation ID | Configured in code; correlation is `threadId`, `runId`, `stepExecutionId`; 14 daily files |
> | `rules/dotnet.md` Configuration | Per-environment `appsettings`, user-secrets, cloud secret managers | Embedded defaults bound to validated options; user settings in the store; secrets per [0007](0007-secrets-keychain-store.md) |
> | `rules/dotnet.md` Backend | Every migration has Up and Down | Numbered SQL scripts; a copy of the database before each migration is the rollback |
> | `RULES.md` External HTTP | 5 s default timeout | Holds for ordinary calls; a model stream has a connect and an idle timeout instead |
> | `developer.md`, `reviewer.md` | No snapshot tests for UI | Visual regression against the frames is required evidence ([0015](0015-design-fidelity.md)) |
> | `design.md` Phase 5 | Playwright at 375, 768, 1440 px; 320 px reflow | The 1440x900 design size and the minimum window size; semantics and keyboard checked through MAUI |
> | `developer.md` | `npm audit`, `.env.example`, API docs | `dotnet list package --vulnerable`; neither of the others exists |

## Rationale

The rules' intent is kept (tests that can fail, structured logs with a correlation id, bounded
network calls, reversible schema changes); only the mechanism changes where there is no server
or browser.

## Consequences

- **Positive:** agents working from the shared rules have one place that says what differs.
- **Negative / trade-offs:** CI installs Node for one job. The overrides must be re-read when
  the skillset is updated.
- **Risks:** a skillset update could add a rule that needs a new override.

## Related Decisions

- [0001](0001-switch-skillset-to-dotnet.md), [0005](0005-app-data-sqlite-and-saffron-files.md),
  [0015](0015-design-fidelity.md)
