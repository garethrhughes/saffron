# 0001 — Privacy impact assessment: Architecture plan

**Feature:** [0001](../features/0001-slice-1-shell-and-streaming-thread.md) (slice 1) · **Proposal:** [0001](../proposals/0001-architecture-plan.md)
**Date:** 2026-11-30
**Author:** Architect Agent
**Screening answers that triggered it:** 1, 2, 3, 4, 5

This assesses a plan, not code. No application code exists, so no row below can name a source
file yet. Each claim names the section of the proposal that specifies it, and the slice that
builds it must replace that with a file and line here and in
[`data-inventory.md`](data-inventory.md). Saffron has no accounts, no server and no operator: the
only person whose data it holds is the person running it, plus people who appear in what that
person works on (authors in a repository, correspondents in email).

## What changes

Saffron starts keeping a local record of every thread: the task text, the conversation, what each
tool was given and returned, command output, and later the email an agent reads and drafts. To run
an agent it sends that thread's instructions, messages and tool results to Anthropic, and later to
the services and MCP servers the user connects.

## Data

Sources are sections of [proposal 0001](../proposals/0001-architecture-plan.md); "data folder" is
the per-user folder named in its section 7. Nothing is stored outside the user's machine by
Saffron. The slice column says when the row first becomes real.

**Slice 1 (condition 2), 2026-11-30.** The rows slice 1 makes real now name the file that will
hold the code and the test that will prove the deletion, from
[feature 0001](../features/0001-slice-1-shell-and-streaming-thread.md) (its section 3 for the
store, 3.5 for deletion, 4 for the CLI, 5 for the keychain). None of those files exists yet, so
each is a planned path, not evidence: the engine workstream replaces it with a file and line when
the code lands, and until then the matching inventory rows stay `unverified`. "AC" numbers are
that document's acceptance criteria.

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| Project path and name | internal | proposal §7; slice 2 | Find the folder a thread works in | the user; agents the user runs | `saffron.db` in the data folder, on the user's machine | Until the project is removed from Saffron | OS account and disk encryption; paths are logged relative to the project only |
| Thread title, task text, per-project draft | confidential | slice 1, planned: `src/Saffron.Storage.Sqlite/Migrations/0001_initial.sql` (tables `thread`, `draft`); `src/Saffron.Core` thread service | The thread itself | the user; the provider, as part of a run | `saffron.db` | Thread: until it is deleted (`IThreadService.DeleteAsync`; test `Delete_removes_everything_the_thread_owned`, AC-15). Draft: until it is sent or emptied; it belongs to no thread | OS account and disk encryption; the data folder is created 0700 and the database 0600 on Linux; never logged |
| Events: messages, tool inputs and results, approvals, denials, overrides, timestamps | confidential | slice 1, planned: `0001_initial.sql` (tables `event`, `message_in_flight`). Slice 1 writes `message`, `step_started`, `step_finished`, `usage` (token counts and durations per turn), `state_changed`, `error`; tool, approval and override events are slice 2 | Draw the thread, replay after a failure, audit what was approved | the user; the provider, as conversation context | `saffron.db`. No blobs in slice 1; large payloads in `blobs/` from slice 2 | Until the thread is deleted: the foreign keys cascade from `thread` (AC-15) | As above; never logged. The event log panel shows sizes and names, not text |
| Settings: the last opened thread; whether the provider last accepted the token, and when | internal | slice 1, planned: `0001_initial.sql` (table `setting`, keys `workspace.selection` and `provider.<id>.auth`). New in slice 1; not in the proposal | Reopen where the user was; show "Token rejected" after a restart | the user | `saffron.db` | The selection is cleared when its thread is deleted (AC-15); the auth state is replaced when a token is saved or removed | As above |
| Returned JSON and summary of each step | confidential | proposal §8, §11; slice 3 | Status marks, workflow conditions, the report | the user; later steps of the same thread; the provider | `saffron.db` | Until the thread is deleted | As above |
| Command output and terminal scrollback | confidential | proposal §9; slice 2 (output), slice 7 (scrollback) | Show what a command did | the user; the agent that ran the command | Output in `blobs/`; scrollback in memory only, capped at 10,000 lines a tab | Output until the thread is deleted; scrollback until the app exits | Never logged (`AGENTS.md` rule) |
| File contents and diffs of the project, including authors' names and emails in git history | confidential | proposal §8, §11; slice 2 | The agent's work; the diff panel | the user; the agent; the provider, for what a tool reads | The project folder and worktrees; shadow snapshot commits in the project's own git store | Worktree removed on request with the thread; shadow refs deleted with the thread | Saffron adds no copy outside the repository and the data folder |
| Provider session transcripts and other files written by the Claude Code CLI. Spike S3 found the transcript is a full second copy of the conversation, including the system prompt, and that the CLI can also write task output under `/tmp/claude-<uid>/` | confidential | slice 1, planned: `src/Saffron.Providers.ClaudeCode` (`DeleteSessionDataAsync`); spikes/s3-cli/RESULT.md part (f) | Resume a run after a failure | the user | `provider/claude/threads/<threadId>/` in the data folder, one folder per thread; possibly `/tmp/claude-<uid>/` | Until the thread is deleted: the thread's folder is removed whole, and folders under `/tmp/claude-<uid>/` named for the thread are removed (AC-15, manual check M4). The `/tmp` part is unverified with tools off | Kept inside Saffron's data folder, not the user's `~/.claude`; the folder is created 0700 |
| The thread's working folder | confidential | slice 1, planned: `src/Saffron.Core` thread service. Empty in slice 1 (the agent has no tools) | The folder the CLI runs in | the user; the agent child process | `scratch/<threadId>/` in the data folder | Until the thread is deleted (AC-15) | Created 0700 |
| Claude token (subscription token first, API key second) | confidential | slice 1, planned: `src/Saffron.Platform.Linux/Secrets/LibsecretSecretStore.cs`; `src/Saffron.Core/Secrets/ISecretStore.cs`. Windows and macOS have a store that refuses every call until slice 9 | Authenticate to the provider | the user; the agent child process, in its environment | OS keychain only (Linux: Secret Service, attributes `service=saffron`, `kind=claude-token`, `id=default`) | Until the user disconnects (`IProviderSettings.DisconnectAsync` deletes the item, AC-19) or replaces it | Keychain; never in a file, log, event or argument list; test `A_seeded_token_is_found_nowhere_but_the_child_environment` (AC-14) and manual check M3 |
| Connection credentials and MCP environment values | confidential | proposal §8, §10; slice 5 and 6 | Authenticate to GitHub, Google and MCP servers | the user; the server process that needs the value | OS keychain only | Until the connection is removed | As above |
| Connection definitions (which services, which tools are Off, Ask or Allow) | confidential | proposal §7; slice 6 | Configure connections | the user; anyone the project is shared with, if the file is checked in | `.saffron/connections.yml`, without secrets | Until the user deletes it | No secret is written to it |
| Agent, skill, workflow and schedule files | internal | proposal §7; slice 3 | Definitions | the user; anyone the project is shared with | `.saffron/` in the project, `~/.saffron/` | Until the user deletes them | None needed |
| Reports | confidential | proposal §11; slice 4 | One Markdown summary of a run | the user; anyone the project is shared with, if checked in | `.saffron/reports/` | Until the user deletes them | A one-time offer to add the folder to `.gitignore` (proposed, D-11) |
| Email read, drafted and sent, with correspondents' names and addresses | pii | proposal §7, §8; slice 10 | Reply to email with the user's approval of the exact text | the user; the provider, for the thread that handles it; Google, which already holds it | Events of that thread in `saffron.db` | Until the thread is deleted | Never logged; nothing is sent without the user approving the exact text (settled rule) |
| Log lines: state changes, step boundaries, exit codes, durations, sizes, thread, run and step ids, timestamps. From slice 1 also: the CLI's version and built-in plugin names, token counts per turn, the kind and code of a failure, the outcome of each keychain call | internal | slice 0: `src/Saffron.Platform/Logging/SaffronFileLogging.cs`. Slice 1, planned: `[LoggerMessage]` classes in `Saffron.Core`, `Saffron.Storage.Sqlite`, `Saffron.Providers.ClaudeCode` (feature 0001 §4.6) | Diagnose Saffron itself | the user | `logs/` in the data folder | 14 daily files (D-11, ADR 0014). Deleting a thread does not remove log lines that carry its id | No task text, tool input or output, file contents, email, terminal contents or secrets; no line of the CLI's output; no absolute path (AC-14) |
| Pre-migration copy of the database | confidential | slice 1, planned: the migration runner in `src/Saffron.Storage.Sqlite`. The first one is taken by the first migration after `0001`, so slice 1 builds the mechanism and takes no copy | Roll back a failed migration | the user | `saffron.db.pre-migration` in the data folder | Until the first successful start after the migration. It still holds threads deleted since it was taken | Same as the database |

## Necessity and proportionality

- **Why this data:** the thread view is drawn from the event log and a failed run resumes from it;
  without it there is no history, no retry and no record of what the user approved. The provider
  must receive the conversation to run the agent.
- **What less would do:** logs carry ids, sizes and durations and no content. Terminal scrollback
  is memory-only. Email content is kept only inside the thread that handled it. Text deltas are
  not stored as rows, only the finished message. There is no telemetry and no crash reporting.
- **Alternatives considered and rejected:** keeping history under `.saffron/` in the project
  (rejected: confidential data would be one `git add` from being shared); a hosted backend
  (rejected by the project's posture: everything runs on the user's machine); leaving the CLI's
  session files in the user's `~/.claude` (rejected: Saffron could not delete them with the
  thread).

## Transparency

Where the user is told, and the exact change needed in this PR (quote the new wording):

- In the UI: the Providers screen already carries "Kept in your system keychain. Saffron never
  writes it to a file or a log." and Connections carries "Saved in .saffron/connections.yml
  without secrets. Tokens stay in the system keychain." (design frames). Not yet designed, and
  needed before slice 1 ships to anyone but the owner: one line on the Providers screen saying
  that a thread's messages, tool results and the files an agent reads are sent to the provider.
  Proposed wording: "Running a thread sends its messages, tool results and the files the agent
  reads to Anthropic." Also not designed: a line on a thread when a project's own Claude files
  were loaded by the CLI (proposal D-4).
  **Slice 1 (condition 3), 2026-11-30:** feature 0001 builds that sentence, word for word, as a
  line on the provider's card under its Models row, with the provider's name supplied by the
  adapter (its section 6.1 and acceptance criterion AC-20). Where the line sits is still the
  designer's to settle (DQ-14). Slice 1 stays with the owner until the line is in the build and
  risk R-015 (the CLI's built-in telemetry plugin) has been investigated.
- Help or documentation: the root `README.md` should say where history is kept and how to delete
  it, once slice 1 exists. No change in this PR.
- Terms or privacy policy: none exists in the repository. Whether one is needed for public
  releases is the owner's decision.
- Changelog: nothing user-visible ships with this proposal, so no entry.

This PR changes documents only. No user sees new behaviour from it, so there is nothing to tell
yet; the wording above is a condition on slice 1.

## User rights

- **See it:** yes. The thread view and the Stages view show everything stored for a thread; the
  files under `.saffron/` are plain text.
- **Export it:** definitions and reports are already files. There is no export of a thread's
  history in the plan. Open item; the database is a local SQLite file the user owns.
- **Correct it:** the event log is append-only by design, so history is not edited. Definitions
  and drafts are editable.
- **Delete it:** deleting a thread must delete its rows, blobs, run folder, provider session files
  and shadow snapshot refs, and offer to remove its worktree (proposal §7). **No code exists, so
  none of this is "covered" yet.** The slice that adds each store adds the deletion and a test
  for it, and cites the line here. **Slice 1, planned (feature 0001 §3.5):** deleting a thread
  stops its run, deletes its database rows, its working folder, the CLI's folder for it and any
  folder the CLI named for it under `/tmp/claude-<uid>/`; one test fails if any of those is
  skipped (AC-15) and a manual check searches for a canary phrase afterwards (M4). Disconnecting
  the provider deletes the keychain item (AC-19). Still not built and not covered: project
  removal, blobs, run folders, shadow refs, worktrees. Removing a project, disconnecting a provider or connection
  (deletes the keychain item) and uninstalling (the data folder is left behind unless the user
  removes it) each need the same treatment. There is no account to delete.

## Harms to individuals

Harm to the people the data is about, not to the company.

| Harm | Likelihood | Severity | Mitigation |
|---|---|---|---|
| Exposure to the operator (what they can now see) | Not applicable | Not applicable | Saffron has no operator and no server; nothing leaves the machine except calls the user's own run makes |
| Exposure to the provider: task text, file contents, command output and email of a thread reach Anthropic | High (it is how a run works) | Medium | Only the threads the user runs; tool access is granted per agent and gated per thread; the user is told (Transparency) |
| Re-identification or linking across records | Low | Low | One user, one machine; ids are local and never sent as identifiers |
| Inference from metadata (what ids, sizes, timing or relationships reveal) | Low | Low | Logs hold ids, sizes and durations locally only; no telemetry |
| Profiling | Low | Low | No profile is built. Reports and step summaries describe a run, not a person; the planned email reader summarises one message for one reply |
| Third parties in the user's data: correspondents in email, authors in git history | Medium | Medium | Email is kept only in its thread and never logged; nothing is sent without the user approving the exact text; deleting the thread deletes it |
| Insider access (cloud console, database, logs) | Not applicable | Not applicable | No hosted component. Another user of the same OS account, or anyone with the unlocked disk, can read the data folder |
| A leak of this data | Medium | High | Secrets are in the OS keychain only. The rest relies on the OS account and disk encryption; the database is not encrypted by Saffron. An agent that runs commands could read the token from its environment (proposal S3(e)), and a checked-in `.saffron/reports/` could publish run content |
| A project steering a run without the user seeing it (a project's own Claude files loaded by the CLI) | Medium until S3(d) | Medium | Isolation flags; proposal S3(d) and D-4; slice 2 does not start until both are settled |

## Confidentiality checks

Saffron makes no zero-knowledge or client-side-encryption claim. Its guarantees are the settled
rules in `AGENTS.md`: secrets only in the system keychain; never log a token, a credential, an
email body or a terminal's contents; an email is never sent without the user approving the exact
text; no telemetry.

- Does any user content, or anything derived from it, reach a place the project says it must not
  (the server, a log, an audit row, an error, a processor)? No by design: logs carry no content
  (proposal §12) and there is no server. Content does reach the provider, which the project
  intends. Not yet shown by code or test.
- Do ids, sizes, counts, timing or relationships reveal content, and how much? Log lines show that
  a thread ran, when, for how long and how large its payloads were, on the user's own disk only.
- Are derived values (embeddings, vectors, summaries, search indexes) treated with the same
  protection as the content they come from? Step summaries and returned JSON sit in the same
  database as the events. Reports are the exception: they are files in the project and can be
  checked in. No embeddings or search index are planned.
- Is anything new decrypted or readable outside where it already was? The token is placed in the
  environment of the agent child process. Project files an agent reads are sent to the provider.

## Processors and transfers

All new, because nothing existed before.

- **Anthropic:** receives the instructions, messages, tool inputs and results of each run, through
  the Claude Code CLI on the user's machine, under the user's own subscription or API key. Region
  and retention: `unverified` until Anthropic's documentation is cited.
- **GitHub** (slice 5): receives what the user pushes and the pull request text, under the user's
  own account.
- **Google** (slice 10): Gmail and Calendar under the user's own account; it already holds the
  mail.
- **MCP servers the user adds** (slice 6): receive the tool calls an agent makes to them. Saffron
  cannot know where they run.
- **Later providers** (Amazon Bedrock): not built; a change to this document when one is.

Whether a call crosses a border depends on where the user is and where each service runs. Saffron
adds no hosting of its own.

## Applicable regimes and lawful basis

legal review needed

## Residual risk and decision

- **Residual risk:** the database and blobs are protected only by the OS account and disk
  encryption; the provider receives thread content by design; the subscription token may be
  readable by commands an agent runs; a project's own Claude files may reach a run; reports can be
  checked in; no thread export exists; processor region and retention are unverified. Register
  rows, written 2026-11-30: R-010 (local data not encrypted by Saffron), R-005 (token readable by
  agent commands), R-004 (a project's Claude files reaching a run; closed 2026-11-30 after spike S3(d), D-4 closed), R-011 (reports
  checked in), R-013 (no export; processor region and retention uncited), R-006 (the subscription
  path in a public build; deferred). R-001 is unrelated to personal data.
- **Decision:** proceed with conditions
- **Conditions:** (1) the owner fills "Applicable regimes and lawful basis" and reviews this
  document; (2) each slice that adds a store replaces the proposal references in the Data table
  and the data inventory with a file and line, and adds a tested deletion path; (3) slice 1 does
  not go to anyone but the owner without the Providers wording in Transparency; (4) slice 2 does
  not start until proposal spike S3(d) has a result and, if it failed, D-4 is answered; (5) the
  risks above get register rows when the proposal's ADRs are written; (6) the email slice revisits
  this document before it is built.
- **Decided by:** the Architect Agent, on Gareth Hughes's behalf, pending their review
  (2026-11-30). Confirmed by Gareth Hughes, 2026-11-30: "PIA is fine". On the regimes field:
  "Leave it as legal review needed, that's fine".

## Review

**Review by:** the next release, or 12 months from the date above, whichever is sooner;
or earlier when the data in the table changes. Specifically: when slice 1 lands (first real
store), when D-4 is answered, and before the email slice.
