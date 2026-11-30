# Data inventory

The standing list of data the system holds about the people who use it: what, where,
who can read it, how long it is kept and what deletes it. A privacy impact assessment
([`README.md`](README.md)) builds on this file, and the PR that adds, changes or removes
a row updates it.

**Seeded from the plan (2026-11-30); slice 1 is now read from code.** The rows under "Logs, audit
and telemetry", "On the user's device" and "Processors" began as what
[proposal 0001](../proposals/0001-architecture-plan.md) and
[PIA 0001](0001-architecture-plan.md) say Saffron will hold. The rows slice 1 makes real now cite
the file and line that holds the code and the test for the deletion path (line numbers as of
2026-11-30, after the slice's reviews; `Engine`, `Adapter`, `Store` and `Platform` are the test
projects `Saffron.Engine.Tests`, `Saffron.Providers.ClaudeCode.Tests`,
`Saffron.Storage.Sqlite.Tests` and `Saffron.Platform.Tests`). Rows for later slices still name
the proposal section and are marked `unverified`, because no code can show them yet; the slice
that builds each replaces it with a file and line. Every row cites the file it was read from. **`unverified`** means the code in this repository could not show it (a cloud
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

1. Only slice 1 exists. Its deletion paths below are built and tested; every other one is what the
   plan says will be built, cannot be relied on, and needs a test when its slice lands (PIA 0001,
   condition 2).
2. No export of a thread's history is planned (R-013).
3. The pre-migration copy of the database keeps deleted threads until the next successful start
   (proposal 0001 §7).
4. Slice 1 is built
   ([feature 0001](../features/0001-slice-1-shell-and-streaming-thread.md), 2026-11-30). **No run
   has been made with a real token.** What is said below about the CLI was observed with no token
   (it stops at "not logged in" after its `init`) or read from spike S3's recordings. Nothing the
   CLI sends during a real turn has been measured.
5. The Claude Code CLI keeps its own transcript of each conversation, system prompt included
   (spikes/s3-cli/RESULT.md, part f). With tools off it still makes a folder under
   `/tmp/claude-<uid>/` named for the thread's working directory, and puts about 19 empty
   placeholder files in the working directory itself (observed, no token). Deleting the thread
   removed all of it in that run (manual check M4, no-token thread only); after a real conversation
   it is `unverified`.
6. Deleting a thread does not remove log lines that carry its id, its run ids and its step ids;
   they age out with the 14 daily files (`src/Saffron.Core/Threads/ThreadEngine.cs:924` onward).
7. "Deleted" means removed from Saffron's files, not scrubbed from the disk. Deleted rows are
   zeroed in the database file and the write-ahead log is truncated after a thread delete
   (`src/Saffron.Storage.Sqlite/SqliteConnections.cs:10`,
   `src/Saffron.Storage.Sqlite/SqliteThreadStore.cs:448`). Truncating a file and deleting a folder
   free disk blocks without overwriting them. An emptied draft's earlier text can stay in
   write-ahead-log frames until a later checkpoint (a thread delete or a clean close).
8. A thread delete whose folder removal fails, or is cut short by a kill, leaves the CLI's
   transcript on disk with no thread shown for it until the next start, which removes it
   (`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:34`).
9. The CLI has its own telemetry and error reporting. Saffron switches them off with three
   variables and checks the CLI's `init` line on every turn; see "Processors". That is observed
   with no token only.
10. Slice 2a is built ([feature 0002](../features/0002-slice-2a-tools.md), section 13; branch
   `slice-2a-tools`, 2026-12-01; line numbers as of that date). File tools run in Scratchpad
   threads: tool inputs and results, file contents included, are stored as events and blobs, and
   the files the agent writes stay in the thread's folder until the thread is deleted. Every tool
   run so far was recorded with the CLI's own login or with no token, not with the owner's token
   under Saffron (manual checks M-A1 to M-A4 not run), so the contents after a real tool run are
   `unverified`. Command output stays unbuilt (2a offers no command tool). After the slice 2a
   infosec review (2026-12-01; line numbers re-cited after its fixes): tool names reach the log
   only from a known list; the working folder's fence is the CLI's and Saffron detects an escape
   after the fact; deleting a blob or a written file unlinks it and does not scrub it; the CLI's
   transcript now holds tool results, and a policy breach forgets the session and deletes it.

## Account

None. Saffron has no accounts. The user signs in to each provider and connection, which hold
their own account data.

## Content

Held on the user's device only; see "On the user's device".

## Logs, audit and telemetry

No telemetry, analytics or crash reporting (`AGENTS.md`, Posture).

| Record / field | Class | Where | Who can read it | Retention | Deletion path | Source |
|---|---|---|---|---|---|---|
| Log lines: state changes, step boundaries, exit codes, durations, sizes, thread/run/step ids, timestamps. No content, no secrets. As built: app version, platform name, theme name, start-up duration; per turn the model alias, token counts, durations, characters of text, failure kind and code; the CLI's version, built-in plugin names and exit code; byte counts of the CLI's standard error; the outcome and duration of each keychain call; counts from the start-up sweep; the id of a deleted thread. From slice 2a: tool names (only names on the known list; any other as `other (N characters)`, infosec F6), effects, verdicts, outcomes, input and output sizes, blocks omitted, how long a call was open, blob sizes, a policy breach's tool and verdict, runtime and preflight outcome codes, version and link-hop count; never a tool's target, input, output, a path, a pattern or a blob hash. From a framework: category, level, event id and exception type only, never its message | internal | `logs/` in the data folder (`saffron-YYYYMMDD.log`), folder 0700, files 0600 | the user | 14 daily files (D-11, ADR 0014), each capped at 50 MB | rolling file limit; a thread's ids stay in these lines after the thread is deleted | `src/Saffron.Platform/Logging/SaffronFileLogging.cs:35`, `:95`, `:110`; `src/Saffron.Core/Diagnostics/LoggingOptions.cs`; `src/Saffron.Core/Diagnostics/AppLog.cs`; `src/Saffron.Core/Threads/ThreadEngine.cs:924` onward; `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:687` to `:734`; `src/Saffron.Core/Secrets/LoggingSecretStore.cs:71`. Tests: `Engine/LifecycleAndRedactionTests.cs:26`, `Adapter/SpawnContractTests.cs:138`, `Platform/SaffronFileLoggingTests.cs:77`, `:107`; slice 2a: `src/Saffron.Core/Threads/ThreadEngine.cs:1307`, `:1310`, `src/Saffron.Core/Storage/BlobStore.cs:101`, `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:676` to `:688`, `src/Saffron.Providers.ClaudeCode/Runtime/RuntimeResolver.cs:152`, `src/Saffron.Providers.ClaudeCode/Runtime/Preflight.cs:221`, `src/Saffron.Core/Providers/ToolNames.cs:11`; tests `Engine/ToolEventTests.cs:252` `A_tool_name_core_does_not_know_is_logged_as_other_and_its_length`, `:274` `No_tool_content_reaches_a_log`, `Adapter/ToolTurnTests.cs:200`, `No_tool_content_reaches_the_log` |
| Approvals, denials, overrides and sends, as events of the thread | confidential | `saffron.db` | the user | until the thread is deleted | thread deletion | Denials are real from slice 2a, as `tool_result` events with outcome `denied` (Events row). Approvals, overrides and sends: `unverified`, proposal 0001 §11, slice 2b and later |

## On the user's device

"Data folder" is `$XDG_DATA_HOME/saffron`, `~/Library/Application Support/Saffron` or
`%LOCALAPPDATA%\Saffron` (proposal 0001 §7).

| Record / field | Class | Where | Who can read it | Retention | Deletion path | Source |
|---|---|---|---|---|---|---|
| Project path and name | internal | `saffron.db` | the user; agents the user runs | until the project is removed | project removal | `unverified`: proposal 0001 §7, slice 2 |
| Thread title, task text, per-project draft | confidential | `saffron.db` (tables `thread`, `draft`) | the user; the provider during a run | thread: until it is deleted; draft: until sent or emptied | thread deletion (`IThreadService.DeleteAsync`, `src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:167`; test `Engine/DeletionTests.cs:20` `Delete_removes_everything_the_thread_owned`); the draft belongs to no thread and is removed when sent or emptied (`Engine/WorkspaceTests.cs:38`) | `src/Saffron.Storage.Sqlite/Migrations/0001_initial.sql:10`, `:44`; `src/Saffron.Core/Threads/ThreadEngine.cs:336`; `src/Saffron.Core/Workspace/WorkspaceService.cs:120` |
| With each thread: the alias of the model it runs on, and the provider's session handle (a UUID Saffron chose, which names the CLI's transcript file) | internal | `saffron.db` (`thread.model_alias`, `thread.provider_session`) | the user; the provider (it is the session's own id) | until the thread is deleted; the handle is forgotten earlier if the provider no longer has the session | thread deletion (same test); `Engine/TurnTests.cs` `When_the_provider_has_lost_the_session_the_next_message_starts_a_new_one` | `0001_initial.sql:17`, `:18`; `ThreadEngine.cs:609` |
| Events: messages, token counts and durations per turn, state changes, errors, timestamps; the text of a message still streaming. From slice 2a, `tool_call` and `tool_result`: file paths, the contents read and written, search patterns and matches, the CLI's error text; a payload over 8 KiB in a blob (capped at 4 MiB) | confidential | `saffron.db` (tables `event`, `message_in_flight`; columns `blob_ref`, `ref_seq`); `blobs/<threadId>/<sha256>` in the data folder, folder 0700, files 0600 | the user; the provider during a run | until the thread is deleted | thread deletion (cascade from `thread`; same test). Blobs: the thread's blob folder is removed with it (`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:268`; test `Engine/DeletionTests.cs:20` `Delete_removes_everything_the_thread_owned` writes a blob first and fails if that step is skipped, broken once and seen red 2026-12-01); a blob folder with no thread is removed at start (`ThreadEngine.Deletion.cs:71`; `Engine/DeletionTests.cs:178`). A blob file is unlinked, not overwritten: its content can stay in the disk's free blocks. Rows are zeroed in the file and the write-ahead log truncated: see finding 7 for what that does not cover | `0001_initial.sql:23`, `:33`; `ThreadEngine.cs:433`, `:666`, `:691`, `:737`, `:301`; `src/Saffron.Storage.Sqlite/SqliteConnections.cs:10`; `src/Saffron.Storage.Sqlite/SqliteThreadStore.cs:448`. Slice 2a: `src/Saffron.Storage.Sqlite/Migrations/0002_tool_events.sql:2`, `:3`; `src/Saffron.Core/Threads/EventPayloads.cs:62`, `:68`; `ThreadEngine.cs:965`, `:998`, `:1012` (the event at `:1017`), `:392`; `src/Saffron.Core/Storage/BlobStore.cs:22`, `:25`, `:30`, `:43`; `src/Saffron.Platform/AppPaths.cs:59`; test `Engine/ToolEventTests.cs:129` `Large_payloads_go_to_blobs` |
| Settings: the last opened thread; whether the provider last accepted the token, and when | internal | `saffron.db` (table `setting`, keys `workspace.selection`, `provider.<id>.auth`) | the user | until replaced | the selection is cleared with its thread (same test); the auth state is replaced when a token is saved or removed | `0001_initial.sql:50`; `src/Saffron.Core/Workspace/WorkspaceService.cs:28`; `src/Saffron.Core/Providers/ProviderSettingsService.cs:163` |
| A deletion still to finish: the id of a thread whose rows are deleted, its provider's id and its session handle | internal | `saffron.db` (table `setting`, key `deletion.pending.<threadId>`) | the user | until the thread's folders are gone: at once, or at the next start | removed by the delete itself or by the start-up sweep (tests `Engine/DeletionTests.cs:114`, `:146`) | `src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:24`, `:167`, `:34` |
| A thread's working folder: about 19 to 22 empty placeholder entries the CLI puts there while its scrub variable is on (`.env*`, `package.json`, lock files, `.claude/`, `node_modules/`), and from slice 2a **every file the agent wrote**. The fence is the CLI's own permission handling; Saffron's tripwire sees a call and its result after the tool ran and stops the turn, so it detects an escape, it does not prevent one (R-023, R-027). Writes to the placeholders and to nine version-manager files (`.tool-versions`, `mise.toml`, `.nvmrc`, …) are denied by rule; a placeholder that is not empty, is a link or cannot be read, or any version-manager file, stops the next spawn (infosec F1, C2, N4; R-026). Deleting the folder unlinks the files, it does not overwrite them | confidential | `scratch/<threadId>/` in the data folder, 0700 | the user; the agent child process; the provider, for what a tool reads | until the thread is deleted | thread deletion (same test, which in slice 2a writes a file there through a tool call first); a folder with no thread row is removed at start (`Engine/DeletionTests.cs:178`) | `src/Saffron.Core/Threads/ThreadEngine.cs:427` (made), `:655` (the CLI's working directory); the fence: `src/Saffron.Providers.ClaudeCode/SpawnContract.cs:137`, `:239` (the CLI's), the tripwire `src/Saffron.Providers.ClaudeCode/Tools/ScratchpadToolPolicy.cs:35`, `:135` (Saffron's, after the fact), the placeholder check `src/Saffron.Providers.ClaudeCode/Tools/FolderPlaceholders.cs:52`; the placeholder files: observed with no token, CLI 2.1.332 (feature 0002, V-10) |
| Returned JSON and summary of each step | confidential | `saffron.db` | the user; later steps; the provider | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §8 and §11, slice 3 |
| Command output | confidential | `blobs/` | the user; the agent that ran it | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §9, slice 2b (2a offers no tool that runs a command) |
| Terminal scrollback | confidential | memory only | the user | until the app exits | none needed | `unverified`: proposal 0001 §9, slice 7 |
| Provider session transcripts and other CLI files (Claude Code CLI): a second copy of the conversation, system prompt included (`projects/<slug>/<session>.jsonl`), with `.claude.json`, `backups/` and `plugins/store/`. From slice 2a the transcript also holds every tool call and its result (paths, file contents read and written, matches) | confidential | `provider/claude/threads/<threadId>/` in the data folder, 0700 | the user | until the thread is deleted | thread deletion removes the thread's folder (`IProvider.DeleteSessionDataAsync`, `src/Saffron.Providers.ClaudeCode/SessionFiles.cs:18`; tests `Adapter/PartsTests.cs:167`, `Engine/DeletionTests.cs:20`); a failed or interrupted removal is finished at the next start (`Engine/DeletionTests.cs:114`, `:146`). After a policy breach (infosec F2) the session is forgotten and the thread's CLI folders are deleted at once, so no Retry resumes a transcript holding the breached result; a stop that arrives after the breach no longer cancels the deletion (infosec C1 of the second round: the breach is kept in its own flag) (`src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:455`; tests `Adapter/ToolTurnTests.cs:156`, `:178`); a breach seen while the CLI answers a stop is reported to Core, which forgets the handle in the same transaction as the failure (infosec N3; test `Engine/StoppingMidStreamTests.cs:105`) | `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:492`; `src/Saffron.Providers.ClaudeCode/SpawnContract.cs:97`. `unverified`: the contents after a real conversation (observed with no token only) |
| A folder the CLI makes outside the data folder for each session, with tools off as well: `<slug of the working directory>/<session id>/tasks`. Empty in the no-token run; with tools it holds task output (spike S3) | confidential | `/tmp/claude-<uid>/` | the user | until the thread is deleted | the same call removes every folder under a `claude-*` folder of the temp roots whose name holds the thread id (same tests) | `SessionFiles.cs:18`; observed with no token, CLI 2.1.332. `unverified` after a real conversation |
| The CLI's configuration folder for its version run (resolving the pin; slice 1's probe is removed). No conversation is in it | internal | `provider/probe/` in the data folder | the user | not deleted; it belongs to no thread | none | `src/Saffron.Providers.ClaudeCode/Runtime/RuntimeResolver.cs:123`, `:125`; `src/Saffron.App.Linux/Composition/EngineServices.cs:51`. `unverified`: what the CLI writes there for `--version` |
| The pinned CLI (slice 2a): found path and final target (both contain the user's home folder, so usually the login name), device, inode, size, modification time, version, when resolved, the preflight's outcome and code, and "Use this version anyway" | internal | `saffron.db` (table `setting`, key `provider.<id>.runtime`) | the user (the Providers card shows the paths with the home folder as `~`) | until the next resolution ("Check again"); left with the data folder on uninstall | replaced whole at each resolution; belongs to no thread; never logged (test `Adapter/RuntimeResolverTests.cs:21` checks the log holds no path) | `src/Saffron.Core/Providers/ProviderSettingsService.cs:126`, `:443`, `:605`; `src/Saffron.Core/Providers/ProviderContracts.cs:35`, `:48`; `src/Saffron.Providers.ClaudeCode/Runtime/RuntimeResolver.cs:150` |
| The preflight's folders (slice 2a): `config` and `work` for a no-token CLI run whose only input is the fixed text `Saffron preflight`. No user data | internal | `provider/preflight/` in the data folder, 0700 | the user | for the length of one preflight | deleted at the end of every preflight, passed or failed (`src/Saffron.Providers.ClaudeCode/Runtime/Preflight.cs:94` to `:99`; tests `Adapter/PreflightTests.cs:23`, `:90`, `:151`, `:183`) | `Preflight.cs:67` to `:75`; `src/Saffron.App.Linux/Composition/EngineServices.cs:52`; test `Adapter/PreflightTests.cs:49` (fresh, 0700) |
| Shadow snapshot commits of a thread's work | confidential | the project's own git store, under `refs/saffron/` | the user | until the thread is deleted | thread deletion removes the refs | `unverified`: proposal 0001 §11, slice 2 |
| Claude token; connection credentials; MCP environment values | confidential | OS keychain only (Linux: Secret Service item `service=saffron`, `kind=claude-token`, `id=default`) | the user; the child process that needs the value, in its environment | until disconnected or replaced | disconnect removes the keychain item (`IProviderSettings.DisconnectAsync`; test `Engine/ProviderSettingsTests.cs:170`) | token: `src/Saffron.Platform.Linux/Secrets/LibsecretClient.cs:69`, `:15`; `src/Saffron.Platform.Linux/Secrets/LibsecretSecretStore.cs:67` (existence without the value), `:97`; `src/Saffron.Core/Providers/ProviderSettingsService.cs:189`; `src/Saffron.Providers.ClaudeCode/SpawnContract.cs:71`; tests `Engine/LifecycleAndRedactionTests.cs:26`, `Adapter/SpawnContractTests.cs:138`, `Engine/ProviderSettingsTests.cs:139`, `scripts/secrets/check-libsecret.sh` (Linux only, gnome-keyring only; Windows and macOS refuse to store until slice 9, `src/Saffron.Platform/Secrets/UnavailableSecretStore.cs:13`). The rest `unverified`: proposal 0001 §10, slices 5 and 6 |
| Connection definitions, without secrets | confidential | `.saffron/connections.yml` | the user; anyone the project is shared with | until the user deletes the file | the user | `unverified`: proposal 0001 §7, slice 6 |
| Agent, skill, workflow and schedule files | internal | `.saffron/`, `~/.saffron/` | the user; anyone the project is shared with | until the user deletes them | the user | `unverified`: proposal 0001 §7, slice 3 |
| Reports | confidential | `.saffron/reports/` | the user; anyone the project is shared with | until the user deletes them | the user | `unverified`: proposal 0001 §11, slice 4 |
| Email read, drafted and sent, with correspondents' names and addresses | pii | events of that thread in `saffron.db` | the user; the provider for that thread | until the thread is deleted | thread deletion | `unverified`: proposal 0001 §7, slice 10 |
| Pre-migration copy of the database | confidential | `saffron.db.pre-migration` in the data folder | the user | until the first successful start after the migration | removed at that start | `src/Saffron.Storage.Sqlite/Migrations/Migrator.cs:69`, `:35`; tests in `Store/MigrationTests.cs`. Slice 1 built the mechanism and took no copy; **slice 2a's `0002_tool_events.sql` takes the first real one** (tests `Store/MigrationTests.cs:147`, `:166`). It holds threads deleted after it was taken until the next successful start (finding 3) |

## Processors

| Processor | What it receives | Region | Retention | Source |
|---|---|---|---|---|
| Anthropic | Instructions, messages, tool inputs and results of each run, under the user's own subscription or API key. From slice 2a tool results are real: what Read, Grep and Glob return from the thread's folder. The preflight sends nothing (no token, fixed text only; no internet socket opened under `strace`, feature 0002 V-10) | `unverified` | `unverified` | `src/Saffron.Providers.ClaudeCode/SpawnContract.cs:98` (the CLI is the client); Anthropic's documentation not yet cited. `unverified`: no run with a real token has been observed |
| Anthropic and third parties the CLI reports to (its own usage metrics and error reports) | Intended: nothing. Three variables switch them off on every spawn (`CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC`, `DISABLE_TELEMETRY`, `DISABLE_ERROR_REPORTING`), and each turn fails unless the CLI's `init` reports analytics disabled and no telemetry plugin. Observed with no token: no host contacted with the variables; `api.anthropic.com` contacted once without them. With a token: **not measured** | `unverified` | `unverified` | `SpawnContract.cs:40` to `:42`; `src/Saffron.Providers.ClaudeCode/InitVerifier.cs:55`, `:60`; tests `Adapter/SpawnContractTests.cs:55`, `Adapter/TurnOutcomeTests.cs:79`; the CLI's documentation (data-usage, env-vars) names no hosts; risk R-015 |
| GitHub (planned, slice 5) | What the user pushes; pull request text | `unverified` | `unverified` | `unverified`: proposal 0001 §16 |
| Google (planned, slice 10) | Gmail and Calendar calls under the user's account | `unverified` | `unverified` | `unverified`: proposal 0001 §16 |
| MCP servers the user adds (planned, slice 6) | The tool calls an agent makes to them | unknown to Saffron | unknown to Saffron | `unverified`: proposal 0001 §8 |
