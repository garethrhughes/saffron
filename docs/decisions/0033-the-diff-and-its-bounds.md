# 0033 — The diff: two snapshots compared in the store, bounded, made safe to draw, sent in batches

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Taken by the architect while designing slice 2d (O-10, the diff half of O-8,
D-10, D-15 to D-18), by the engine developer at step 0 (X2d-0-1 to X2d-0-3), by developers A and B
while building (X2d-A9, X2d-B7, X2d-B8, X2d-B10 to X2d-B13), by the integrating developer
(X2d-I6) and by the developer in review round 1 (X2d-R2, X2d-R9, X2d-R10; the review's R2, R9 and
R10, infosec's F-3 and F-7), and **pending review by Gareth Hughes**. This record describes the
code at `89f3ece`, with the fixes of review round 1 written in (feature 0005 section 14.2).
Infosec's re-audit at that commit: APPROVED WITH EXCEPTION
([0036](0036-exception-slice-2d-residual-security-risks.md)), conditional on these records being
corrected; a confirmation pass is to follow.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to any point below. Every point is pending review.
**Amends / Supersedes:** no decision record. Departs from the plan
([proposal 0001](../proposals/0001-architecture-plan.md)): "a file over 5,000 changed lines starts
collapsed" is not built, because one file is open at a time (D-16). Says how
[0017](0017-performance-budgets.md)'s 20,000-line budget is met; 0017 is not changed. The diff's git
calls run under [0028](0028-saffron-runs-git-against-untrusted-repositories.md) as amended for
store calls by [0032](0032-how-a-snapshot-is-made-and-when.md).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (paths and file contents are drawn for
the user and held in memory for the one open file; not stored again, not sent; no diff reaches an
agent or a provider in 2d) · **Risks:** R-050 raised; R-034 changed; R-045 and R-047 touched; the
condition of [0036](0036-exception-slice-2d-residual-security-risks.md) (c) binds what later slices
do with a diff; all pending the owner
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 5, 8
and 9.1, checks V2d-10, V2d-16, V2d-21 and V2d-23 (13.1), 14.2 (review fixes), and section 15
(step 0, streams A and B as built)

## Context

The diff panel must list what a thread changed and show a file's changes, for the last round or
the whole thread (AC-3), without running any diff or textconv driver a repository or its tree names
(AC-5), with a stated behaviour for binary, very large and very long changes, and without blocking
the UI thread on a 20,000-line diff (AC-6, [0017](0017-performance-budgets.md)). A diff is also
where the user judges what an agent wrote, so text that hides or reorders itself must not mislead
(R-050). The UI may not touch git or the filesystem, and nothing but applying batches runs on the
UI thread.

## Options Considered

### Option A — Plumbing against the store: a list first, then one patch per opened file
- **Summary:** `diff-tree --raw` for the list, `diff-tree -p` for the file the user opens.
- **Pros:** most files are never opened; the first lines show before the rest is parsed; no tree
  attributes and no repository config are read.
- **Cons:** a git call per opened file.

### Option B — The patch for every file at once
- **Cons:** a large change is parsed whole before the first line shows.

### Option C — Rename detection on (O-10 b)
- **Cons:** an R mark no frame draws; the check grows with the square of the files involved.

### Option D — Honour the tree's attributes and the user's diff drivers
- **Cons:** runs programs a repository names (AC-5); a diff differs between machines.

### Option E — A diff library
- **Cons:** the plan's Alternative F stands; no package is added.

## Decision

> A diff compares two of a thread's snapshot commits inside its store, with git plumbing, rename
> detection off and no driver. Every size is bounded and every cut is said with a count. Core makes
> the text and paths safe to draw, and the UI receives a file list and then lines in batches.

1. **The two comparisons (D-10, X2d-B7, X2d-B8).** One function, `SnapshotPairs.For`, so slice 4
   can redefine a round in one place. **This round:** the newest `after_turn` snapshot against the
   snapshot numbered one below it (the before-turn marker when there is one, else the previous
   turn's end, else the baseline). **Whole thread:** the first snapshot against the newest of any
   kind. No such pair is `NoRoundYet`. Two snapshots of one tree are `NoChanges` without asking git.
   "Includes changes made outside this thread" is said on Whole thread only, for a before-turn
   marker not marked `gap`; the gap note on This round only; skip counts are the newer snapshot's.
2. **What is compared (D-15).** Two commits in the store. The list: `diff-tree -r -z --raw
   --no-abbrev --no-renames --no-ext-diff --no-textconv`. A blob's size: `cat-file -s`. One file's
   patch: `diff-tree -r -p -U3 --no-renames --no-ext-diff --no-textconv --no-color --full-index
   --diff-algorithm=myers`, with `--literal-pathspecs`. The store is bare and no work tree is named,
   so no `.gitattributes` from the tree is read; text or binary is git's own look at the content.
   Three locks on AC-5: no tree attributes, the two flags, and a config that is not the
   repository's (V2d-10, with controls).
3. **Rename detection is off (O-10).** A rename is a D and an A. Raw status `A` is drawn A, `D` is
   D, `M` and `T` (a type change) are M; anything else is drawn M and not trusted.
4. **Bounds (D-16, O-8).** In typed options (`GitOptions`, `ChangesOptions`), none in a view.

   | Bound | Value | When it is reached |
   |---|---|---|
   | Files listed | 2,000 | A last row "and N more files", N exact |
   | The list's raw output | 32 MiB | "Too many files changed to list." |
   | A file's size, either side | 1 MiB | Not rendered, with the size; git is not asked for the patch. `core.bigFileThreshold=1m` on diff calls is a second lock |
   | Lines of one file | 20,000 | The first 20,000, then "N more lines not shown", N exact |
   | A patch's output | 8 MiB | The count reads "more than N" |
   | Characters of one line | 2,000 | Cut at its end with `…` |
   | Characters of a path | 2,000 | Cut in its middle with `…`, so the file's name stays |
   | Context | 3 lines | |
   | Time | 10 s a list, 10 s a patch, 5 s a size | The list or the file is `Unreadable`, and the panel says so |

5. **Files that are not rendered.** Binary (a NUL, or over git's threshold), too large, a mode-only
   change, a nested repository entry (mode `160000`), an empty file. A symbolic link shows its text.
   A mode-only change and a `160000` entry are decided from the list's entry and git is not asked
   (X2d-B10).
6. **Reading a patch (X2d-A9).** The parsers take bytes. Modes come from the raw entry; the patch's
   header, which holds the path in git's quoting, is never parsed. A hunk's lines are counted
   against its header, so no line of a file can be read as a header. A hunk header that cannot be
   read is `git_failed`.
7. **Text made safe for display (D-17, X2d-B12, X2d-R2, X2d-R10).** In Core (`DiffText`), for lines
   and for paths. What is hidden is no longer a list of ranges, which missed characters twice: it
   is one rule by Unicode category, `Saffron.Core/Text/HiddenCharacters`, shared with the
   permission card of [0025](0025-slice-2b-permissions-and-approval.md). Drawn as U+FFFD: every
   control and format character, the line and paragraph separators (the GTK4 label broke a row in
   two at U+2028, V2d-23), private-use and unassigned code points, a lone surrogate, the
   characters that draw as nothing though they are letters, marks or symbols (the combining
   grapheme joiner, the Hangul fillers, the Khmer inherent vowels, the Mongolian free variation
   selectors, the variation selectors, the tag block, the braille blank, the object replacement
   character), and a combining mark with nothing before it to sit on. Bytes that are not UTF-8
   become U+FFFD. On a line a tab becomes spaces to the next multiple of 8, and a carriage return
   at the end is dropped (`LineEndingsOnly` says when nothing else differs); in a path a tab is a
   mark. A line over 2,000 characters is cut at its end with `…`; a path over 2,000 is cut in its
   middle, never through a surrogate pair. "Unassigned" is by this .NET's Unicode tables, so a
   character newer than them is drawn as a mark. Not covered: look-alike letters, and spaces that
   are not the plain space.
8. **From git to the UI (D-18, X2d-0-1, X2d-0-2, X2d-B10, X2d-B11, X2d-B13, X2d-R9).**
   `IChangesService` in Contracts, with two streams. `ObserveAsync(thread, scope)` sends the file
   list or the reason there is none, again whenever a snapshot is written, and says when one is
   being taken or failed. A list asked for while a snapshot holds the gate of a thread that already has one is answered at
   once with a first reset that has no file and says a snapshot is being taken, then with the list
   when the gate is free; the Contracts were not changed for it.
   `ObserveFileAsync(thread, scope, fileId)` sends a header once git has answered for the file, then
   lines (the first batch at most 500, later ones at most 2,000, at most 30 batches a second on the
   engine's clock), then the counts, and ends. A file is named by an opaque id made by Core; it is
   honoured only when both its commits are that thread's snapshots, else the file opens as
   `Unreadable` and git is not given it. The UI never sends a path. A `Hunk` line is sent for every
   hunk with git's own text; sentences about a file are written in the UI. Everything runs on the
   thread pool behind the thread's gate; the UI thread only applies batches. Cancelling a stream
   kills a git still running. Nothing is cached across files.
9. **Never logged (D-28, X2d-I6).** A path, a name, a commit id, a line. Logs 1072 and 1073 carry
   the scope, counts, kinds, sizes and milliseconds, inside the thread's id.

## Rationale

Comparing commits in the store means the diff reads neither the work tree nor the repository's
config, so it cannot be steered by either, and the same pair gives the same diff later. A list
first keeps the common case (a handful of files, one opened) to two short git calls (7 ms and 6 ms
measured). Three marks are what the frame draws, and rename detection is the one option whose cost
grows with the change. Making text safe in Core, not in a view, puts it under test and keeps it the
same for every later reader of a diff.

## Consequences

- **Positive:** AC-3, AC-5 and AC-6 hold as read in feature 0005 section 14. Measured at
  integration (V2d-16, twelve runs, printed and not asserted): the first lines of a 20,000-line
  file were painted 15 to 40 ms after it was asked for, against a target of 300 ms; no post to the
  UI thread took more than 33 ms. Through the real engine and git, the first 500 lines of a
  25,000-line file arrived after 24 ms and the 20,000th after 381 ms, in eleven batches.
- **Negative / trade-offs:** a rename shows as a deletion and an addition; a file over 1 MiB is
  never shown; a change beyond a bound is counted, not shown; a name that is not UTF-8 is not in
  the diff at all; a file is read again each time it is opened; the post that resets a 2,000-file
  list was over one 16.7 ms frame in 5 runs of 12.
- **Risks:** R-050 (text that misleads; residual: look-alike letters, a line clipped at the panel's
  edge with no mark, a change beyond the bounds).
  R-034: "reviewed in the diff" now exists, and what the diff does not show (R-047) is not reviewed
  there. R-045: the diff shows what changed, not who changed it. Under
  [0036](0036-exception-slice-2d-residual-security-risks.md) (c), no diff content is handed to an
  agent or a provider until its condition is met. Not verified: `--diff-algorithm=myers` and the
  patch shapes on git 2.35.2; a screen reader; Windows and macOS.

## Related Decisions

- [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0032](0032-how-a-snapshot-is-made-and-when.md), [0034](0034-the-snapshot-record-and-retention.md),
  [0035](0035-the-changes-panel-as-built.md),
  [0036](0036-exception-slice-2d-residual-security-risks.md),
  [0012](0012-git-snapshots-and-publish.md), [0017](0017-performance-budgets.md),
  [0028](0028-saffron-runs-git-against-untrusted-repositories.md), [0008](0008-process-boundaries.md)
