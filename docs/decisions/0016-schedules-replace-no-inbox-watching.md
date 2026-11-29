# 0016 — Schedules replace "no inbox watching"; the handoff's newer decisions are settled

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes. The handoff (`docs/design/README.md`, "Changed on 2026-11-30")
records these as his changes; "Approved" (proposal 0001, 2026-11-30), which carries them.
**Amends / Supersedes:** supersedes "No inbox watching" in the settled `AGENTS.md` line on
connections. Adds settled lines the handoff had and `AGENTS.md` lacked.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** none raised
**Proposal:** [0001 §13](../proposals/0001-architecture-plan.md#13-stale-instructions),
[§16](../proposals/0001-architecture-plan.md#16-build-order)

## Context

`AGENTS.md` was written before the handoff's update of 2026-11-30 and still said "No inbox
watching". The handoff adds schedules, declared agent output, workflow blocks and a
stage-by-stage run view under "Decisions already made".

## Options Considered

- **A — Bring `AGENTS.md` into line with the handoff.**
- **B — Leave two sources that disagree.**

## Decision

> A workflow can run on a local cron schedule, on this computer only, while Saffron is running.
> There is no cloud service and no always-on watcher; an inbox scan is a scheduled workflow.
> An unattended run keeps every stop: anything that would send, post, commit or delete parks at
> `needs_you`. Also settled: an agent declares the JSON it returns and the UI and conditions
> read only that; a run is visible stage by stage. Schedules are built at slice 11.

## Rationale

These are the owner's own changes; this record only removes the contradiction.

## Consequences

- **Positive:** one statement of scope.
- **Negative / trade-offs:** tray icon and start at login are needed and have no MAUI API.
- **Risks:** the missed-run policy and where Schedules sits in the navigation are still the
  designer's proposals, not confirmed.

## Related Decisions

- [0005](0005-app-data-sqlite-and-saffron-files.md), [0010](0010-workflow-format-v1.md),
  [0012](0012-git-snapshots-and-publish.md)
