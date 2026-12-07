# 0052 — Changes pass a named reviewer before Saffron commits them; Saffron ships a developer, a reviewer and a workflow

**Date:** 2026-12-07
**Status:** Accepted. Gareth Hughes, 2026-12-07, on [proposal 0003](../proposals/0003-review-before-commit.md): P-1 "Yes";
P-2 "Own settings is fine for now"; P-3 "Lets ship a default basic code reviewer and developer agents for defaults and
with a default workflow".
**Amends:** [0012](0012-git-snapshots-and-publish.md) (a commit needs a passing review when a rule is set, as well as the
user's approval) and [0005](0005-app-data-sqlite-and-saffron-files.md) (a third, read-only definitions root shipped
with the app).
**Privacy:** screening all No (proposal 0003).

## Context

Slice 3 was built under a rule that every part is reviewed, and five of its seven parts failed the review it got
afterwards ([review 0001](../reviews/0001-slice-3-code-review.md)). The rule was kept by a model, which skipped it.

## Decision

- A project has a **review rule** in the user's own settings: agents, and the condition each must pass. The Commit
  panel and a `publish` block commit only a tree a passing review saw; a later change voids it.
- "Commit without review" is offered, asks, and is recorded in the thread.
- A repository's `.saffron/` may suggest a rule; it binds only when the user accepts it, and can only add a reviewer.
- Saffron ships a basic `developer`, a basic code `reviewer` and a "Build with review" workflow, in a read-only root
  below the project and home roots. A new project's rule names the shipped `reviewer`.
- Accepted on record: a review covers the exact tree it saw; a reviewer runs in a fresh session; a reviewer step on
  the same tree inside a workflow counts.

## Consequences

- Slice 4b adds the shipped root and the steps-ran summary; the example workflow runs once `loop`, `if` and `run` do.
  Slice 5 adds the rule with the Commit panel and `publish`.
- The shipped agents are versioned with the app, and copied into a thread when it starts like any agent.
- Saffron's commits only: a commit made in the user's own terminal or another tool is not checked.
- Open for the designer: the Commit panel's "Not reviewed" state, "Run reviewer", the findings there, the steps
  summary, and how Saffron's own root is shown in the agent lists.
