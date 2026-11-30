# Data inventory

The standing list of data the system holds about the people who use it: what, where,
who can read it, how long it is kept and what deletes it. A privacy impact assessment
([`README.md`](README.md)) builds on this file, and the PR that adds, changes or removes
a row updates it.

**Seeded from the plan, not from code (2026-11-30):** no application code exists. The rows under
"Logs, audit and telemetry", "On the user's device" and "Processors" are what
[proposal 0001](../proposals/0001-architecture-plan.md) and
[PIA 0001](0001-architecture-plan.md) say Saffron will hold. Their Source column names the
proposal section and is marked `unverified`, because no code can show it yet; the slice that
builds each store replaces it with a file and line. Every row cites the file it was
read from. **`unverified`** means the code in this repository could not show it (a cloud
default, a processor's own behaviour, a path not read to the end). It is never a guess,
and it is an open item: before any claim rests on it, read the code to the end and
replace the word with a file and line. This is an engineering inventory, not a legal
record of processing.

**Classes:** `public` / `internal` / `confidential` / `pii` (`AGENTS.md`).

**Where:** everything Saffron stores is on the user's own machine: the app-data folder, the
project folder and the OS keychain. There is no Saffron account, server, cloud region or
operator. Processors' own regions and retention: `unverified` until their documentation is cited.

## What the seeding found

Read these before relying on any "deleted" below. One numbered item per gap between what
the product says and what the code does, each with the file and the risk-register row.

1. No code exists. Every deletion path below is what the plan says will be built; none can be
   relied on, and each needs a test when its slice lands (PIA 0001, condition 2).
2. No export of a thread's history is planned (R-013).
3. The pre-migration copy of the database keeps deleted threads until the next successful start
   (proposal 0001 §7).
4. Slice 1 is specified, not built
   ([feature 0001](../features/0001-slice-1-shell-and-streaming-thread.md), 2026-11-30). The rows
   it makes real now name the planned file and the test for their deletion path, and stay
   `unverified` until that code exists (PIA 0001, condition 2).
5. The Claude Code CLI keeps its own transcript of each conversation, system prompt included, and
   can write task output under `/tmp/claude-<uid>/` (spikes/s3-cli/RESULT.md, part f). Whether
   anything is left there after a thread is deleted with tools off is not known until feature
   0001's manual check M4 is run.
6. Deleting a thread will not remove log lines that carry its id; they age out with the 14 daily
   files (feature 0001 §3.5).

## Account

None. Saffron has no accounts. The user signs in to each provider and connection, which hold
their own account data.

## Content

Held on the user's device only; see "On the user's device".

## Logs, audit and telemetry

No telemetry, analytics or crash reporting (`AGENTS.md`, Posture).

| Record / field | Class | Where | Who can read it | Retention | Deletion path | Source |
|---|---|---|---|---|---|---|
| Log lines: state changes, step boundaries, exit codes, durations, sizes, thread/run/step ids, timestamps. No content, no secrets. As built in slice 0: app version, platform name, theme name, start-up duration, and framework warnings | internal | `logs/` in the data folder (`saffron-YYYYMMDD.log`) | the user | 14 daily files (D-11, ADR 0014), each capped at 50 MB | rolling file limit | `src/Saffron.Platform/Logging/SaffronFileLogging.cs`, `src/Saffron.Core/Diagnostics/LoggingOptions.cs`, `src/Saffron.Core/Diagnostics/AppLog.cs`; run and step lines `unverified`: planned in feature 0001 §4.6 (the CLI's version and plugin names, token counts per turn, failure kind and code, keychain call outcomes; no content, no absolute path) |
| Approvals, denials, overrides and sends, as events of the thread | confidential | `saffron.db` | the user | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §11, slice 2 |

## On the user's device

"Data folder" is `$XDG_DATA_HOME/saffron`, `~/Library/Application Support/Saffron` or
`%LOCALAPPDATA%\Saffron` (proposal 0001 §7).

| Record / field | Class | Where | Who can read it | Retention | Deletion path | Source |
|---|---|---|---|---|---|---|
| Project path and name | internal | `saffron.db` | the user; agents the user runs | until the project is removed | project removal | `unverified`: proposal 0001 §7, slice 2 |
| Thread title, task text, per-project draft | confidential | `saffron.db` (tables `thread`, `draft`) | the user; the provider during a run | thread: until it is deleted; draft: until sent or emptied | thread deletion (`IThreadService.DeleteAsync`; test `Delete_removes_everything_the_thread_owned`); the draft belongs to no thread | `unverified`: planned in feature 0001 §3, `src/Saffron.Storage.Sqlite/Migrations/0001_initial.sql` |
| Events: messages, token counts and durations per turn, state changes, errors, timestamps (tool inputs and results from slice 2) | confidential | `saffron.db` (tables `event`, `message_in_flight`); `blobs/` from slice 2 | the user; the provider during a run | until the thread is deleted | thread deletion (cascade from `thread`; same test) | `unverified`: planned in feature 0001 §3.2 and §3.5 |
| Settings: the last opened thread; whether the provider last accepted the token, and when | internal | `saffron.db` (table `setting`) | the user | until replaced | the selection is cleared with its thread; the auth state is replaced when a token is saved or removed | `unverified`: planned in feature 0001 §3.2 |
| A thread's working folder (empty in slice 1) | confidential | `scratch/<threadId>/` in the data folder | the user; the agent child process | until the thread is deleted | thread deletion (same test) | `unverified`: planned in feature 0001 §3.1 and §3.5 |
| Returned JSON and summary of each step | confidential | `saffron.db` | the user; later steps; the provider | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §8 and §11, slice 3 |
| Command output | confidential | `blobs/` | the user; the agent that ran it | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §9, slice 2 |
| Terminal scrollback | confidential | memory only | the user | until the app exits | none needed | `unverified`: proposal 0001 §9, slice 7 |
| Provider session transcripts and other CLI files (Claude Code CLI): a second copy of the conversation, system prompt included | confidential | `provider/claude/threads/<threadId>/` in the data folder; possibly `/tmp/claude-<uid>/` | the user | until the thread is deleted | thread deletion removes the thread's folder and any folder named for it under `/tmp/claude-<uid>/` (`IProvider.DeleteSessionDataAsync`; same test; manual check M4) | `unverified`: planned in feature 0001 §3.5 and §4, `src/Saffron.Providers.ClaudeCode`; the `/tmp` part is unmeasured with tools off |
| Shadow snapshot commits of a thread's work | confidential | the project's own git store, under `refs/saffron/` | the user | until the thread is deleted | thread deletion removes the refs | `unverified`: proposal 0001 §11, slice 2 |
| Claude token; connection credentials; MCP environment values | confidential | OS keychain only (Linux: Secret Service item `service=saffron`, `kind=claude-token`, `id=default`) | the user; the child process that needs the value | until disconnected or replaced | disconnect removes the keychain item (`IProviderSettings.DisconnectAsync`) | `unverified`: token planned in feature 0001 §5, `src/Saffron.Platform.Linux/Secrets/LibsecretSecretStore.cs` (Linux only; Windows and macOS refuse to store until slice 9); the rest proposal 0001 §10, slices 5 and 6 |
| Connection definitions, without secrets | confidential | `.saffron/connections.yml` | the user; anyone the project is shared with | until the user deletes the file | the user | `unverified`: proposal 0001 §7, slice 6 |
| Agent, skill, workflow and schedule files | internal | `.saffron/`, `~/.saffron/` | the user; anyone the project is shared with | until the user deletes them | the user | `unverified`: proposal 0001 §7, slice 3 |
| Reports | confidential | `.saffron/reports/` | the user; anyone the project is shared with | until the user deletes them | the user | `unverified`: proposal 0001 §11, slice 4 |
| Email read, drafted and sent, with correspondents' names and addresses | pii | events of that thread in `saffron.db` | the user; the provider for that thread | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §7, slice 10 |
| Pre-migration copy of the database | confidential | `saffron.db.pre-migration` in the data folder | the user | until the first successful start after the migration | removed at that start | `unverified`: planned in feature 0001 §3.4; slice 1 builds the mechanism and takes no copy (the first is taken by the first migration after `0001`) |

## Processors

| Processor | What it receives | Region | Retention | Source |
|---|---|---|---|---|
| Anthropic | Instructions, messages, tool inputs and results of each run, under the user's own subscription or API key | `unverified` | `unverified` | `unverified`: proposal 0001 §8, slice 1; Anthropic's documentation not yet cited |
| GitHub (planned, slice 5) | What the user pushes; pull request text | `unverified` | `unverified` | `unverified`: proposal 0001 §16 |
| Google (planned, slice 10) | Gmail and Calendar calls under the user's account | `unverified` | `unverified` | `unverified`: proposal 0001 §16 |
| MCP servers the user adds (planned, slice 6) | The tool calls an agent makes to them | unknown to Saffron | unknown to Saffron | `unverified`: proposal 0001 §8 |
