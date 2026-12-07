# 0051 — Slice 4 is built in three parts

**Date:** 2026-12-07
**Status:** Accepted. Gareth Hughes, 2026-12-07: "Next slice", after slice 3e; asked whether four parts were needed, and
on three (the loop, if, gate, run and report blocks together) said "Proceed".
**Amends:** the slice 4 row of [proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order).
**Privacy:** screening all No (build order only; each part screens its own feature document).

## Context

Slice 4 is the workflow engine. It includes the YAML format v1 ([ADR 0010](0010-workflow-format-v1.md)), the agent,
loop, if, gate, run and report blocks, the thread's copy, handoffs, rounds and the rounds-exhausted card, the workflow
strip, a first Stages view, and the "Feature cycle" template. Its exit is the plan's pay-back point: **Saffron runs
`create-feature` on a project folder, from brief to "ready to commit".** That is too much for one review.

## Decision

Slice 4 is built in three parts, in this order. Each part ends in something that runs.

| Part | Scope | Runs at the end |
|---|---|---|
| **4a Workflow files and agent steps** | The workflow file and its parser, covering every v1 block and the condition tree. Workflows listed in the composer's chip. The thread's copy of its workflow and every agent and skill the workflow names. The runner for agent steps: `id`, `with:`, `context:`, a session per step, handoffs, and the cursor kept across a restart. Retry, pause and stop inside a workflow. A workflow that uses a block this build does not run yet is listed but cannot be chosen | A two-agent workflow written by hand runs top to bottom in a thread. The second agent is given the first agent's returned field ([feature 0013](../features/0013-slice-4a-workflow-files-and-agent-steps.md)) |
| **4b The other blocks** | Conditions evaluated against the latest returned JSON. `if` with the branch taken, and `skipped` for the steps it passes over. `loop` with `until`, `max_rounds` and `on_exhausted: ask \| fail \| continue`, and the `condition` event. The rounds-exhausted card (`WsRounds`): One more round, Accept as it is, Stop; Take over waits for the terminal in slice 7. The `gate` block and its card (DQ-10: Approve, Request changes, Stop) as `needs_you` with reason `gate`. The `run` block through Saffron's sandbox, returning `{ exit_code, summary, output }`. `thread.diff` in `with:`. The `report` block, written to `.saffron/reports/` | A developer and reviewer loop runs until the reviewer passes or asks when rounds run out; a gate loops on Request changes; a test command's exit code decides an `if`; a report is written |
| **4c The strip, the Stages view and Feature cycle** | The workflow strip in the thread header. A first Stages view drawn from the event log (`RunView`, read-only: no "Run again from here" until slice 8). The "Feature cycle" template and its `feature-intake` agent. The slice's live check | **Slice 4's exit:** Feature cycle runs on a project folder from brief to "ready to commit" |

`publish` and `call` are parsed from 4a so that a file with them gives a clear problem. `publish` runs in slice 5.
`call` comes when the first template needs it. Feature cycle leaves out the design-direction call until then.

## Consequences

- 4a carries the riskiest change: one thread running several agents, each with its own session. The blocks in 4b are
  engine code over that, and can be tested against the fake provider.
- Three parts, not four: the loop and if blocks and the gate, run and report blocks are all new block kinds for the same
  runner, and review well together. Each part gets its own infosec review.
- Until 4c, a workflow is written by hand as YAML. The diagram editor stays in slice 8.
