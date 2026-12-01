# 0004 — Slice 2c: a thread in a real project

**Date:** 2026-12-01
**Status:** Draft. Brief accepted by Gareth Hughes, 2026-12-01 ("Accept, run overnight-style"):
design, build, review and infosec proceed without stopping; decisions taken on the owner's behalf
are marked pending review.
**Source:** Manual (slice 2 part c, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), sections 7 and 8. No new proposal, following features 0001 to 0003.
**Builds on:** [feature 0003](0003-slice-2b-permissions.md) (slice 2b) on branch
`slice-2b-permissions`, itself on `slice-2a-tools`; neither is merged. This branch,
`slice-2c-projects`, starts from 2b.

## Summary

The user opens a project folder; it appears in the side panel with its threads. A thread in a project
runs either in a new git worktree under Saffron's data folder (the default) or in the project folder
as it is, chosen on a location chip. The CLI ignores the project's own `.claude/`, `CLAUDE.md` and
`.mcp.json`, and agents can never commit, push or open a pull request.

## Background / Motivation

Slices 2a and 2b ran agents only in Scratchpad folders Saffron created. Every later slice, and the
pay-back point (slice 4, `create-feature` on a project), needs an agent working on a real repository.
Spike S3(d) passed: with Saffron's flags the CLI loaded none of a project's planted `.claude/`
settings and hooks, skills, agents, `CLAUDE.md` or `.mcp.json` (plan, D-4 closed). 0019 asks for that
to be re-checked by the preflight per CLI version, because a CLI update could change it. ADR 0012
says the app runs git itself and agents never commit or push.

## Scope

**In scope**

- Open a folder (a native folder picker); the project in the side panel with its threads; remove a
  project from the list without touching its files. Projects persist in the store.
- New thread in a project (`WsNew.dc.html`, `Main.dc.html`): the location chip with **New worktree**
  (default: `git worktree add` under the app's data folder, on a new branch from a chosen base) and
  **My checkout** (the folder as it is). Scratchpad keeps its own folder and hides both.
- Saffron runs git itself (ADR 0012): the git binary found and pinned in the way the adapter pins the
  CLI, as far as the design judges needed.
- 2b's permissions in a project: file tools limited to the thread's worktree or checkout; Bash asks.
  Whatever git needs to work inside a worktree (its common `.git` lies outside the worktree) is
  designed and checked.
- Isolation against a real project: the flags already used, and a preflight step that plants a
  canary project (a `CLAUDE.md` instruction, a `.claude/settings.json` hook and allow rule, a skill,
  an agent, a `.mcp.json` server) and blocks the CLI version if any of them shows.
- `git commit`, `git push` and `gh pr` always refused, including in compound commands, with no Allow
  offered; refuse when unsure.
- Deleting a thread offers to remove its worktree and branch.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- Shadow snapshots, `snapshot` events and the diff panel (2d).
- The Commit panel, push, pull requests, GitHub (slice 5).
- The terminal drawer (slice 7).
- `.saffron/` agents, skills and workflows (slices 3 and 4).
- Watching a project folder for changes; project settings beyond its path and name.

## Acceptance Criteria

- **AC-1** Given the app, when the user opens a folder, then a project appears in the side panel, it
  is still there after a restart, and removing it from the list leaves the folder untouched.
- **AC-2** Given a project that is a git repository, when the user starts a New worktree thread from a
  base branch, then a worktree and a new branch are created under Saffron's data folder, the location
  chip shows the branch and base, and file tools are limited to that worktree.
- **AC-3** Given a project, when the user starts a My checkout thread, then the agent works in the
  project folder itself and the chip says so.
- **AC-4** Given a project with a planted `CLAUDE.md` canary, a `.claude/settings.json` hook and allow
  rule, a `.claude/skills/` skill, a `.claude/agents/` agent and a `.mcp.json` server, when a thread
  runs there, then none of them shows: no marker file, no canary in the output, none listed in `init`.
  The preflight checks this once per CLI version and blocks the version when it fails.
- **AC-5** Given any thread, when the agent tries `git commit`, `git push` or `gh pr` (alone, in a
  compound command, through `-C`, `--git-dir`, `sh -c` or an alias), then it is refused with no Allow
  offered; when Saffron cannot tell, it refuses.
- **AC-6** When the user deletes a thread with a worktree, then Saffron offers to remove the worktree
  and its branch; saying no leaves both.
- **AC-7** Given a folder that is not a git repository, then it can be opened as a project, with My
  checkout only.
- **End state** A thread runs in a worktree of a real repository and ignores its `.claude/`.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | Project paths, branch names and the contents of the user's own repositories are read by agents and stored in events and blobs |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | Files in the user's projects (code, possibly secrets in them) reach the agent and through it Anthropic |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Worktrees and branches are created in the data folder and removed on thread deletion only if the user agrees |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Same processor and CLI call; git runs locally and Saffron does not fetch or push |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses project file contents, diffs and worktrees; no second assessment is opened.
Infosec review is required (any Yes).

## Open Questions

To be filled by the architect. The owner chose to run without stopping: each question gets a
recommendation, which is taken and marked pending review.

## Decisions

- Gareth Hughes, 2026-12-01: brief accepted, "Accept, run overnight-style".
- New worktree is the default location; My checkout is offered as the frame draws it (brief
  default, accepted with the brief).
- Refuse `git commit`, `git push` and `gh pr` when unsure (brief default, accepted with the brief).

## Notes

- Expected difficulty: inside a worktree git writes to the main repository's
  `.git/worktrees/<name>/` and object store, outside the worktree, which both the file-tool folder
  policy and the CLI's sandbox may refuse. To be designed and checked before building.
- The sandbox still cannot run commands on the owner's machine (feature 0003, Y-1); file tools and
  isolation can be checked without it.
- Designer questions continue from DQ-47; owner items go in the Squirrel Notes note "Saffron — for
  Gareth: decisions and things to do".
