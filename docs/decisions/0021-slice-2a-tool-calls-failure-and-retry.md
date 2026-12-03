# 0021 — Slice 2a: tool calls recorded on arrival, the Failed card and Retry

**Date:** 2026-12-01
**Status:** Accepted, 2026-12-03: points 1, 5 and 6 on record (ADR 0042); points 2 to 4 by the owner ([owner review](owner-review-2026-12-03.md), item 8). Earlier: Accepted on record (ADR 0042), 2026-12-03 for points 1, 5 and 6; points 2 to 4 (the outcomes, the Failed card and Retry: additions to ADR 0011) are for the owner, item 8 of the [owner review](owner-review-2026-12-03.md). Earlier: Proposed. Taken by the architect and the developer agent while designing and building
slice 2a (D-10, D-11, X-5) and **pending review by Gareth Hughes**. Nothing here has his answer yet.
**Decided by:** pending review.
**Amends / Supersedes:** if accepted, amends [0011](0011-thread-model.md): its last sentence, "A
tool call is durable before it runs, so a retry never repeats a finished one", does not hold in
slice 2a and is restored by 2b. Adds the `tool_result` outcomes and the Failed state's card and
Retry, which 0011 does not describe.
**Superseded in part by:** [0025](0025-slice-2b-permissions-and-approval.md) (point 1, for every
call the hub decides: `tool_call` and `decision` flushed before the answer; points 2 to 6 stand;
pending review)
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md) (Events row: tool inputs and results
now real) · **Risks:** R-025 raised, Open
**Revised:** 2026-12-01: point 6 (what a breach does to the session) added after the infosec review
of slice 2a (F2) and its second round (C1, N1, N3). Pending review like the rest.
**Proposal:** none; feature [0002](../features/0002-slice-2a-tools.md) sections 4.2, 5.2, 5.3 and
departure X-5

## Context

0011 requires a tool call to be written before it runs. In 2a the CLI runs a call without asking
Saffron (there is no bridge until 2b), so Saffron learns of the call from the stream, possibly after
the tool has started. A turn can now break part-way through a chain of tool calls, and the thread
needs a way to continue. Check V-9 (feature 0002 §9.1) killed the CLI after an Edit and resumed:
the CLI writes a finished call to its own transcript late, so the last call before a kill can be
missing from it and run again on resume.

## Options Considered

### Option A — Record on arrival; Retry resumes the CLI session
- **Summary:** flush `tool_call` when it arrives; on failure show a card; Retry resumes the
  session and lets the CLI's transcript carry what finished.
- **Pros:** buildable without the hub; nothing is sent or recorded twice by Saffron.
- **Cons:** a crash between a tool running and its row leaves a change with no row; after a kill
  the last finished call can run again.

### Option B — Hold tool calls until 2b
- **Summary:** no tools until the hub can answer before a call runs.
- **Cons:** undoes [0019](0019-slice-2-in-four-parts.md)'s order.

## Decision

> In slice 2a a `tool_call` is recorded when the CLI reports it, not before it runs; a broken turn
> leaves the thread Failed with a card offering Retry, which resumes the CLI's session. 2b's hub,
> which answers before the CLI runs anything, restores "durable before it runs".

1. **On arrival** (D-10). `tool_call` is flushed when `ToolCallStarted` arrives; `tool_result`
   is batched and names its call through `ref_seq`.
2. **Outcomes.** `tool_result.outcome` is `succeeded`, `failed`, `denied` or `interrupted`. Core
   closes every call still open as `interrupted` when a turn ends (Completed, Failed or Stopped) and
   at recovery for a thread that was working when the app died, in the same flushed transaction as
   the turn's last event.
3. **The Failed card** (D-11). A turn that ends Failed leaves the thread Failed with a
   `FailureCard` (a projection, not an item): the error kind, whether Retry is allowed, a usage
   limit's reset time, and the count of calls that finished. **Retry from here** is offered for a
   retryable error (disabled until a usage limit's reset); a non-retryable kind shows **Open
   Providers** instead. **Stop the thread** moves Failed to Stopped. Switch provider is not drawn.
4. **Retry.** With a session, a new turn resumes it from the same folders with the note, or the
   fixed text "Continue from where you stopped. Your last tool call may already have run: check
   before repeating a change." (X-5), stored as a `message` with `origin: retry`. With no session,
   a new session with the last user message's text. Saffron sends and records no finished call
   again.
5. **After a kill, the last finished call can run again on resume** (V-9). Saffron does not
   prevent it in 2a; the retry text tells the model to check first, and a repeated call shows as a
   new row.
6. **A breach forgets the session and deletes the CLI's folders** (infosec F2). After a call that
   ran outside the policy, the CLI's transcript holds what the policy should have kept out, so
   nothing may resume it: the adapter tells Core the session is lost (Core forgets the handle, so
   the next message or Retry starts a new session) and, once the process has gone, deletes the
   thread's CLI state folder and its folder under the temp root. The breach is kept apart from the
   reason the process was stopped, so a stop that arrives after it still deletes the folders (C1,
   N1). A breach seen while the CLI answers a stop ends the stream with `TurnBreachedException`
   instead of a plain cancellation; Core records `policy_breach`, not retryable, leaves the thread
   Failed instead of Stopped, and forgets the handle in the same transaction (N3).

## Rationale

The CLI runs a call before Saffron hears of it, so "durable before it runs" cannot be held without
the hub; recording on arrival keeps the log as the record of what was seen. Resuming the session
reuses the CLI's transcript instead of replaying calls, and V-9 showed that transcript can miss the
last call, so the retry text and a visible new row are the cheapest honest response until 2b.

## Consequences

- **Positive:** tool calls survive a restart with their statuses; a broken turn can be continued
  from where it stopped.
- **Negative / trade-offs:** 0011's guarantee is suspended for 2a; Saffron's rows, not the
  database, are the only record of what ran, and they can miss a call. After a breach a thread
  cannot continue its conversation: the next message starts a new session with no memory of the
  earlier turns.
- **Risks:** R-025 (Open): a crash between a tool running and its `tool_call` commit leaves a file
  change with no row, and after a kill the last finished call can be repeated on resume. Reviewed at
  slice 2b's entry, whose hub answers before the CLI runs anything and restores the rule.

## Related Decisions

- [0011](0011-thread-model.md) (amended), [0006](0006-provider-interface-claude-code-cli-first.md),
  [0020](0020-slice-2a-spawn-contract-pin-and-preflight.md),
  [0022](0022-blobs-per-thread.md)
