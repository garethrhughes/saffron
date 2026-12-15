# 0003 — Privacy impact assessment: Thread titles from a small model

**Feature:** [0029](../features/0029-a-small-model-names-each-thread.md) · **Proposal:** none
**Date:** 2026-12-15
**Author:** the `developer` agent, from infosec's review of feature 0029 (H-1)
**Screening answers that triggered it:** 1, 4

## What changes

When a thread starts, up to 4,000 characters of its task go once more to the provider, in a separate call to its small model
(Haiku for the Claude Code adapter), which answers with a short title. The title, derived from the task, replaces the
first-line title in the store and wherever the thread's title is shown.

## Data

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| The task, cut to 4,000 characters, fenced as data after fixed instructions | confidential (whatever the user typed; may hold personal data) | `ThreadTitles.Message` (`src/Saffron.Core/Threads/ThreadTitles.cs:18`), sent by `ThreadEngine.NameAsync` (`src/Saffron.Core/Threads/ThreadEngine.Titles.cs:108`) through `ClaudeCodeProvider.TitleAsync` (`src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:176`) | to ask for a title | the provider (processor), under the user's own credential | Anthropic, `unverified` region | Saffron keeps no copy: the call's folder and CLI state folder are removed when it ends (`ThreadEngine.Titles.cs:142`), and the CLI is told not to keep the session (`--no-session-persistence`). Anthropic's own retention `unverified` | text-only call: no tools, no bridge, no project settings or MCP servers, an empty working folder |
| The thread's title, now written by the model | confidential (derived from the task) | `ThreadEngine.ApplyTitleAsync` (`ThreadEngine.Titles.cs:182`), stored with `SetThreadTitle` (`src/Saffron.Core/Storage/IThreadStore.cs:31`, `src/Saffron.Storage.Sqlite/SqliteThreadStore.cs:869`) | to name the thread in the side panel, header, window title and delete dialog | the user; the provider (it wrote it) | `saffron.db`, table `thread`, column `title`, on the user's machine | until the thread is deleted: thread deletion removes the row (`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs`, test `Engine/DeletionTests.cs:24`) | same as the first-line title it replaces; cleaned to one plain line of at most 60 characters |
| Log event 1249, "Thread title call ended" | internal | `ThreadEngine.Titles.cs` | to see how calls end | the user (local log files) | the app-data log folder | 14 daily files | outcome code, provider machine code or exception type, duration and thread id only; a test checks the task and title never reach the logs |

## Necessity and proportionality

- **Why this data:** the owner asked for a short title in place of the first line (ADR 0070). A title can only be written from the
  task.
- **What less would do:** the task is cut to 4,000 characters, sent once per thread, never on later messages, retries or restarts,
  and kept nowhere by Saffron after the call.
- **Alternatives considered and rejected:** a title made on the machine (first words, keywords) gives the first-line title the
  owner wanted replaced; a local model is not part of the stack.

## Transparency

- In the UI: nothing new is shown; the title simply changes.
- Help or documentation: feature 0029 and ADR 0070.
- Terms or privacy policy: Saffron has none; it runs on the user's machine under their own provider account.
- Changelog: "**Threads get short names.**" in `CHANGELOG.md`: "Claude's smallest model (Haiku) names it in a few words … It sees only the task, with no tools or files."

The task already goes to the same provider and account for the thread's first turn, so the user is not told separately.

## User rights

- **See it:** the title is shown wherever the thread is; the task is the thread's first message.
- **Export it:** no export of a thread exists yet (R-013).
- **Correct it:** Saffron has no rename yet.
- **Delete it:** deleting the thread removes the stored title; deletion also stops a call still out and waits for its folders to
  be removed (`ThreadEngine.Deletion.cs`, `StopNamingAsync`; test `Deleting_the_thread_cancels_the_call_and_a_late_answer_changes_nothing`).

## Harms to individuals

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Exposure to the operator (what they can now see) | Low | Low | No operator: Saffron runs locally. The provider already receives the full task in the thread's first turn |
| A leak of this data | Low | Medium | The title sits in the same database as the task it comes from; nothing new leaves the machine beyond the second copy to the provider |
| Re-identification, inference, profiling | n/a | n/a | A title summarises the task, not the person; nothing is linked or derived about people |
| Insider access | n/a | n/a | No cloud console or shared database |

## Confidentiality checks

- No task text, title or model output reaches a log or an event (test `The_log_says_how_the_call_ended_and_never_the_task_or_the_title`).
- The answer is treated as data: one cleaned line, at most 60 characters.
- The call's folders and the CLI's state for it are removed when it ends, by delete and by quit.

## Processors and transfers

Anthropic, which already receives each run's messages, now also receives up to 4,000 characters of each new thread's task, once,
for its small model. No new processor, region or transfer. Region and retention `unverified` (R-013).

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** a second copy of the task with the provider, under the user's own account; Anthropic's retention is
  `unverified` (R-013).
- **Decision:** proceed
- **Conditions:** none
- **Decided by:** Gareth Hughes, 2026-12-15, asking for the call: "Do a small model call to name the threads instead of just taking
  the first line" ([ADR 0070](../decisions/0070-a-small-model-names-each-thread.md)); this assessment written on their behalf,
  pending their review.

## Review

**Review by:** the next release, or 2027-12-15, whichever is sooner; or earlier when the data in the table changes.
