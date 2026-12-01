# 0011 — Thread model: states, `needs_you` reasons, event kinds, running cap, the thread's copy

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001). Pause mapping to
`stopped` with reason `paused` is the architect's choice, confirmed by Gareth Hughes, 2026-11-30 ("Confirming the above") (design gap
DQ-4).
**Amends / Supersedes:** settles three proposed items in `AGENTS.md`: the cap with a Queued
state, the thread's copy of its workflow, and the states and event kinds on the reference frame.
**Amended by:** [0021](0021-slice-2a-tool-calls-failure-and-retry.md) ("durable before it runs"
deferred to slice 2b; the Failed card and Retry; pending review);
[0025](0025-slice-2b-permissions-and-approval.md) ("durable before it runs" restored for every
hub-decided call; `request` and `decision` payloads; `needs_you` for approval; pending review);
[0027](0027-projects-and-worktrees.md) (where a thread runs, a `workspace` event kind, deletion
that asks about a worktree; pending review);
[0032](0032-how-a-snapshot-is-made-and-when.md) (a turn waits for a snapshot before it starts; a
snapshot's failure never changes a turn; `ChangesNotRecorded`) and
[0034](0034-the-snapshot-record-and-retention.md) (the `snapshot` event's payload and failed
outcome; not an item); both pending review
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** none raised
**Proposal:** [0001 §11](../proposals/0001-architecture-plan.md#11-workflows-and-running-create-feature),
[§7](../proposals/0001-architecture-plan.md#7-app-data)

## Context

`WsStates.dc.html` proposes seven thread states, what a thread stores and five event kinds. The
Stages view needs a row per step execution, the branch taken and the condition's value, which
those five kinds cannot supply. Editing an agent mid-run must not change a running thread.

## Options Considered

- **A — Accept the frame and add what the Stages view and the new blocks need.**
- **B — Accept the frame as drawn.** The Stages view would have to infer steps from messages.

## Decision

> States: `draft`, `queued`, `working`, `needs_you`, `failed`, `done`, `stopped`, as drawn.
> `needs_you` carries a reason: `approval`, `gate`, `question`, `rounds_exhausted`, `held_send`,
> `held_publish`. The event log is append-only; kinds are the five drawn (`message`,
> `tool_call`/`result`, `handoff`, `request`/`decision`, `error`) plus `step_started`,
> `step_finished`, `condition`, `skipped`, `snapshot`, `usage`, `state_changed`,
> `report_written`. A cap on working threads (default 2, a setting) queues the rest oldest
> first; `needs_you` frees its slot and an answered thread resumes at once. A thread copies its
> workflow, and the agents and skills that workflow uses, when it starts. A tool call is durable
> before it runs, so a retry never repeats a finished one.

## Rationale

Status is read from events and returned JSON, never from prose, so every fact the UI shows needs
an event that states it.

## Consequences

- **Positive:** the Stages view, retry and the audit trail come from one log.
- **Negative / trade-offs:** more event kinds to version. Text deltas are not events; at most
  250 ms of streamed text can be lost on a crash.
- **Risks:** none beyond the stores in [0005](0005-app-data-sqlite-and-saffron-files.md).

## Related Decisions

- [0005](0005-app-data-sqlite-and-saffron-files.md), [0010](0010-workflow-format-v1.md),
  [0012](0012-git-snapshots-and-publish.md)
