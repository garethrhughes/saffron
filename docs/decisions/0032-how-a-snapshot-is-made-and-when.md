# 0032 — How a shadow snapshot is made, and when

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and point 1's choice by the owner ([owner review](owner-review-2026-12-03.md), item 3: an `info/exclude` Saffron cannot honour is treated as none and recording carries on). Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 1's choice for an `info/exclude` Saffron cannot honour, which is for the owner, item 3 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect while designing slice 2d (O-2 to O-9, O-14 to O-16, D-2
to D-12, D-28 to D-30), by the engine developer from the pre-build checks (Z2d-1 to Z2d-5, Z2d-7,
Z2d-8), by developers A and B while building (X2d-A1, X2d-A2, X2d-A6 to X2d-A8, X2d-A10, X2d-A11,
X2d-B1 to X2d-B6, X2d-B9, X2d-B17), by the integrating developer (X2d-I3) and by the developer in
review round 1 (X2d-R1, X2d-R3, X2d-R4, X2d-R12; the review's R1 and R10, infosec's F-1, F-2, F-4
and F-8), and **pending review by Gareth Hughes**. This record describes the code at `89f3ece`,
with the fixes of review round 1 written in (feature 0005 section 14.2). Infosec's re-audit at that
commit: APPROVED WITH EXCEPTION ([0036](0036-exception-slice-2d-residual-security-risks.md)),
conditional on these records being corrected; a confirmation pass is to follow.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to any point below. Every point is pending review.
**Amends / Supersedes:** amends [0028](0028-saffron-runs-git-against-untrusted-repositories.md), for
calls on a thread's snapshot store only: point 3's "system and global config stay (Git LFS)" does
not hold there. A store call reads neither the user's global configuration nor the system's
(`GIT_CONFIG_GLOBAL=/dev/null`, `GIT_CONFIG_NOSYSTEM=1`; X2d-R3, infosec F-4), which is 0028's
rejected Option B adopted for store calls alone; the user's `core.excludesFile` is handed over as a
pair; every filter driver in any scope is still emptied and every conversion is off (D-4). Point
8's runner gains standard input, an output cap per call in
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
and 12, checks V2d-1 to V2d-13 and V2d-17 to V2d-20 and V2d-24 (13.1), 14.1, 14.2 (review fixes)
and section 15 (streams A and B as built)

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
  huge file is hashed whatever its size, a folder is opened without Saffron having looked. (Since
  X2d-R1 a refresh does the second of these too, for tracked files, in one case: point 5.)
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
> git in the thread's own store with a private index. Every path it stores is one Saffron has
> vetted. It is taken before a thread's first turn, before a later turn if the folder moved, after every turn,
> and at start for a turn that ended without one. A snapshot that fails is recorded and never
> changes a turn.

1. **What it covers (D-2, D-11, D-30, O-6, O-7, O-16).** Threads whose workspace has a git folder
   recorded: New worktree, and My checkout in a repository Saffron could probe. Scope: the thread's
   working folder, as a literal pathspec. Files: tracked files, and untracked files that are not
   ignored (`.gitignore`, the user's `info/exclude`, the user's global excludes). An ignored file
   is not read, with one exception (X2d-R4, infosec F-2): the user's `info/exclude` is honoured
   only when it is a regular file, not a link, of at most 1 MiB
   ([0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) point 4). A link, a special
   file or a larger file there is read as "the user has none", so what it ignores is recorded. It
   fails open, and at `89f3ece` nothing says so in the log or the panel; a fixed log line is being
   added. Failing the capture instead is the owner's to choose
   ([0036](0036-exception-slice-2d-residual-security-risks.md) (c) makes it a condition before
   content reaches an agent). Nested repositories and submodules are not opened and not recorded; they are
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
   repository or the user's own global config says. Verified by V2d-4 with a positive control.
   Since point 4's two variables the user's global drivers are not read on a store call at all;
   the pairs and the count stay as second locks, so a user with more than 64 drivers in their
   global config still gets `too_many_filters` (X2d-R3).
4. **No user or system configuration on a store call (X2d-R3, infosec F-4, V2d-18).**
   `GIT_CONFIG_GLOBAL=/dev/null` and `GIT_CONFIG_NOSYSTEM=1` on every call on a store. In the
   user's global config `core.checkStat=minimal`, `core.trustctime=false` and
   `core.ignoreStat=true` each made a snapshot miss a changed file. What a store call reads is the
   store's own config and the pairs. One key is kept on purpose: the scan of the store reads the
   user's `core.excludesFile` from the global or the system scope (the later wins; never from a
   repository's scope) and it is handed over as a pair, as written. One the user sets through a
   conditional include that holds for their repository is not seen, because the scan is evaluated
   at the store (by git's rule; not run). Unset, git's default ignore file under the home folder
   still applies. The scans themselves (`config --list`) read every scope, as facts, and run
   nothing. Calls on the user's own repository are unchanged.
   **Other pairs on store calls (Z2d-4).** `core.splitIndex=false`, `core.untrackedCache=false`,
   `core.logAllRefUpdates=false`, `commit.gpgSign=false`, `i18n.commitEncoding=UTF-8` (the user's
   global value was otherwise written into the commit and changed its id, V2d-8). 0028's
   `core.hooksPath=/dev/null` matters here: `post-index-change` and `reference-transaction` fire on
   plumbing (V2d-7).
5. **Saffron chooses every path that is stored (D-5, Z2d-1, Z2d-7, X2d-A1, X2d-A7, X2d-A8, X2d-R1,
   infosec F-1).** `diff-files` lists
   changed tracked files and `ls-files --others --exclude-standard` the untracked ones, both with
   `-z` and `--literal-pathspecs`; never `status`, never `add -A`. Saffron looks at each path with
   `lstat` and checks that every folder above it is a real folder, not a link. A regular file of at
   most 50 MiB or a symbolic link is added (a link as its text, never followed). A larger file is
   skipped and counted. A path ending `/` is a nested repository or an unlisted folder: counted,
   never opened. A missing path, or a tracked path that became a folder or a special file, is
   removed. A name that is not UTF-8, a file git could not read (judged from mode and owner, never
   by opening it), or a path with an empty, `.` or `..` part, or a part git refuses, is counted
   "other". The refused parts are git's own predicate (`PathVetting.GitRefuses`, from
   `verify_path` under `core.protectNTFS`; V2d-17): `.git` or `git~1` in any case, followed by
   nothing but dots and spaces, or by a `:`, and the same after a `\` (`.git.`, `.git `, `GIT~1`,
   `.git:stream`, `x\.git`). Handed one, `update-index` prints "Ignoring path" and exits 0, so the
   file would be in no snapshot and no count. As a second lock, every "Ignoring path" line on the
   add's standard error is counted "other" too (log 6009, a count): it catches what Saffron's
   predicate does not carry, such as a link named `.gitmodules`. Every
   removal goes through `update-index --force-remove`, which never looks at the work tree; adds go
   through `update-index --add --remove --replace`. Paths go on standard input, NUL-separated.
   Git is never handed a folder, and never stores a path Saffron has not looked at. **It does read
   paths Saffron has not looked at, in three places (X2d-R1).** The refresh of point 6
   (`update-index --refresh`, command 5a) compares the content of tracked files whose stat data
   the index lacks, a file over 50 MiB among them; it has no pathspec, so it covers the whole
   index, not only the scope; it stores nothing, and V2d-24 saw it open no special file and
   nothing behind a link. `diff-files` compares content the same way for an entry written in the
   same second as the index (point 14). And the untracked listing reads every `.gitignore` in the
   tree before Saffron sees a path: infosec's re-audit found, by shell on git 2.53.0, that a FIFO
   named `.gitignore` blocks it until its 60 s timeout, so that capture is `timed_out`; a FIFO
   named `.gitattributes` blocks the commands that hash or compare a file the same way (V2d-26). Not treated in 2d; a residual of R-046.
6. **Bounds (O-8, the review's R1, X2d-R1).** A file over 50 MiB is skipped. More than 20,000 paths
   to add, more than 512 MiB in them, or a listing over 32 MiB fails the snapshot
   (`too_many_files`, `too_much_data`), but only after one refresh. An index with no stat data
   (seeded from `HEAD`'s tree, or left so by a capture that failed) lists every tracked file as
   changed, so a clean checkout larger than a bound failed every capture. When a listing passes a
   bound, command 5a runs once (`update-index -q --unmerged --ignore-missing --ignore-submodules
   --refresh`, 120 s) and both listings are made again; the bounds are judged on the second. It
   runs only then: under the bounds the add fills a `HEAD`-seeded index itself, which is what
   writes a borrowed object the repository lost into the store (R-044). Each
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
11. **A file truncated while git reads it (Z2d-2, X2d-A6, X2d-A11, X2d-R12).** Git dies with SIGBUS and no
    message (V2d-12: 7 to 9 runs of 10), leaving `index.lock` and temporary object files, and the
    system kept a core dump of git's memory. So: the Linux head sets a core-file limit as its
    first statement (0 when this was decided; one byte since 2026-12-23, feature 0040, AC-13), inherited by every child (test runs, the harness and the other head do not set
    it); git ended by a signal (an exit code of 130 or more) during a capture is `tree_changing`;
    every capture first sweeps `*.lock`, `tmp_obj_*` and `tmp_pack_*` under the thread's folder (a
    capture only, not a diff: the review's R10). When the limit could not be set, the head logs one
    fixed warning, 2303, written in `Saffron.Platform.Linux` so that it has a test (infosec F-8).
    The limit of 0 did not keep everything out: with it the system journal still recorded the crash
    (V2d-19: the dead git's command line), and the re-audit found the entry also keeps its
    environment, working directory, open files and memory map. The environment holds the config
    pairs and the private index's path. Offered to the owner and not adopted: the limit per call instead of per process; and
    `core.bigFileThreshold=32k` on capture calls, which turns the crash into a clean failure but
    puts every blob over 32 KB into a new pack per call.
12. **The runtime's leftovers (D-12, X2d-B17).** `IProvider.TidyAsync(SessionDataRef)`: before a
    catch-up capture the engine asks the adapter to run a cut-short turn's pending tidy-up, so the
    CLI's placeholder files are not recorded as changes. The adapter deletes the pending record once
    it has run it. A tidy-up that throws does not stop the snapshot.
13. **Never logged (D-28).** A path, a file name, a branch, a ref name, a commit or tree id, git's
    output, a config value, a filter driver's name. Logs carry the thread id, counts, codes, kinds
    and milliseconds (ids 1068 to 1071, 6006 to 6009).
14. **Cost (Z2d-8).** Measured on git 2.53.0 with a warm cache (V2d-13): an unchanged tree 26 ms on
    1,402 files and 131 to 135 ms on 100,001; ten changed files 39 ms and 158 to 182 ms. Files
    written in the same second as the seed are read again at every capture until the private index
    is next written a second later (about 400 ms more on the large tree); nothing is built for it.

## Rationale

The tree is the agent's ground, as the repository was in 0028, so the same rule is applied one step
further: nothing in the tree chooses what git opens or runs. Attributes are unset by the one file
that outranks them, with config pairs behind; Saffron looks at every path before git stores it; a
folder is never handed over. The refresh is the one place where that rule gives way, to a read that
stores nothing, because without it one large clean checkout turned recording off for good. Byte-exact content is what makes that possible without running the user's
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
  bound is not recorded, so not shown and later not restorable; a user's `info/exclude` kept as a
  link loses its patterns in Saffron's snapshots only, and what it ignores is recorded (X2d-R4); a
  user's settings in their global git config, other than the excludes file, play no part in a
  snapshot (X2d-R3); a first turn on a very large tree
  can start late; edits made by the user, or by another thread in the same checkout, during a turn
  look like the thread's; what the user changed while the app was closed lands in the caught-up
  round.
- **Risks:** R-045 (who changed it cannot be told), R-046 (unsandboxed git reading an agent-written
  tree; its residuals, among them the refresh's unvetted read, a FIFO named `.gitignore` and what
  the journal keeps of a crash; the `lstat` then `open` race accepted for 2d by
  [0036](0036-exception-slice-2d-residual-security-risks.md)), R-047 (what is not recorded, and an
  exclude file that is not honoured), R-049 (a snapshot delays a turn), R-051 (git 2.53.0 only; no
  version gate). Not verified: the floor git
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
