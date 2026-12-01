# 0005 — Slice 2d: shadow snapshots and a first diff panel

**Date:** 2026-12-01
**Status:** Draft. Started on Gareth Hughes's "Continue with 2d" (2026-12-01), in the way slice 2c
ran ("Accept, run overnight-style"): design, build, review and infosec proceed without stopping, and
decisions taken on the owner's behalf are marked pending review. This brief was written from
[decision 0019](../decisions/0019-slice-2-in-four-parts.md)'s 2d row and was not shown to the owner
before the work started: **the brief itself is pending review by Gareth Hughes.**
**Source:** Manual (slice 2 part d, [decision 0019](../decisions/0019-slice-2-in-four-parts.md))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted), sections 8 and 11 ("Git inside a workflow"). No new proposal, following features 0001 to 0004.
**Builds on:** [feature 0004](0004-slice-2c-projects.md) (slice 2c) on branch `slice-2c-projects`,
itself on `slice-2b-permissions` and `slice-2a-tools`; none is merged. This branch,
`slice-2d-snapshots-diff`, starts from 2c.

## Summary

After every agent turn in a project that is a git repository, Saffron records the state of the
thread's files as a shadow snapshot, without touching the branch, `HEAD`, the user's index or any
file. A diff panel beside the thread lists the files the thread changed and shows their changes, for
the last turn ("This round") or since the thread began ("Whole thread").

## Background / Motivation

Since 2c an agent edits real code, in a worktree or in the user's own checkout, and the user cannot
see what it changed without leaving the app; in My checkout there is also no record of what the
files were before (feature 0004, R-035). [ADR 0012](../decisions/0012-git-snapshots-and-publish.md)
settles the mechanism: the app runs git itself and writes, after every step execution, a commit
object built with a private index under `refs/saffron/threads/<thread>/<n>`. Diffs, and later "Run
again from here" and the diff a reviewer is given, come from those snapshots. 2d is the last part of
slice 2 ([0019](../decisions/0019-slice-2-in-four-parts.md)): its end is slice 2's end.

## Scope

**In scope**

- A shadow snapshot of the thread's working tree before its first turn (the baseline) and after
  every turn, for threads whose workspace is a git repository (New worktree and My checkout), written
  by `Saffron.Git` under [ADR 0028](../decisions/0028-saffron-runs-git-against-untrusted-repositories.md)'s
  rules: the pinned git, the environment from nothing, the repository's configuration overridden, no
  hook, filter, diff driver or other program from the repository run.
- A `snapshot` event in the thread's event log (plan section 11), and the `git_snapshot` record the
  plan's schema draws (section 8), in a numbered migration.
- A first diff panel, `Main.dc.html`'s right panel: the Changes header, the This round / Whole thread
  switch, the file list with its A, M and D marks, and the unified diff of a file. Opened and closed
  with the header's Diff button and Ctrl+D.
- Bounds: a binary file, a very large file and a very large diff each have a stated, tested behaviour
  ([0017](../decisions/0017-performance-budgets.md)'s 20,000-line budget is the target).
- Snapshot refs removed when the thread is deleted, whichever answer the user gives about the
  worktree and branch.
- The PIA and data-inventory rows this makes real.

**Out of scope**

- The Commit panel, the Commit and Open PR buttons, the "Commits wait for the reviewer" line
  (slice 5). The frame draws them in the same panel; 2d leaves them out and records that as a
  divergence.
- Restoring a snapshot, undo, "Run again from here" (slice 4 and later).
- `thread.diff` handed to a reviewer agent; rounds of a workflow (slices 3 and 4). Until workflows
  exist a round is one turn.
- Syntax colouring in the diff, side-by-side view, editing or staging from the diff, comments.
- The terminal drawer (slice 7). Watching the folder for changes made outside Saffron.

## Acceptance Criteria

- **AC-1** Given a thread in a git repository, when a turn ends (finished, failed or stopped), then
  Saffron writes a snapshot commit of the working tree under `refs/saffron/threads/<thread>/<n>`,
  and the branch, `HEAD`, the user's index and every file in the working tree are byte-for-byte what
  they were. A baseline is written before the first turn.
- **AC-2** A `snapshot` event with the sequence number and the commit is appended to the thread's log
  for every snapshot, and the thread's snapshots are still there after a restart.
- **AC-3** Given a thread with snapshots, when the user opens the diff panel, then it lists each
  changed file with A, M or D and shows the file's changes as added and removed lines; "This round"
  compares the last two snapshots, "Whole thread" the baseline and the last.
- **AC-4** A file the agent created and never added to git shows as added; an ignored file does not
  show; what the user had changed before the thread started (My checkout) is not shown as the
  thread's change.
- **AC-5** Given a repository whose configuration or attributes name a hook, a clean or smudge
  filter, a diff or textconv driver or an external diff, when Saffron snapshots or diffs, then none
  of them runs.
- **AC-6** A binary file, a file over the size bound and a diff over the line bound are each shown
  as the design says (named, not rendered, or cut with a count), and opening a 20,000-line diff
  does not block the UI thread.
- **AC-7** When a snapshot cannot be written (git missing, timed out, the repository broken), the
  turn's own outcome is unchanged, the thread says that changes could not be recorded, and nothing
  about paths or file contents is logged.
- **AC-8** When the user deletes a thread, its snapshot refs are deleted, whether or not the worktree
  and branch are kept.
- **AC-9** Given a Scratchpad thread or a project that is not a repository, then no snapshot is
  written and the panel says why there is nothing to show.
- **End state** (slice 2's own) One agent edits code in a worktree, asks before a command, and the
  diff shows.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | A copy of the thread's files at every turn boundary is stored as git objects in the user's repository, with commit ids and times in the store |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The diff is shown to the user only; nothing new is sent to the agent or the provider |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | Snapshot objects outlive the files they copy, until the thread is deleted and git prunes them |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | No | Git runs locally; Saffron does not fetch or push |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses diffs and shadow snapshots; no second assessment is opened. Infosec review
is required (any Yes).

## Open Questions

To be filled by the architect. Each question gets a recommendation, which is taken and marked
pending review.

## Decisions

- Gareth Hughes, 2026-12-01: "Continue with 2d". The scope is 0019's 2d row; the acceptance criteria
  above are the lead's reading of it, **pending review**.
- Brief defaults, pending review: a baseline snapshot before the first turn; no snapshot without a
  repository (AC-9); a snapshot failure never fails a turn (AC-7); the Commit controls the frame
  draws are left out.

## Notes

- Snapshot refs and objects live in the user's repository (for a worktree, its common git folder).
  The architect should say what a `git push --mirror`, `git gc` and a clone see of them, and whether
  the baseline of a My checkout thread may hold the user's uncommitted work (it must, to diff
  against, and that is a copy of it kept until the thread is deleted).
- A snapshot must not be attackable through the tree it reads: `.gitattributes` filters, symlinks,
  submodules and nested repositories, a huge or special file, an `index.lock` left by the agent.
- Agents cannot write the git folders (feature 0004, O-1), so an agent cannot forge a snapshot ref;
  the design should say whether it can read one and whether that matters.
- 2c's diff note stands: "2d's diff neutralises local diff drivers as filters are here" (feature
  0004, section 3.2).
- The sandbox still cannot run commands on the owner's machine (feature 0003, Y-1), so the end
  state's "asks before a command" half is shown as far as 2b's was.
- Designer questions continue from DQ-65; owner items go in the Squirrel Notes note "Saffron — for
  Gareth: decisions and things to do". Risks continue from R-043.
