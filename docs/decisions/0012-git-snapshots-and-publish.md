# 0012 — Git: the app takes shadow snapshots; publishing needs the user's approval

**Date:** 2026-11-30
**Status:** Accepted
**Decided by:** Gareth Hughes, 2026-11-30: "Yes" to "a `publish` block that always asks may
commit, push and open a PR" (D-5), and "Approved" (proposal 0001). An `auto` setting was not
asked and is not approved.
**Amends / Supersedes:** settles and amends the proposed item "The app runs git itself;
finishing a workflow never commits".
**Amended by:** [0028](0028-saffron-runs-git-against-untrusted-repositories.md) (which git the app
runs and how: `Saffron.Git`, a light pin, the repository's config overridden, no hooks in 2c);
[0030](0030-git-guard-refuses-commit-and-publish.md) (the "deny by rule" made a guard that refuses
when unsure, with read-only git folders and no network as the lock); both accepted on record (ADR 0042), 2026-12-03;
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) (the snapshot commit and its ref are
kept in Saffron's own store per thread in the data folder, not in the user's repository; the ref
name is kept) and [0032](0032-how-a-snapshot-is-made-and-when.md) ("after every step execution"
becomes a baseline, a before-turn marker, after every turn and a catch-up); 0031 accepted by the owner and 0032 accepted, 2026-12-03
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) · **Risks:** R-003
**Proposal:** [0001 §11](../proposals/0001-architecture-plan.md#11-workflows-and-running-create-feature), D-5

## Context

The design says the app runs git with the user's identity, never the agent, and that finishing
a workflow never commits. The diff panel's "This round" and "Whole thread" need the tree at
every step boundary. `create-feature` ends by pushing a branch and opening a pull request, and
its agents expect commits to exist.

## Options Considered

- **A — App-owned snapshots; a `publish` block that always asks.**
- **B — Agents commit on the thread's branch.** Contradicts "never the agent".
- **C — Commit only by hand after the workflow.** The cycle's last step stays outside it.

## Decision

> The app runs the `git` CLI itself. After every step execution it writes a shadow snapshot: a
> commit object built with a private index under `refs/saffron/threads/<thread>/<n>`, leaving
> the branch, `HEAD` and the user's index alone. Diffs, "Run again from here" and the diff a
> reviewer is given come from snapshots. Agents are denied `git commit`, `git push` and `gh pr`
> by rule. Real commits, pushes and pull requests happen only in the Commit panel or a `publish`
> block, which always parks the thread at `needs_you` until the user approves. Nothing is
> committed, pushed or opened without that approval, including in scheduled runs.

## Rationale

Snapshots give the diff views and the reviewer what they need without touching the user's
branch, and the principle the owner cares about (nothing published without him) is kept exactly.

## Consequences

- **Positive:** a whole feature cycle can end in a pull request from inside a workflow.
- **Negative / trade-offs:** imported agent instructions that say `git diff <base>...HEAD` or
  "commit tests with the code" are wrong inside Saffron and are flagged at import.
- **Risks:** a deny rule matches a command as written, so an agent can get past it with a
  different spelling (R-003). The worktree being a throwaway branch limits the damage.

## Related Decisions

- [0010](0010-workflow-format-v1.md), [0011](0011-thread-model.md)
