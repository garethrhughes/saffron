# 0031 — Snapshots live in Saffron's own store per thread, not in the user's repository

**Date:** 2026-12-01
**Status:** Accepted by the owner, 2026-12-03 ([owner review](owner-review-2026-12-03.md), item 7: "Accept"; amends Accepted ADR 0012). Earlier: For the owner, item 7 of the [owner review](owner-review-2026-12-03.md) (amends Accepted ADR 0012). Earlier: Proposed. Taken by the architect while designing slice 2d (O-1, D-1, D-25, D-27), with
what the pre-build checks and the build changed (Z2d-6, Z2d-7, X2d-A3 to X2d-A5, X2d-A12, X2d-B14,
X2d-I4, X2d-I5) and what review round 1 changed (X2d-R4, X2d-R5; the review's R10, infosec's F-2
and F-9), and **pending review by Gareth Hughes**. This record describes the code at `89f3ece`,
with the fixes of review round 1 written in (feature 0005 section 14.2). Infosec's re-audit at that
commit: APPROVED WITH EXCEPTION ([0036](0036-exception-slice-2d-residual-security-risks.md)),
conditional on these records being corrected; a confirmation pass is to follow.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to O-1 or to any point below. The architect took
O-1 (b) as he recommended it, on the owner's behalf. Every point is pending review.
**Amends / Supersedes:** amends [0012](0012-git-snapshots-and-publish.md): its snapshot is "a commit
object built with a private index under `refs/saffron/threads/<thread>/<n>`", which the plan's
inventory row and feature 0005's brief, Notes and acceptance criteria read as in the user's
repository. If accepted, the commit and the ref are in a store of Saffron's own in the data folder;
the ref name is kept inside it. Amends [0005](0005-app-data-sqlite-and-saffron-files.md): the data
folder gains `snapshots/<thread>/`. Follows [0022](0022-blobs-per-thread.md)'s pattern (a third
folder per thread, deleted with it) and adds a step to the deletion of
[0027](0027-projects-and-worktrees.md) point 6; neither is changed. The settled line for 0012 in
`AGENTS.md` is not reworded until the owner answers O-1.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (the shadow-snapshot row becomes real
and its place changes; the private index is a new row; feature 0005 section 16. The brief's screening
table still says "in the user's repository"; the paragraph under it corrects the reason, not an
answer) · **Risks:** R-043 and R-044 raised; R-040 changed; R-052 named by
[0036](0036-exception-slice-2d-residual-security-risks.md); all pending the owner
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 2, 7.3
and 11, O-1, checks V2d-1, V2d-2, V2d-14, V2d-15, V2d-20, 14.1 (checks 4, 5 and 8) and 14.2, under
[0019](0019-slice-2-in-four-parts.md)

## Context

[0012](0012-git-snapshots-and-publish.md) settles that the app writes a shadow snapshot as a commit
under `refs/saffron/threads/<thread>/<n>`. It does not say in which repository, and everyone read it
as the user's. Read against git's documentation, that place has costs 0012 did not weigh: `git push
--mirror` sends every ref under `refs/`, and with it the baseline of a My checkout thread, which
holds the user's uncommitted and untracked files; `git log --all` shows a commit per turn; `git gc`
packs snapshots into the user's packs and keeps a deleted thread's objects until a prune; an agent
in another thread, whose git is read-only but not blind, could read a baseline with `git cat-file`;
and a repository that moved keeps the refs for ever. Slice 2d is the first to write a snapshot, so
the place had to be chosen now.

## Options Considered

### Option A — In the user's repository, under `refs/saffron/` (0012 as it has been read)
- **Summary:** objects and refs in the user's git folder (a worktree's common folder).
- **Pros:** the settled reading; no dependency between two object stores; a later slice can commit
  or hand over a snapshot's tree without copying objects.
- **Cons:** the costs in Context. Snapshot commands read the repository's own config. Deletion
  needs git, cannot reach a moved repository, and leaves objects to git's pruning.

### Option B — A bare store per thread in the data folder, borrowing the user's objects
- **Summary:** `<data>/snapshots/<thread>/store.git`, with `objects/info/alternates` naming the
  user's object folder, so only new content is stored.
- **Pros:** nothing of Saffron's in the user's repository; deletion is a folder; the repository's
  config is not read; no agent's git looks there.
- **Cons:** a snapshot that borrowed an object can no longer be read if the user discards that
  history and git prunes it (R-044); a later slice that wants a snapshot's objects in the user's
  repository must copy them.

### Option C — One such store per project
- **Cons:** deleting a thread leaves its objects until a prune; one store's failure is every
  thread's.

### Option D — `GIT_OBJECT_DIRECTORY` in the data folder, refs still in the user's repository
- **Cons:** the refs would name objects the user's own git cannot find; `git fsck` and `git gc`
  there would report them.

## Decision

> A thread's snapshots are commits in a bare repository of Saffron's own,
> `<data>/snapshots/<thread>/store.git`, which borrows the user's objects through alternates and
> stores only new content. The ref name of 0012, `refs/saffron/threads/<thread>/<n>`, is kept
> inside that store. Nothing of Saffron's snapshots is written into the user's repository.

1. **The store (D-1, Z2d-7, X2d-A12, X2d-I5).** Made by Saffron on the first capture: `init --bare`
   with an empty template folder and the user's repository's object format (SHA-1 or SHA-256); no
   `hooks/`; `info/` made by Saffron; `info/attributes` as
   [0032](0032-how-a-snapshot-is-made-and-when.md) point 3 says; `objects/info/alternates` holding
   the absolute path of the user's `<common>/objects`; a marker file `saffron-store` written last.
   The private index is `<data>/snapshots/<thread>/index`, beside the store. `<data>/snapshots`, the
   thread's folder and the store are 0700; the files git writes inside get git's own mode.
2. **The ref.** `refs/saffron/threads/<thread>/<n>`, `n` from 0, one per snapshot, written only if
   absent, with no reflog.
3. **What the user's repository gains: nothing.** No object, ref, reflog, index or config change
   (V2d-2; the test `A_snapshot_leaves_the_repository_and_the_work_tree_byte_for_byte`, in a main
   checkout and a linked worktree, with a positive control; seen live, 14.1 checks 4 and 5). One
   thing does change (Z2d-6, V2d-14): when a snapshot meets content the repository already holds,
   git sets the modification time of the borrowed loose object, or of the pack that holds it. No
   byte, name or size changes. Git has no switch for it.
4. **What is read from the user's repository.** Its objects, through alternates; its index, copied
   once to seed the private index; `info/exclude`, copied into the store before every capture, and
   only when it is a regular file, not a link, of at most 1 MiB: it is opened without following a
   link and without blocking, and the open file itself is checked (infosec F-2, V2d-20: a FIFO
   there blocked the copy for ever with the thread's gate held, and a link copied its target into
   the store). Anything else is read as "the user has none" and the store's copy is removed, so
   what that file ignores is recorded (X2d-R4;
   [0032](0032-how-a-snapshot-is-made-and-when.md) point 1); and the checkout's `HEAD`,
   for the row. Its config is not opened by any snapshot or diff command (V2d-15, under `strace`);
   only the `HEAD` read opens it, and that read is not run on a repository whose config
   [0028](0028-saffron-runs-git-against-untrusted-repositories.md) refuses (X2d-A3).
5. **The store is checked before every use (X2d-A4, X2d-A5, infosec F-9, the review's R10).** Before
   a capture, a commit, a diff and a prune, its config is scanned as 0028 point 4
   scans a user's, more strictly: an include, `core.worktree` or a local filter driver there, an
   `info/attributes` or alternates file that is not what Saffron wrote, or a `commondir` or
   `gitdir` file in the store (either would send git elsewhere for its objects, refs or config),
   is `store_changed`, and no git runs on that store until the thread is deleted. The copy of the
   exclude file and the sweep of what a dead git left run before a capture only, not before a
   diff. Not caught by this check: the store's own `info/exclude` (a FIFO there blocks git's
   listing until its timeout, a link is followed, V2d-20; Saffron replaces or removes the file
   before every capture, so it takes a writer acting after that) and keys in the store's config
   other than the three scanned for, the stat keys among them; both need write access to the data
   folder (point 8, R-052). A place is refused before any git when a
   path is not absolute, the thread id is not letters, digits, `-` or `_`, or the store or index is
   in, around or equal to the work tree or either git folder.
6. **A store that vanished (X2d-I4).** The next capture makes a new one. A store is new until a
   snapshot has been written into it (a second marker, `saffron-snapshot`); its first snapshot has
   no parent and is marked `gap`. Older rows name commits that no longer exist, and their diffs say
   "can no longer be read".
7. **Deletion (D-25, X2d-B14, X2d-R5).** Deleting a thread cancels its snapshot and diff work, takes
   the thread's gate, deletes the rows by cascade, and deletes `<data>/snapshots/<thread>/` after
   the blobs. It waits for the gate at most 30 s of real time (`ChangesOptions.DeletionGateWait`;
   not the engine's clock). Past that, something may still be in the store (a git that will not
   end), so the rows are deleted, the thread is gone from the list, and the folders are left
   untouched: the pending-deletion record written with the rows carries them to the next start
   (infosec F-2). No git runs and the repository is not needed. This holds whether the worktree is kept or
   removed, for a deletion cut short and finished at the next start (the path comes from the thread
   id; the pending record gains no field), and for a repository that moved. A folder under
   `snapshots/` with no thread and no pending deletion is swept at start. A failure is logged and
   the deletion stays pending.
8. **Agents (D-27).** The store is in the data folder, which the spawn contract denies to commands
   (`denyRead`); file tools are held to the working folder; an agent's git is pinned to its own
   thread's repository, where no snapshot is. The git guard
   ([0030](0030-git-guard-refuses-commit-and-publish.md)) is unchanged. This holds by configuration
   and has not been run live: [0036](0036-exception-slice-2d-residual-security-risks.md) (b), R-052.

**Consequences for later slices.** These are why the place is the owner's to decide.

- **"Run again from here" (slice 4):** files are restored from the store into the work tree.
  Snapshots are byte-exact, so the restore is too. What a snapshot never held (ignored files,
  nested repositories, files over the bound) is not restored, and the restore must say so. It
  inherits R-044: it must copy what a restore point needs, or say it cannot.
- **The reviewer's diff (slices 3 and 4):** Saffron produces it from the store and hands it over as
  text. An agent cannot run `git diff` against a snapshot itself. The condition of 0036 (c) applies
  before any is handed over.
- **The Commit panel (slice 5):** its file list is "Whole thread" from the store. The commit is made
  by the user's git in the user's repository from the work tree. Committing exactly a snapshot's
  tree would need its objects copied across first (a local fetch from the store); `WsDone.dc.html`
  does not need that.
- **By hand:** `git --git-dir=<data>/snapshots/<thread>/store.git log refs/saffron/threads/<thread>/<n>`
  works with any git.

**The alternative kept open: 0012 as written (Option A).** If the owner prefers it, how a snapshot
is made, when, and the diff stand, except the git folder named on each command. What changes:
deletion deletes refs with git and leaves the objects to pruning, and cannot reach a moved
repository; the git guard must treat a word holding `refs/saffron` as unsure; snapshot commands
read the repository's config, so 0028's scan runs before each; R-043 grows by `git push --mirror`
and by another thread's agent reading a baseline; the privacy screening of feature 0005 stands as
first written.

## Rationale

A My checkout baseline is a copy of the user's uncommitted work. In the user's repository it can be
pushed by a mirror push, shown by the user's own tools, and read by another thread's agent; in the
data folder none of those can happen, and deleting the thread removes it at once and in every case.
The store per thread, rather than per project, is what makes deletion a folder and keeps one
thread's failure its own. The price is the dependency on the user's objects, which only bites when
the user discards committed history, and which fails as a sentence in the panel and nothing else.

## Consequences

- **Positive:** AC-1 and AC-8 hold as sharpened in feature 0005 section 14; the user's repository
  showed nothing of Saffron's snapshots in `for-each-ref`, `status` and the object count after the
  live run (14.1 check 4); `<data>/snapshots/` was empty after both threads were deleted (check 8).
- **Negative / trade-offs:** borrowed object and pack files get new modification times, so a backup
  that goes by times reads a large pack again; the store only grows (R-048,
  [0034](0034-the-snapshot-record-and-retention.md)); a later slice that wants a snapshot's tree in
  the user's repository must copy objects; the user cannot see snapshots with their own git unless
  they name the store.
- **Risks:** R-044 (new: a pruned borrowed object makes a snapshot unreadable; captures go on; the
  residual passes to slice 4's restore). R-043 (a second copy of changing content, and of My
  checkout's uncommitted files, kept for the thread's life; smaller here than under Option A).
  R-040 (a moved repository: captures fail `repository_unreachable`; deletion still removes every
  snapshot). R-052 (point 8 not run live; what a writer in the data folder could do that point 5
  does not catch). R-047 (an exclude file that is not honoured). Not verified: anything on git 2.35.2, Windows or macOS.

## Related Decisions

- [0012](0012-git-snapshots-and-publish.md) (amended), [0005](0005-app-data-sqlite-and-saffron-files.md)
  (amended), [0032](0032-how-a-snapshot-is-made-and-when.md),
  [0033](0033-the-diff-and-its-bounds.md), [0034](0034-the-snapshot-record-and-retention.md),
  [0035](0035-the-changes-panel-as-built.md),
  [0036](0036-exception-slice-2d-residual-security-risks.md),
  [0022](0022-blobs-per-thread.md), [0027](0027-projects-and-worktrees.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md),
  [0030](0030-git-guard-refuses-commit-and-publish.md)
