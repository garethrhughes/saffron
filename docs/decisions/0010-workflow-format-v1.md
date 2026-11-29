# 0010 — Workflow format v1: gate, run, publish and call blocks, step ids and inputs

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Approved" (proposal 0001). On `publish` (D-5): "Yes"
to "a `publish` block that always asks may commit, push and open a PR".
**Amends / Supersedes:** settles the proposed item "The workflow definition format shown on the
Workflows frame". Extends the handoff's four block kinds.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-008
**Proposal:** [0001 §11](../proposals/0001-architecture-plan.md#11-workflows-and-running-create-feature)

## Context

The handoff draws agent steps, loops, ifs and a report, with conditions over the JSON a step
returns. Checked against the `create-feature` cycle, eighteen gaps were found (G1 to G18 in the
proposal): no human sign-off block, no command step, no way to say what a step is given, no
publish step, no sub-workflow.

## Options Considered

- **A — Extend the drawn format;** everything on the Workflows frame stays valid.
- **B — Keep the four blocks** and run `create-feature` partly by hand.
- **C — A general expression or scripting language.** Evaluates text as code.

## Decision

> A workflow is a YAML file. Blocks: `agent`, `loop`, `if`, `report` as drawn, plus `gate` (a
> human step that returns a decision and feedback), `run` (a command run by the app), `publish`
> (commit, push, pull request; always asks) and `call` (another workflow). Steps may carry an
> `id`; `with:` names what a step is given; `context:` is `fresh` or `continue`. Conditions are
> `id.field` compared with a literal (`==`, `!=`, `in`, `>`, `<`, `>=`, `<=`, `is skipped`),
> joined by all or any, parsed to a tree and never evaluated as code. A reference means the
> latest execution of that step. Agent files gain a `path` field type and `allow:` rules; a tool
> an agent was not given is denied, not asked. There are no parallel blocks and no `auto`
> publish.

## Rationale

These are the smallest additions that let `create-feature` run from brief to pull request, and
each new block returns JSON like an agent step, so conditions and the Stages view stay uniform.

## Consequences

- **Positive:** Saffron can run its own development cycle; the format stays readable in a diff.
- **Negative / trade-offs:** the designer has not drawn `gate`, `run`, `publish` or `call`
  (design gap DQ-10). The example in the proposal has not been through a parser.
- **Risks:** imported agents are copies and drift from their source between imports (R-008).

## Related Decisions

- [0011](0011-thread-model.md), [0012](0012-git-snapshots-and-publish.md),
  [0005](0005-app-data-sqlite-and-saffron-files.md)
