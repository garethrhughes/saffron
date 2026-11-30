# 0019 — Slice 2 is built in four parts

**Date:** 2026-11-30
**Status:** Accepted. Gareth Hughes, 2026-11-30: "lets split this into 4, tools first", and the
split below confirmed.
**Amends:** the slice 2 row of [proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order).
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
