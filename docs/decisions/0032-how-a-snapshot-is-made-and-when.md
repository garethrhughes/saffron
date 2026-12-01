# 0032 — How a shadow snapshot is made, and when

**Date:** 2026-12-01
**Status:** Proposed. Taken by the architect while designing slice 2d (O-2 to O-9, O-14 to O-16, D-2
to D-12, D-28 to D-30), by the engine developer from the pre-build checks (Z2d-1 to Z2d-5, Z2d-7,
Z2d-8), by developers A and B while building (X2d-A1, X2d-A2, X2d-A6 to X2d-A8, X2d-A10, X2d-A11,
X2d-B1 to X2d-B6, X2d-B9, X2d-B17) and by the integrating developer (X2d-I3), and **pending review
by Gareth Hughes**. Infosec's review of slice 2d stands at REQUIRES CHANGES at `c394fb6`, fixes in
progress: this record describes that commit, and a fix that changes a point is to be written into
it.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to any point below. Every point is pending review.
**Amends / Supersedes:** amends [0028](0028-saffron-runs-git-against-untrusted-repositories.md), for
calls on a thread's snapshot store only: point 3's "system and global config stay (Git LFS)" does
not hold there (every filter driver in any scope, the user's global ones included, is emptied, and
every conversion is off, D-4); point 8's runner gains standard input, an output cap per call in
place of the single 1 MiB cap, and extra variables, and refuses to start an index command without
the private index (D-29). 0028's other calls are unchanged. Amends
[0012](0012-git-snapshots-and-publish.md): "after every step execution" becomes the moments of
point 8. Amends [0011](0011-thread-model.md): a turn waits for a snapshot before it starts, a
snapshot's failure never changes a turn, and a thread carries `ChangesNotRecorded`. Amends
[0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) point 8 (feature 0004's X2c-B4, "a turn
cut short is tidied before the thread's next turn"): the engine can ask for that tidy-up earlier,
through `IProvider.TidyAsync`, before a catch-up snapshot (D-12).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (what a snapshot holds; a core dump of
git as a new place content could land, treated by point 11; feature 0005 section 16) · **Risks:**
R-045 to R-047 and R-049 raised; R-032, R-035 and R-039 changed; R-051 and the amendment of R-046
named by [0036](0036-exception-slice-2d-residual-security-risks.md); all pending the owner
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 3 to 6
and 12, checks V2d-1 to V2d-13 (13.1), 14.1 and section 15 (streams A and B as built)

## Context

[0012](0012-git-snapshots-and-publish.md) says a snapshot is a commit built with a private index,
after every step execution, leaving the branch, `HEAD` and the user's index alone.
[0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) says where it is kept. This record
says how it is built and at which moments. The tree being read is written by an agent, and
Saffron's git runs outside any sandbox, so attributes, nested repositories, links, special files
and hostile names must not steer it. A snapshot must also not cost the user a turn: AC-7 asks that
a failure leave the turn's outcome unchanged. The architect had no shell; every claim about git was
checked on git 2.53.0 before building (V2d-1 to V2d-15), and eight results changed the design.

## Options Considered

### The seed of the private index (O-2)
- **A copy of the checkout's own index, else `HEAD`'s tree, else empty (taken).** The first snapshot
  costs about what `git status` does; a sparse checkout's skipped files are respected.
- **`HEAD`'s tree always.** Every tracked file is hashed at the first snapshot (7.1 s on a 970 MB
  tree, V2d-13); a sparse checkout's missing files look deleted.
- **Empty.** A tracked file that also matches an ignore pattern is never recorded.

### Content (O-3)
- **Byte for byte (taken).** No program runs; no attribute can break or alter a snapshot; a later
  restore is exact. A Git LFS file is stored whole, or skipped over the bound.
- **As a commit would store it.** The user's LFS program runs on every snapshot; one hostile
  attribute line can fail every snapshot (`working-tree-encoding`).

### Who chooses the paths (D-5)
- **Saffron, path by path (taken).**
- **`git add -A` with the private index.** A nested repository with no commit fails the command, a
  huge file is hashed whatever its size, a folder is opened without Saffron having looked.
- **`git status`, `git stash create`.** Both need the user's repository and its config; `status`
  compares with a `HEAD` the store does not have.

### The moments (O-4, O-5, O-9)
- **A before-turn marker when the folder moved, and an after-turn snapshot always (taken).**
- **After turns only.** What the user did between turns shows as the next round's change.
- **Never wait for a snapshot.** The agent may be writing while the "before" is taken.

### Not git at all
- **Copying the files.** A second full copy per turn and a diff engine to write.
- **LibGit2Sharp.** The plan's Alternative F stands; no package is added.
- **Watching the folder.** Out of scope, and against "no polling timers".

## Decision

> A snapshot is a commit of the thread's working folder, byte for byte, built by Saffron's pinned
> git in the thread's own store with a private index, from paths Saffron has vetted one by one. It
> is taken before a thread's first turn, before a later turn if the folder moved, after every turn,
> and at start for a turn that ended without one. A snapshot that fails is recorded and never
> changes a turn.

1. **What it covers (D-2, D-11, D-30, O-6, O-7, O-16).** Threads whose workspace has a git folder
   recorded: New worktree, and My checkout in a repository Saffron could probe. Scope: the thread's
   working folder, as a literal pathspec. Files: tracked files, and untracked files that are not
   ignored (`.gitignore`, the user's `info/exclude`, the user's global excludes). Ignored files are
   never read. Nested repositories and submodules are not opened and not recorded; they are
   counted. The Scratchpad, a folder that is not a repository and a repository 0028 calls
   unsupported get no snapshot in 2d, although the store would allow one.
2. **The private index and its seed (D-3, O-2, Z2d-3, X2d-A2).** `<data>/snapshots/<thread>/index`,
   kept for the thread's life. Seeded once: from a copy of the checkout's own index (a regular file
   of at most 256 MiB, copied with its modification time and renamed into place), else from
   `HEAD`'s tree, else empty. The user's index is read, never written. If git fails while listing,
   updating or writing the tree, the index is seeded again from `HEAD`'s tree and the steps run
   once more, once per capture, whatever the index came from. Every command that touches an index
   names the private one in `GIT_INDEX_FILE`, and the runner does not start it otherwise.
3. **Byte-exact content, every filter and conversion off (D-4, O-3, Z2d-5).** The store's
   `info/attributes`, which outranks the tree's `.gitattributes`, is one line: `* -text -eol -crlf
   -filter -ident -working-tree-encoding`. Behind it, as pairs on every store call:
   `core.autocrlf=false`, `core.safecrlf=false`, `core.attributesFile=/dev/null`, and for every
   filter driver the config scan finds in any scope, `clean`, `smudge` and `process` emptied and
   `required=false` (more than 64 is `too_many_filters`). `GIT_ATTR_NOSYSTEM=1` keeps
   `/etc/gitattributes` out. So no program runs and no byte changes, whatever the tree, the
   repository or the user's own global config says. The user's global `core.excludesFile` is kept on
   purpose. Verified by V2d-4 with a positive control.
4. **Other pairs on store calls (Z2d-4).** `core.splitIndex=false`, `core.untrackedCache=false`,
   `core.logAllRefUpdates=false`, `commit.gpgSign=false`, `i18n.commitEncoding=UTF-8` (the user's
   global value was otherwise written into the commit and changed its id, V2d-8). 0028's
   `core.hooksPath=/dev/null` matters here: `post-index-change` and `reference-transaction` fire on
   plumbing (V2d-7).
5. **Saffron chooses every path (D-5, Z2d-1, Z2d-7, X2d-A1, X2d-A7, X2d-A8).** `diff-files` lists
   changed tracked files and `ls-files --others --exclude-standard` the untracked ones, both with
   `-z` and `--literal-pathspecs`; never `status`, never `add -A`. Saffron looks at each path with
   `lstat` and checks that every folder above it is a real folder, not a link. A regular file of at
   most 50 MiB or a symbolic link is added (a link as its text, never followed). A larger file is
   skipped and counted. A path ending `/` is a nested repository or an unlisted folder: counted,
   never opened. A missing path, or a tracked path that became a folder or a special file, is
   removed. A name that is not UTF-8, a file git could not read (judged from mode and owner, never
   by opening it), or a path with an empty, `.`, `..` or `.git` part is counted "other". Every
   removal goes through `update-index --force-remove`, which never looks at the work tree; adds go
   through `update-index --add --remove --replace`. Paths go on standard input, NUL-separated. Git
   is never given a folder or a path Saffron has not looked at.
6. **Bounds (O-8).** A file over 50 MiB is skipped. More than 20,000 paths to add, more than 512 MiB
   in them, or a listing over 32 MiB fails the snapshot (`too_many_files`, `too_much_data`). Each
   git command has a timeout of 5 to 120 s and is killed at it. The numbers are in `GitOptions` with
   defaults; they are not validated at start (X2d-A10, owed if the owner wants them settable).
7. **The commit (D-6, O-15).** `commit-tree`, author and committer `Saffron <saffron@localhost>`,
   both dates from the engine's clock in UTC cut to the second, message `saffron snapshot <n>
   <kind>`, never signed. Parent: the thread's previous snapshot, none for the first. The checkout's
   `HEAD` is recorded in the row, not as a parent. The same tree, parent, number, kind and second
   give the same commit id. The ref is written only if absent; a ref left with no row by a crash is
   pruned and the write retried once.
8. **The moments (D-7, D-9, O-4, O-5, O-9, O-14, X2d-B3 to X2d-B6).**

   | Moment | Kind | Who waits, how long | Written |
   |---|---|---|---|
   | Before a new thread's first turn | `baseline` | The turn, up to 120 s | Always |
   | Before any later turn | `before_turn` | The turn, up to 30 s | Only when the tree differs from the newest snapshot's |
   | The same, for a thread with no snapshot | `late_baseline` | The turn, up to 30 s | Always |
   | A turn ends: finished, failed or stopped | `after_turn` | Nobody; the thread's next turn waits for it, up to 120 s | Always, changed or not |
   | At start: a thread whose newest `step_finished` has no `snapshot` event after it | `after_turn` (or `late_baseline`) | Nobody; in the background, one thread at a time | Always |

   A first snapshot is a late baseline whenever it is not taken before the first turn of a thread
   made by this run of the app: a baseline that failed or was cancelled, a thread killed before its
   baseline, a thread made before 2d. A snapshot written after a failed attempt is marked `gap`,
   never on a thread's first row. A turn stopped by quitting is not snapshotted while the app is
   leaving; one already running is given 2 s and killed; both are caught up at the next start. A
   turn's end that could not be written to the store takes no snapshot.
9. **Order (D-8, X2d-B9).** One gate per thread: captures, writes, the diff's git calls and
   deletion all take it. The turn's own events are flushed before the after-turn capture starts.
   The next turn waits for the snapshot of the turn before (`SnapshotTail`), then for the gate. The
   ref is written first; the row and its event follow in one flushed command.
10. **A failure never changes a turn (D-8, X2d-B1, X2d-B2, X2d-I3).** `SnapshotRecorder` is git's
    part of one attempt and catches every exception; one it did not expect is `git_failed`. A
    failure appends a `snapshot` event with `outcome: failed` and a fixed code, sets
    `ChangesNotRecorded`, logs a warning and returns. The turn's end, the thread's state and the
    failure card are computed before and never read it. A before-turn failure lets the turn start.
    A tree changing under git is tried once more, by the recorder only. Pause or Stop during a
    before-turn wait kills git and ends the turn as stopped, with no event for the attempt. Codes:
    `git_missing`, `git_changed`, `timed_out`, `store_failed`, `store_changed`,
    `repository_unreachable`, `workspace_missing`, `too_many_files`, `too_much_data`,
    `too_many_filters`, `tree_changing`, `git_failed`, `store_write_failed`.
11. **A file truncated while git reads it (Z2d-2, X2d-A6, X2d-A11).** Git dies with SIGBUS and no
    message (V2d-12: 7 to 9 runs of 10), leaving `index.lock` and temporary object files, and the
    system kept a core dump of git's memory. So: the Linux head sets a core-file limit of 0 as its
    first statement, inherited by every child (test runs, the harness and the other head do not set
    it); git ended by a signal (an exit code of 130 or more) during a capture is `tree_changing`;
    every capture first sweeps `*.lock`, `tmp_obj_*` and `tmp_pack_*` under the thread's folder.
    Offered to the owner and not adopted: the limit per call instead of per process; and
    `core.bigFileThreshold=32k` on capture calls, which turns the crash into a clean failure but
    puts every blob over 32 KB into a new pack per call.
12. **The runtime's leftovers (D-12, X2d-B17).** `IProvider.TidyAsync(SessionDataRef)`: before a
    catch-up capture the engine asks the adapter to run a cut-short turn's pending tidy-up, so the
    CLI's placeholder files are not recorded as changes. The adapter deletes the pending record once
    it has run it. A tidy-up that throws does not stop the snapshot.
13. **Never logged (D-28).** A path, a file name, a branch, a ref name, a commit or tree id, git's
    output, a config value, a filter driver's name. Logs carry the thread id, counts, codes, kinds
    and milliseconds (ids 1068 to 1071, 6006 to 6008).
14. **Cost (Z2d-8).** Measured on git 2.53.0 with a warm cache (V2d-13): an unchanged tree 26 ms on
    1,402 files and 131 to 135 ms on 100,001; ten changed files 39 ms and 158 to 182 ms. Files
    written in the same second as the seed are read again at every capture until the private index
    is next written a second later (about 400 ms more on the large tree); nothing is built for it.

## Rationale

The tree is the agent's ground, as the repository was in 0028, so the same rule is applied one step
further: nothing in the tree chooses what git opens or runs. Attributes are unset by the one file
that outranks them, with config pairs behind; Saffron looks at every path before git does; a folder
is never handed over. Byte-exact content is what makes that possible without running the user's
filters, and it is also what a later restore needs. The before-turn marker costs one look at the
tree (tens to hundreds of milliseconds, measured) and buys a "This round" that is the turn's own
change. Catching every failure in one place is the only way AC-7 holds for failures nobody listed.

## Consequences

- **Positive:** AC-1, AC-4, AC-5 and AC-7 hold as read in feature 0005 section 14, against real git
  2.53.0 in the Git tests and the twenty integrated tests; the hostile plants (filters, hooks,
  fsmonitor, includes, a signing program, nested repositories, links) ran nothing, each with a
  positive control; a live turn's snapshot was written 55 ms after the turn's end (14.1 check 1).
- **Negative / trade-offs:** a Git LFS file is stored whole, not as a pointer, or skipped over
  50 MiB; an agent's change to an ignored file (a `.env`), a nested repository or a file over the
  bound is not recorded, so not shown and later not restorable; a first turn on a very large tree
  can start late; edits made by the user, or by another thread in the same checkout, during a turn
  look like the thread's; what the user changed while the app was closed lands in the caught-up
  round.
- **Risks:** R-045 (who changed it cannot be told), R-046 (unsandboxed git reading an agent-written
  tree; its residuals, and the `lstat` then `open` race accepted for 2d by
  [0036](0036-exception-slice-2d-residual-security-risks.md)), R-047 (what is not recorded), R-049
  (a snapshot delays a turn), R-051 (git 2.53.0 only; no version gate). Not verified: the floor git
  2.35.2 for any point here; a real SIGBUS through the built code (a stand-in ended by SIGKILL was
  used); the tidy-up before a catch-up with the real CLI (seen with the fake provider only); a
  cold cache; Windows and macOS, where `core.ignoreCase` must be probed from the work tree first
  (slice 9).

## Related Decisions

- [0028](0028-saffron-runs-git-against-untrusted-repositories.md) (amended),
  [0012](0012-git-snapshots-and-publish.md) (amended), [0011](0011-thread-model.md) (amended),
  [0029](0029-slice-2c-spawn-contract-and-isolation-canary.md) (amended),
  [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0033](0033-the-diff-and-its-bounds.md), [0034](0034-the-snapshot-record-and-retention.md),
  [0036](0036-exception-slice-2d-residual-security-risks.md),
  [0027](0027-projects-and-worktrees.md)
