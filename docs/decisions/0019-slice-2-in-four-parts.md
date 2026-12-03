# 0019 — Slice 2 is built in four parts

**Date:** 2026-11-30
**Status:** Accepted. Gareth Hughes, 2026-11-30: "lets split this into 4, tools first", and the
split below confirmed.
**Amends:** the slice 2 row of [proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order).
**Amended:** 2026-12-03: a fifth part, 2e, added (see the end). **Slice 2 is complete as of 2026-12-03.**
**Privacy:** screening all No (build order only; each part screens its own feature document) ·
**Risks:** R-014, R-020, R-021

## Context

Slice 2 as planned turns on tools, adds the bridge and permission engine, opens project folders in
worktrees, and adds shadow snapshots and a diff panel, all in one slice. Each of those is a
reviewable change in its own right, and the slice 1 security review added two entry conditions
(R-020, R-021) on top.

## Decision

Slice 2 is built as four parts, in this order, each run through `create-feature` and each ending in
something that runs.

| Part | Scope | Runs at the end |
|---|---|---|
| **2a Tools** | R-020 and R-021. Built-in tools on in the Scratchpad; tool events and tool rows; a fixed policy with no prompts (Read, Grep, Glob, Edit, Write inside the thread's folder; everything else denied); the idle timeout suspended during a tool; the failed state and Retry | In the Scratchpad an agent writes a file and reads it back; an edit outside its folder is denied and shown. Bash is not offered until 2b (feature 0002, O-1) |
| **2b Permissions** | `saffron-bridge`, the in-app hub over a per-user socket with a per-run capability, the permission engine and rules, the approval card, `needs_you`, Allow once / Always allow / Deny, the notification; R-014 first exercised | The agent asks before a command and the user answers |
| **2c Projects** | Open a folder, the project in the side panel, a worktree per thread, the isolation flags against a real project with S3(d) re-checked by the preflight, deny rules for `git commit`, `git push`, `gh pr`, the location chip | A thread runs in a worktree of a real repository and ignores its `.claude/` |
| **2d Snapshots and diff** | Shadow snapshots, `snapshot` events, a first diff panel | Slice 2's own end: one agent edits code in a worktree, asks before a command, and the diff shows |

## Consequences

- R-020 and R-021 are 2a's entry work, not a separate change before slice 2.
- Until 2b, no tool can ask: anything outside the fixed policy is denied.
- Until 2c, tools run only in a Scratchpad folder Saffron created.
- The pay-back point (slice 4) does not move.

## Amendment, 2026-12-03: part 2e, and slice 2 done

The fifth part was added when the CLI's own sandbox could not run commands on default Ubuntu (Y-1):

| Part | Scope | Runs at the end |
|---|---|---|
| **2e Command sandbox** | Saffron runs every agent command in its own bubblewrap and seccomp sandbox, through one `run` tool ([0038](0038-saffron-runs-commands-in-its-own-sandbox.md), [proposal 0002](../proposals/0002-saffron-owned-command-sandbox.md), [feature 0006](../features/0006-slice-2e-command-sandbox.md)) | An agent's command runs on default Ubuntu, asked first, with no root and no change to the system |

Slice 2's end condition was seen by the owner in the app on 2026-12-03: an agent edited code in a worktree, asked
before a command, and the diff showed. It is now checked automatically by `scripts/fidelity/check-live.sh` and the
nightly run ([0043](0043-live-checks-and-the-nightly-run.md)). The owner answered slice 2's open decisions the same
day ([owner review](owner-review-2026-12-03.md#answers-2026-12-03)); the follow-ups are built. Open past slice 2:
issues #1, #4 (M-C5 needs it) and #5; R-056's profile proven only in a container.

