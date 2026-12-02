# 0037 — Applying the 2026-12-01 design answers: what changes outside the UI

**Date:** 2026-12-02
**Status:** Accepted on record (ADR 0042), 2026-12-03. Its three open follow-ups are routine: the delete prompt counts commits on no other branch as the frame says; Download uses the release page of ADR 0009; a dialog blocks window shortcuts. Earlier: Proposed. Taken while building the designer's answers on branch `design-answers-2026-12-01`, and
**pending review by Gareth Hughes**.
**Decided by:** Gareth Hughes asked on 2026-12-02 for the answers to be reviewed and implemented. That is permission to
build them, not an answer to any point below. Every point is pending review.
**Amends / Supersedes:** amends [0011](0011-thread-model.md) (a new error kind, the needs-you list),
[0021](0021-slice-2a-tool-calls-failure-and-retry.md) and feature 0002 §5.3 (Retry during a usage limit),
[0025](0025-slice-2b-permissions-and-approval.md) (who decided is recorded on a call),
[0027](0027-projects-and-worktrees.md) (a worktree start can be cancelled),
[0030](0030-git-guard-refuses-commit-and-publish.md) (a fixed rule's no is **refused**, not **denied**).
**Privacy:** PIA [0001](../privacy/0001-architecture-plan.md): the event payloads gain fields (below). None is a new data
class; a Retry's note is the user's own text, as a message already is.
**Proposal:** none. [DELTA-2026-12-01-design-answers.md](../design/DELTA-2026-12-01-design-answers.md) and its
[review](../design/DELTA-2026-12-01-build-review.md).

## Context

Most of the designer's answers change only the UI. Some can't be drawn without the engine knowing or doing something
new. This record lists those, so the earlier records they amend stay true.

## Decision

1. **Retry is offered during a usage limit** (DQ-18). Before, Retry was disabled and the composer held until the reset
   time (feature 0002 §5.3). Now Retry is enabled at once, and a limit still in force fails the turn again with the same
   card. The card's sentence ends at the reset time.
2. **A no from a fixed rule is `Refused`** (DQ-58), a new `ToolCallStatus`. This covers the git guard, a path outside the
   folder and the git folder. Only the user's answer is `Denied`. Each call records who decided
   (`ToolCallDecision`: allowed once, always allowed, by a thread rule, denied by the user) (DQ-41).
3. **`RunErrorKind.ClosedWhileWaiting`** (DQ-42). It replaces `Interrupted` for a run that Saffron quit, or that was
   killed, while a request waited for the user. Retry asks again.
4. **The workspace sends the threads that need the user, waited-longest first** (items 18 and 19).
   `WorkspaceSnapshot.NeedsYou` replaces the count, which the engine had always sent as 0. Scratchpad threads are
   ordered by latest activity (DQ-19).
5. **A worktree start can be cancelled** (DQ-54). `ThreadStartCancelled` is returned. If git had already made the
   worktree, the engine removes it and its branch.
6. **The delete prompt counts the worktree's uncommitted changes** (DQ-62), from `status --porcelain=v1 -z`; a rename
   counts once. The commits row still counts commits ahead of the base: the frame says "on no other branch", which is
   a different query. That is open for the owner.
7. **The provider card carries more of the adapter's words** (DQ-12, DQ-15, DQ-17, DQ-29, DQ-56). They are the account
   name, the model family, the token setup command, the tested version and the project files. `RuntimeTrust.Blocked`
   is set when the adapter says a failed preflight blocks. The UI names no vendor and matches no adapter code.
8. **Git's path and each base branch's commit time** reach the UI (DQ-53, DQ-48). The path is never logged.
9. **Event payloads.** `tool_result` gains `decision`, and its outcome may be `refused`. `message` gains `note` (a Retry)
   and `model` (a reply's first message). `error` may be `closed_while_waiting`. There is no schema change, and older
   events still read correctly.

## Consequences

- The contracts change; all changes but `WorkspaceSnapshot.NeedsYou` and `DeletionPrompt.UncommittedChanges` are
  additive.
- Feature 0002 §5.3 no longer describes the build for a usage limit.
- Open for the owner: point 6's git query; whether a start-up page should offer Download (it needs the app version
  stored with the data and a release URL); a dialog does not yet block window shortcuts such as Ctrl+Shift+D.
