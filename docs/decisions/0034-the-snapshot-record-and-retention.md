# 0034 — The snapshot record: the `git_snapshot` table, the `snapshot` event, kept until the thread is deleted

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: on record (ADR 0042), and points 3 and 5 by the owner ([owner review](owner-review-2026-12-03.md), items 8 and 7). Earlier: Accepted on record (ADR 0042), 2026-12-03 except point 3 (the `snapshot` event, item 8) and point 5 (kept with no cap, item 7), which are for the owner: see the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect while designing slice 2d (O-13, D-13, D-14, D-26), by
the engine developer at step 0 (X2d-0-5) and by developers A and B while building (X2d-A13, X2d-B4,
X2d-B9, X2d-B19, and stream B's "as built" of section 7.2), and **pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes said "Continue with 2d" on 2026-12-01. That is permission to design,
build and review without stopping, not an answer to any point below. Every point is pending review.
**Amends / Supersedes:** amends [0005](0005-app-data-sqlite-and-saffron-files.md) and
[proposal 0001 §7](../proposals/0001-architecture-plan.md#7-app-data), whose schema draws
`GIT_SNAPSHOT(thread_id, seq, commit_sha, step_execution_id)`: built as `git_snapshot`, keyed by
thread and `n`, with `commit_id` and the columns below (migration `0005_git_snapshots.sql`). Amends
[0011](0011-thread-model.md): the `snapshot` event kind it lists gets its payload, has a failed
outcome, and is not an item of the thread.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (`git_snapshot` is a new row, internal:
commit and tree ids, the checkout's `HEAD` then, times, counts; the Events row gains the `snapshot`
event; kept until the thread is deleted; feature 0005 section 16) · **Risks:** R-043 and R-048
raised; all pending the owner
**Proposal:** none; feature [0005](../features/0005-slice-2d-snapshots-and-diff.md) sections 7 and
11.2, AC-2, and section 15 (step 0, streams A and B as built)

## Context

AC-2 asks for a `snapshot` event with the number and the commit for every snapshot, and for a
thread's snapshots to be there after a restart. The plan's schema draws a `GIT_SNAPSHOT` table with
four columns, and [0011](0011-thread-model.md) lists `snapshot` among the event kinds without a
payload. The comparisons of [0033](0033-the-diff-and-its-bounds.md) need each snapshot's kind and
whether an attempt failed before it; the panel needs what was left out. Something must also say how
long a second copy of the user's changing files is kept.

## Options Considered

### Option A — A typed table keyed by thread and number, with the event beside it
- **Summary:** one row per written snapshot; one event per written or failed attempt.
- **Pros:** rows go with the thread by cascade; the diff reads rows, not events; a failure is in the
  audit trail without a row.
- **Cons:** two names differ from the plan's drawing.

### Option B — The plan's four columns as drawn
- **Cons:** `seq` already means an event's number; a SHA-256 repository's commit id is not a SHA;
  the kind, the gap and the skip counts would have to be read back out of events.

### Retention: until the thread is deleted (O-13 a), or a cap by age or size (O-13 b)
- A cap makes an old round's diff, and later its restore point, disappear. No cap means the store
  only grows.

## Decision

> A written snapshot is one `git_snapshot` row and one `snapshot` event, in one flushed command. A
> failed attempt is an event with a code and no row. Snapshots are kept until their thread is
> deleted, with no cap and no repack.

1. **The table (D-13, X2d-A13).** Migration `0005_git_snapshots.sql`, `STRICT`, shipped with its
   hash as entry 5; the copy of the database taken first is the rollback, as
   [0014](0014-tool-choices-and-rule-overrides.md) says. No existing row changes.

   | Column | Meaning |
   |---|---|
   | `thread_id`, `n` | The key. `n` is 0012's `<n>`, from 0. Deleted with the thread by cascade |
   | `kind` | `baseline`, `late_baseline`, `before_turn` or `after_turn` |
   | `commit_id`, `tree_id` | 40 or 64 hex characters, in the thread's store |
   | `head_commit` | The checkout's `HEAD` then, or null |
   | `step_execution_id` | The turn it brackets |
   | `event_seq` | Its `snapshot` event |
   | `gap` | 1 when an attempt failed since the snapshot before |
   | `skipped_large`, `skipped_nested`, `skipped_other` | Counts of what the capture left out |
   | `created_at` | To the millisecond, as memory keeps it |

2. **Reading (X2d-B19).** The engine reads a thread's rows once, at load, for every thread whose
   workspace has git folders, and keeps them on the thread. A thread from a 2c database has no
   rows and gets a late baseline ([0032](0032-how-a-snapshot-is-made-and-when.md) point 8).
3. **The event (D-14).** Kind `snapshot`. Payload: `kind`, `outcome` (`written` or `failed`), `n`,
   `commit`, `changed`, `code`, `gap`, and the three skip counts. A field that says nothing is left
   out. Its step is the turn's. It is not an item: the thread view draws no row for it. The event
   log shows `kind`, `outcome`, `n`, the first 12 characters of `commit`, and `code`. No path, no
   file name and no count of files is in the event.
4. **Written together (X2d-B4, X2d-B9).** Git's ref is written first; then the row and the event in
   one flushed command. A row whose write fails is a failed event with `store_write_failed`, and
   its ref is pruned by the next write. A cancelled attempt writes no event. An unchanged tree
   before a turn writes nothing and appends no event.
5. **Retention (D-26, O-13).** Rows, events, the store and the private index are kept until the
   thread is deleted, then all go in every deletion path
   ([0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md) point 7). There is no cap by
   age or size, and nothing is repacked: the store holds loose objects with `gc.auto=0`.

## Rationale

The diff, the panel's notes and the catch-up at start all ask questions of snapshots by number and
kind, so a typed row answers them without parsing events, and the cascade gives deletion for free.
The event stays the audit trail, which is why a failure is an event even though it has no row. The
two renamed columns avoid a clash with a name the store already uses and a word that is wrong for
SHA-256 repositories. Keeping everything until deletion is the small choice for a first slice: a
cap would have to decide which rounds the user may no longer look at, and slice 4's restore points
are not designed yet.

## Consequences

- **Positive:** AC-2 holds as read in feature 0005 section 14: rows and events are read back by a
  second engine on the same file, and a 2c database gains the table through the migration (Storage
  tests). A thread's rows and events were gone after deletion in the live run (14.1 check 8).
- **Negative / trade-offs:** the plan's drawing and the code now differ in two names until the plan
  is corrected; the event log holds commit ids, which mean nothing outside the thread's store; a
  thread kept for months keeps every round's content for as long.
- **Risks:** R-043 (the store is a second copy of changing content, and for My checkout of the
  user's uncommitted and untracked files, secrets included when they are not ignored, for the
  thread's life; a backup of the data folder holds it). R-048 (the store only grows; a repack and a
  cap are later work).

## Related Decisions

- [0005](0005-app-data-sqlite-and-saffron-files.md) (amended), [0011](0011-thread-model.md)
  (amended), [0031](0031-snapshots-live-in-saffrons-own-store-per-thread.md),
  [0032](0032-how-a-snapshot-is-made-and-when.md), [0033](0033-the-diff-and-its-bounds.md),
  [0012](0012-git-snapshots-and-publish.md), [0014](0014-tool-choices-and-rule-overrides.md)
