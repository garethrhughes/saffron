# 0061 — Slice 4c's decisions: the strip, the Stages view, opening a file and the shipped Feature cycle

**Date:** 2026-12-14
**Status:** Accepted on record ([ADR 0042](0042-what-comes-to-the-owner.md)). Each point follows the approved plan
(proposal 0001 §11, §16), [ADR 0051](0051-slice-4-in-three-parts.md), [ADR 0052](0052-review-before-commit-and-shipped-defaults.md)
or the `RunView` and `Main` frames. None of them sends data off the machine, adds a security exception or changes a settled
decision. Asked for by Gareth Hughes, 2026-12-14: "Start 4c".
**Feature:** [0018](../features/0018-slice-4c-strip-stages-feature-cycle.md)
**Privacy:** screening all No (feature 0018).

## Context

4a and 4b run every v1 block but `publish` and `call`, and the event log already holds what a Stages view needs:
`step_started` (`Step`, `Path`, `Round`, `Begins`, `Given`), `step_finished`, the returned output, `condition`, `skipped`,
`handoff`, `report_written`. What 4c adds is mostly reading: the workflow strip in the thread header, a read-only Stages
view, a way to open a path a step returned, and a shipped "Feature cycle". Its exit is slice 4's: Feature cycle runs on a
project folder from brief to "ready to commit".

## Decision

1. **The Stages view is a projection of the event log**, built in Core (`StagesProjection`), never stored. One row per
   step execution (agent, gate, run, report), plus a `skipped` row per skip; a section per loop round and per `if`. It is
   rebuilt from the log on open and updated from the same batched deltas the transcript uses. No new event kind.
2. **"What it was given" is rebuilt, not stored** (as ADR 0055 left it): the step's `with:` from the thread's copy,
   each reference resolved against the outputs that existed when that execution's `step_started` was written. Rebuilt with
   the 4a composer, so it is the same text. `thread.diff` is not rebuilt (the tree has moved on): the row says the step was
   given the thread's diff, with its size from `Given`. Nothing new is written to the log.
3. **The strip is drawn from the copy and the cursor**: one pill per agent, gate and run step in file order (`if` and
   `loop` contribute their inner steps; a report is not a pill). A pill's mark is its latest execution's (done, working,
   waiting on you, failed, skipped, not yet). Beside it, the innermost loop the cursor is in, as "<agents> loop until
   <condition as written>", and "round n of m" at the right (4b's header round moves here). One-agent threads have no strip.
4. **Stages is reached** from a pill (it opens at that step's latest execution), from the ⋯ menu ("Stages") and with a
   key. Its header shows Conversation | Stages and Open report (RunView), Open report only once a `report_written` exists.
   "Run again from here" is not drawn (slice 8).
5. **A returned path opens in Saffron, read-only.** A file named by a `path`/`paths` field (the returned block, the
   sign-off card's shown fields, a Stages field) opens in a read-only file view drawn in the window: Markdown drawn as the
   Agents screen draws it, any other text as text. It is never handed to the OS to open, so nothing an agent wrote can
   run. Engine-side: the path must resolve, after links, to a regular file inside the thread's working folder or the
   project's `.saffron/reports/`; 2 MiB at most; not valid UTF-8 says so. The UI asks the engine for the text; it never
   reads the file. This closes ADR 0058 point 12.
6. **Saffron ships "Feature cycle"** in its own read-only root, beside Build with review: the owner's `feature.yml`
   shape without the design loop (`call: design-direction` waits for `call`, ADR 0051), and four more basic agents,
   `feature-intake`, `architect`, `infosec` and `decision-log`, with the interfaces of proposal 0001 §14's role table. The
   shipped agents carry no skill (the owner's `engineering-rules` is his own); each is told to read the project's
   `AGENTS.md` or `README.md`. Like the other shipped files, a project or home file of the same name takes their place.
7. **The workflow needs `project.commands.check`.** Without it in the project's `.saffron/commands.yml` the
   workflow is listed with 4b's problem on the run step's line (the reason names `check`) and cannot be chosen; Feature
   cycle's description says it needs one. No new refusal.
8. **Slice 4's exit is a live scenario**, S4c-1 in `check-live.sh`: Feature cycle on a scratch git project with a
   `check` command, answered by hand at each gate, to the Done row "ready to commit". Run by the owner with a real token.

Placeholders until the designer answers: DQ-188 to DQ-195 (feature 0018, Open Questions).

## Consequences

- **Positive:** a run can be followed and inspected without reading the transcript; the exit scenario runs the plan's
  pay-back point; ADR 0058 point 12 is closed with no way for agent output to launch anything.
- **Negative / trade-offs:** "What it was given" cannot show the diff a step saw. Shipped agents are basic and will drift
  from the owner's own (R-008); his home copies take their place on his machine.
- **Risks:** the file view reads agent-chosen paths: confined to two roots after resolving links, size-capped, read-only
  (feature 0018 Risks). No new risk-register entry.

## Related Decisions

[0010](0010-workflow-format-v1.md), [0011](0011-thread-model.md), [0051](0051-slice-4-in-three-parts.md),
[0052](0052-review-before-commit-and-shipped-defaults.md), [0055](0055-slice-4as-decisions.md),
[0058](0058-slice-4bs-decisions.md).
