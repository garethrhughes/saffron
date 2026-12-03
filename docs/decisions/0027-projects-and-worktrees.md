# 0027 — Projects and workspaces: a thread runs in a new worktree, in the user's checkout, or in the Scratchpad

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and point 3's branch and worktree record, point 5's My checkout behaviour and point 7's `workspace` event by the owner ([owner review](owner-review-2026-12-03.md), items 6 and 8). Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 3's branch and worktree record in the user's repository and point 5's My checkout behaviour (item 6) and point 7's `workspace` event (item 8), which are for the owner: see the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agents while designing and building
slice 2c (O-5 to O-10, O-12, O-15, D-1 to D-5, D-9 to D-16, D-30 to D-33, X2c-A1, X2c-A8, X2c-A10,
X2c-A11, X2c-C4, X2c-I5, X2c-I9 to X2c-I11, review fixes A3, A4, C, E and R2-4) and **pending review
by Gareth Hughes**.
**Decided by:** Gareth Hughes accepted the brief on 2026-12-01: "Accept, run overnight-style", and
with it the brief's default that New worktree is the default location and My checkout is offered as
the frame draws it. Everything else here is pending review.
**Amends / Supersedes:** amends [0005](0005-app-data-sqlite-and-saffron-files.md): the data folder
gains `worktrees/<project>/<thread>/`, the store gains the `project` and `thread_workspace` tables
(migration `0004_projects.sql`), replacing the plan's `thread.workspace_json`. Amends
[0011](0011-thread-model.md): where a thread runs is recorded with it, a new `workspace` event kind,
and deleting a thread with a worktree asks what to do with it.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (2c Data rows made real: `project`,
`thread_workspace`, worktrees, the `saffron/…` branches and worktree records in the user's
repository, the `workspace` event, the pending record) · **Risks:** R-035, R-037, R-038, R-040,
R-041 raised; R-014 changed; all pending the owner
**Proposal:** none; feature [0004](../features/0004-slice-2c-projects.md) sections 2, 4 and 9 and
review fixes 12.3, under [0019](0019-slice-2-in-four-parts.md)

## Context

Slices 2a and 2b ran agents only in Scratchpad folders Saffron created. Slice 2c opens real project
folders, and the plan (proposal 0001 section 7) puts a thread's worktree under the data folder. A
worktree is a full checkout of the user's repository plus a branch and an administrative folder in
the user's `.git`; making one and recording the thread are two steps the app can die between, and
deleting one can lose the agent's uncommitted work. A project folder can also move, vanish, or not
be a repository at all.

## Options Considered

### Option A — A worktree per thread under the data folder, the checkout on request
- **Summary:** `git worktree add` on a new branch from a chosen base, locked; My checkout runs in
  the folder as it is.
- **Pros:** the brief's and plan's model; the user's main checkout is untouched by default; the
  thread's branch is in the user's repository at once.
- **Cons:** a full checkout per thread; entries in the user's `.git`; a crash window to close.

### Option B — A local clone per thread
- **Summary:** `git clone --local` into the thread's folder.
- **Pros:** the clone's `.git` is inside the folder, so the CLI's sandbox treats it as its own.
- **Cons:** the branch is not in the user's repository until fetched across; refs drift.

### Option C — A sparse worktree without `.claude/`, `CLAUDE.md`, `.mcp.json` (the plan's D-4 option)
- **Cons:** not needed once S3(d) passed and the canary re-checks it
  ([0029](0029-slice-2c-spawn-contract-and-isolation-canary.md)); hides those files from a task about them.

## Decision

> A project is a resolved folder the user opened. A thread in a repository runs by default in a new
> locked worktree at `<data>/worktrees/<project>/<thread>/` on a new branch `saffron/<slug>-<6 hex>`
> made from the base's commit; or, on request, in the project folder itself (My checkout). The
> worktree exists before the thread does; a crash between them is cleaned up at the next start.
> Deleting a worktree thread asks: remove the worktree and branch, keep both, or cancel.

1. **Projects (D-1 to D-5, O-8, O-9).** A `project` row: 32-hex id, resolved absolute path (unique),
   the folder's name, device, inode, position, time added. The path comes from `IFolderPicker`
   (Contracts; `Gtk4FolderPicker` on Linux, Z-6; null elsewhere until slice 9) and is resolved and
   identified in Core; the UI never reads it. Refused: `NotAFolder`, `NotYours`, `TooBroad` (`/`, the
   home folder, the CLI's login folder), `SaffronData`, `AlreadyOpen` (the existing one is selected).
   Removing a project deletes its row and draft and nothing else, and is refused while it has
   threads. A path that no longer exists with its stored identity is **Missing**: sends are blocked
   for New and My checkout threads; worktree threads still run; re-locating is a later slice.
2. **Where a thread runs (D-1).** Table `thread_workspace` (kind `worktree` or `checkout`, working
   folder, repository root, git dir, common dir, branch, base ref, base commit), written in the same
   transaction as the thread and deleted by cascade. A Scratchpad thread has no row. Migration
   `0004_projects.sql` adds both tables and `thread_by_project`; `thread.project_id` keeps no foreign
   key (removal is refused while threads exist). The pre-migration copy is the rollback, as for 0003.
3. **New worktree (D-9 to D-11, D-14, X2c-I5, X2c-I11, review C).** `worktree add --lock --reason
   saffron -b <branch> <path> <sha>`; `worktrees/` and the project folder are 0700. The base list is
   local then remote-tracking branches, newest first, at most 200; the default is the main checkout's
   branch. The chosen base is passed to git as its full ref (`refs/heads/…` or `refs/remotes/…`,
   `Placement.BaseIsRemote`), so a tag or a local branch of the same name cannot stand in, turned
   into a commit sha, and both are recorded. The branch is `saffron/` plus at most 32 characters of
   the title's slug plus the thread id's **last** 6 hex (the first 6 of a version 7 id are the time).
   A project opened at a subfolder gets a worktree of the whole repository with the agent in the
   same subfolder, made if git did not (X2c-A8). How the worktree is made safely is
   [0028](0028-saffron-runs-git-against-untrusted-repositories.md).
4. **Order and crash recovery (D-12, D-13, X2c-A10, review A4).** A flushed
   `workspace.pending.<thread>` record; then `worktree add`; then one flushed transaction with the
   thread, its workspace, its `workspace` event and the first message, clearing the record. A failed
   add keeps the draft and makes no thread (`WorktreeFailed`); a timed-out add removes what git made.
   At start, a pending record with no thread has its worktree and branch removed. A git error during
   any start-up clean-up is caught, counted and retried next start; it never stops the engine.
5. **My checkout (O-10, O-15, D-33).** The folder is the CLI's working folder; nothing is created.
   File edits inside it run without asking, as in the Scratchpad; commands ask; nothing locks the
   folder against a second thread. It is never the default, and the location list warns that edits
   cannot be undone until 2d and that commands do not run with CLI 2.1.333 (Z-3,
   [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) point 9). A folder that is not a
   repository, or a machine without usable git, offers My checkout only, with the reason (AC-7).
6. **Deletion (D-15, D-16, O-7, X2c-A1, X2c-A11, X2c-C4, X2c-I10, review A3, E, R2-4).** For a
   worktree thread the prompt names the branch, warns of uncommitted changes and of commits beyond
   the base, or says changes are unknown when Saffron could not check (`ChangesUnknown`), and offers
   **Delete thread and worktree**, **Delete thread, keep worktree**, **Cancel**. The old one-argument
   delete, and every answer but the first, means Keep. **Keep** unlocks the worktree (best effort)
   and leaves the folder and branch; no later sweep removes them. **Remove** unlocks, runs `worktree
   remove --force`, and deletes the recorded branch only if it is still at the tip read when the
   user chose (else it is kept and logged `branch_moved`). If git cannot be used there (link not
   intact, project missing, or git refuses), Saffron deletes the folder itself without following
   links and removes git's administrative record only when its `gitdir` names the worktree. Saffron
   never prunes the repository. The choice is kept in the pending-deletion record, so an interrupted
   deletion finishes at the next start with the same choice.
7. **What the user sees (D-30, D-31, O-12, X2c-I9).** The header chip reads `<branch> · worktree`
   or `my checkout`, as drawn; the base is in its accessible name and the `workspace` event (kind;
   for a worktree `branch`, `base_ref`, `base_commit`; never a path), which the event log shows by
   its kind alone. The chips open minimal lists (DQ-48, X2c-C2).
8. **Never logged (D-32).** Project paths and names, worktree paths, branch and base names, git's
   output. Logs carry ids, counts, codes, git versions and timings.

## Rationale

Worktrees are what the plan and brief name, keep the user's own checkout untouched by default, and
put the thread's branch where the user can review and merge it. Writing a pending record before the
worktree and the thread after it means no crash leaves an orphan or a thread without its folder.
Three answers on delete, defaulting to Keep, make losing uncommitted work an explicit choice, and
deleting a branch only at the tip the user saw keeps a late replay from deleting the user's later
work.

## Consequences

- **Positive:** AC-1 to AC-3, AC-6 and AC-7 hold as read in feature 0004 section 12; a crash never
  orphans a worktree; nothing outside Saffron's own entries in the user's repository is touched.
- **Negative / trade-offs:** each worktree is a full checkout; a slow one holds the composer
  ("Making a worktree…", 120 s ceiling); a kept worktree outlives its thread in the data folder; a
  busy project must have its threads deleted one by one before removal; My checkout has no undo
  until 2d and runs no commands on CLI 2.1.333.
- **Risks:** R-035 (My checkout beside uncommitted work), R-037 (cost; the data folder's path in the
  user's `.git/worktrees/`), R-038 (task words in branch names), R-040 (a moved project), R-041 (My
  checkout's shared CLI folders); R-014 (`TooBroad`). Manual checks M-C1, M-C2, M-C4, M-C6 are owed
  on the owner's machine.

## Related Decisions

- [0005](0005-app-data-sqlite-and-saffron-files.md) (amended), [0011](0011-thread-model.md)
  (amended), [0012](0012-git-snapshots-and-publish.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md),
  [0030](0030-git-guard-refuses-commit-and-publish.md), [0019](0019-slice-2-in-four-parts.md)
