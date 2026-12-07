# 0003 — Changes pass a named reviewer before Saffron commits them

**Date:** 2026-12-07
**Status:** Accepted (Gareth Hughes, 2026-12-07): P-1 "Yes"; P-2 "Own settings is fine for now"; P-3 "Lets ship a
default basic code reviewer and developer agents for defaults and with a default workflow". Recorded as
[ADR 0052](../decisions/0052-review-before-commit-and-shipped-defaults.md). Asked for by Gareth Hughes, 2026-12-07: "is it possible to say changes have to be checked by X
agent before being committed? So a reviewer has to check to pass it?"
**Author:** Claude (Opus 5.5), from [review 0001](../reviews/0001-slice-3-code-review.md)
**Related ADRs:** [0010](../decisions/0010-workflow-format-v1.md) (workflow blocks),
[0011](../decisions/0011-thread-model.md) (thread states), [0012](../decisions/0012-git-snapshots-and-publish.md)
(snapshots; commits only from the Commit panel or a `publish` block), [0030](../decisions/0030-git-guard-refuses-commit-and-publish.md)
(agents cannot commit)

## Problem Statement

Saffron's own build had a rule that every part goes developer, then reviewer, then infosec. Slice 3 went through
infosec only. Five of its seven parts failed the code review it got afterwards ([review 0001](../reviews/0001-slice-3-code-review.md)).
Three things let that happen:

1. **The order was kept by a model, not by a program.** The orchestrating session chose each step and skipped the
   reviewer, mostly for quick fixes and side streams that were never "a part". The rule was text, and nothing noticed a
   missing step.
2. **Claims were not checked.** Every reviewer found feature docs citing tests that do not exist, and status lines
   saying work was owed or done when it was not.
3. **What ran was not visible.** "Infosec passed" was read as "reviewed". Nothing showed at a glance that the
   reviewer had never run.

Saffron's plan already closes most of point 1 inside a workflow: the engine runs the steps in the file's order, the
cursor survives a restart, a thread keeps its own copy of the workflow, and a reviewer's verdict is a declared field a
condition reads. But a plain one-agent thread changes files with no review at all. A workflow that has no reviewer, or
whose `if` skips it, does the same. And a workflow cannot see changes made outside it.

## Proposed Solution

### A. A review rule, checked at commit

A project can have a **review rule**. It names one or more agents and, for each, the condition that counts as a pass,
for example `reviewer.verdict in ["pass", "pass_with_comments"]`. Every agent named must pass.

Saffron commits only in two places: the Commit panel and a `publish` block ([0012](../decisions/0012-git-snapshots-and-publish.md)).
Agents cannot commit ([0030](../decisions/0030-git-guard-refuses-commit-and-publish.md)). So the rule is checked in
exactly those two places, and nowhere else is needed:

- **What a review covers.** A review is tied to the exact changes it saw: the tree of the snapshot it was given. Any
  change after it, by an agent or by hand, voids it. Commit compares the tree it is about to commit with the reviewed
  one. A review of an earlier state never passes a later one.
- **When there is no passing review**, Commit is not offered. In its place the panel says "Not reviewed" and offers
  "Run reviewer". That runs each agent the rule names on the changes, in a fresh session of its own (never the
  session that made the changes, so it is not anchored on that agent's account). It gets the diff, the thread's task,
  and, in a workflow, the fields earlier steps returned.
- **When a reviewer does not pass**, its findings are shown and Commit stays closed. The thread goes back to the
  user, or, in a workflow, to the loop that sends the findings to the developer step.
- **Inside a workflow**, a reviewer step that ran on the same tree counts. The workflow does not have to run it twice.
- **What it cannot do.** It governs Saffron's commits only. The user can still commit from their own terminal or
  another tool, and Saffron does not try to stop that.

Where the rule lives matters. A rule in the repository's `.saffron/` could name the repository's own "reviewer", which
the repository controls. So the rule that binds is in the user's own settings for the project. A repository's
`.saffron/` may suggest a rule; Saffron shows it and the user accepts it. A suggestion can only add a reviewer, never
remove one.

### B. Claims are checked by a command, not taken on trust

A developer agent declares, in its returned fields, which test covers each acceptance criterion. The workflow then
has a `run` step that checks it: every named test exists and passes. The reviewer only starts after that check. The
command is the project's own, since Saffron does not know each test framework.

Nothing new is needed in the format: declared output and the `run` block do this already. Saffron ships it as an
example workflow, "Build with review" (developer, check, reviewer, a loop back on a fail, then publish), so the
pattern is there to copy.

### C. Which steps ran, at a glance

The Commit panel and the `publish` block show, before anything is committed, the steps that ran on these exact
changes and their outcomes. For example: developer ✓, checks ✓, reviewer — (not run), infosec ✓. A rule's missing
reviewer is the first line. The data is already in the event log; this is a summary of it.

### D. Shipped defaults (P-3)

Saffron ships a basic `developer` agent, a basic code `reviewer` agent, and a default workflow, "Build with review"
(section B; it is the plan's "Feature cycle" template in its first form). They are a third, read-only root,
**Saffron's own**, below the project's and the home folder's: a project or home agent of the same name wins, as
today. To change one, the user duplicates it into their own folder. A shipped agent is listed with its root, like any
other.

A new project's review rule names the shipped `reviewer` (section A). With P-1, "Commit without review" is always
there, so the default never locks a project. The user can turn the rule off or point it at another agent in the
project's settings.

The shipped files are versioned with the app. A thread copies them when it starts, as it copies any agent, so an
update never changes a running thread.

### When each part is built

| Part | Needs | Slice |
|---|---|---|
| C, the steps summary | step events (4a) | 4b, with `gate` |
| B, the example workflow | `loop`, `if` (4b), `run` (4b) | 4b |
| A, the review rule | the Commit panel and `publish` | 5 |
| D, shipped agents and workflow | a read-only root (agents now; the workflow with 4b) | 4b |

## Alternatives Considered

- **Mark threads that changed files without a workflow as "not reviewed", and leave it there.** This shows the gap
  but stops nothing. It is what C does anyway.
- **Make every project thread a workflow.** This is too heavy for a question or a one-line fix, and a workflow without
  a reviewer still passes.
- **Check the rule when a thread ends.** Changes can come after that, and the commit is the one moment that matters.
- **Let the repository's rule bind.** The repository would choose its own reviewer. Rejected; it may only suggest one.

## Impact Assessment

- **Users:** with a rule, a commit from Saffron needs a passing review of exactly what is committed. With no rule,
  nothing changes.
- **Cost:** each review is a model turn on the diff.
- **Settled decisions:** none is changed. 0012's "nothing is committed without the user approving it" gains a second
  condition. It does not replace it.
- **Engine:** a review record per thread (agents, the tree reviewed, outcome), in the existing database.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | No | A review record holds agent names, a tree hash and an outcome. The findings are returned fields, stored as any step's are |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The reviewer sees the diff the developer agent already made, through the same provider |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | Review records are deleted with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | The same provider; the reviewer agent's own model |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | It judges code, not people |

**Result:** No PIA: it runs the user's own agents on changes the provider has already seen, and stores a hash and an
outcome.

## Open Questions

Answered by the owner, 2026-12-07:

- **P-1. May the user commit anyway?** "Yes": behind "Commit without review", which asks and records the override
  in the thread.
- **P-2. Where the binding rule lives.** "Own settings is fine for now": the user's settings for the project. A
  repository's `.saffron/` may only suggest a rule, and only add a reviewer.
- **P-3. The default for a new project.** Ship a basic `developer` and `reviewer` and a default workflow (section D).
  Read as: a new project's rule names the shipped `reviewer`, which the user can turn off.

Accepted on record unless the owner says otherwise:

- A review covers the exact tree it saw, and any later change voids it.
- A reviewer always runs in a fresh session.
- In a workflow, a reviewer step on the same tree counts.

For the designer: the "Not reviewed" state of the Commit panel, "Run reviewer", the findings shown there, and the
steps summary (C).

## Acceptance Criteria

1. With a rule naming `reviewer`, Commit is not offered until `reviewer` has passed on the tree being committed.
2. A change after a passing review, by an agent or by hand, voids it, and Commit closes again.
3. "Run reviewer" runs each named agent in a fresh session on the diff. A fail shows its findings and keeps Commit
   closed.
4. A `publish` block checks the same rule. A reviewer step earlier in the workflow, on the same tree, counts.
5. A rule in the repository's `.saffron/` is only a suggestion until the user accepts it, and cannot remove a reviewer.
6. The Commit panel and `publish` show which steps ran on these changes and their outcomes, a missing reviewer first.
7. The example workflow "Build with review" checks the developer's named tests with a `run` step before the reviewer
   runs.
8. Without a rule, committing works as before.
9. Saffron lists its shipped `developer`, `reviewer` and "Build with review" under Saffron's own root, read-only; a
   project or home file of the same name wins, and Duplicate copies one into the user's folder.
10. A new project's review rule names the shipped `reviewer`, and can be turned off in its settings.
