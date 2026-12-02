# 0022 — Blobs are kept per thread, at `blobs/<threadId>/<sha256>`

**Date:** 2026-12-01
**Status:** Accepted on record (ADR 0042), 2026-12-03. Earlier: Proposed. Taken by the architect while designing slice 2a (D-8) and **pending review by
Gareth Hughes**. Nothing here has his answer yet.
**Decided by:** pending review.
**Amends / Supersedes:** if accepted, amends [0005](0005-app-data-sqlite-and-saffron-files.md) and
[proposal 0001 §7](../proposals/0001-architecture-plan.md#7-app-data), whose contents list says
"`blobs/` for large tool and command output, content-addressed" with one store for every thread.
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (Events row; "Delete it" now built
for blobs) · **Risks:** R-010 (more confidential data at rest); none raised
**Proposal:** none; feature [0002](../features/0002-slice-2a-tools.md) sections 4.3, 4.4 and 4.6

## Context

Slice 2a is the first to store tool inputs and outputs, some of them whole files. The plan keeps
large payloads out of the database in one content-addressed `blobs/` folder. Deleting a thread
must delete everything it owned (plan §7), and in a store shared across threads a blob can belong
to several threads at once.

## Options Considered

### Option A — One folder per thread, content-addressed within it
- **Summary:** `<data>/blobs/<threadId>/<sha256 hex>`.
- **Pros:** deleting a thread is one recursive delete; no counts to keep right.
- **Cons:** the same content in two threads is stored twice.

### Option B — One shared content-addressed store (the plan's wording)
- **Summary:** `<data>/blobs/<sha256 hex>` for every thread.
- **Pros:** no duplicates.
- **Cons:** deletion needs a reference count or a sweep, and a mistake in either keeps a deleted
  thread's data or deletes a live one's.

## Decision

> Large payloads are kept per thread at `<data>/blobs/<threadId>/<sha256 hex>`, content-addressed
> within the thread.

- A payload field (`input` or `output`) over 8 KiB of UTF-8 goes to a blob; the event keeps its
  character count, `blob_ref` (the hash) and null in the field. At most 4 MiB is kept per blob; past
  that the event says `*_truncated`.
- Non-text result blocks (images) are counted in `omitted_blocks` and not stored.
- Folders 0700, files 0600. The blob is written (temporary name, flush, rename; an existing hash is
  not rewritten) before the event that names it is queued.
- Deleting a thread removes `blobs/<threadId>/`; the start-up sweep removes a blob folder with no
  thread. A blob hash is never logged.
- Migration `0002_tool_events.sql` adds `event.blob_ref` and `event.ref_seq` (the event a
  `tool_result` completes) and an index on `ref_seq`. It is the first migration to take the
  pre-migration copy.

## Rationale

Deletion is the property the plan cares about most for confidential data, and a folder per thread
makes it one operation that cannot miss a shared reference. A duplicate across threads costs only
disk space, bounded per blob by the cap.

## Consequences

- **Positive:** thread deletion stays one folder per store; a crash between blob and event leaves
  only an unreferenced file in the thread's own folder, removed with the thread.
- **Negative / trade-offs:** no sharing of identical content across threads; nothing reads blobs in
  2a (they wait for the Stages view and "open a tool call").
- **Risks:** R-010: more confidential data at rest, protected by folder and file modes and the
  OS account. The pre-migration copy taken by `0002` holds threads deleted after it until the next
  successful start.

## Related Decisions

- [0005](0005-app-data-sqlite-and-saffron-files.md) (amended),
  [0011](0011-thread-model.md), [0021](0021-slice-2a-tool-calls-failure-and-retry.md)
