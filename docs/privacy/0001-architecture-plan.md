# 0001 — Privacy impact assessment: Architecture plan

**Feature:** proposal [0005](../proposals/0005-saffron-on-the-mac.md) (Saffron on the Mac), [0053](../features/0053-the-mac-sandbox-probes.md) (its probes), [0054](../features/0054-fewer-wasted-commands.md) (planned), [0051](../features/0051-a-check-that-covers-the-project.md), [0049](../features/0049-leave-it-and-come-back.md), [0001](../features/0001-slice-1-shell-and-streaming-thread.md) (slice 1), [0002](../features/0002-slice-2a-tools.md) (slice 2a), [0003](../features/0003-slice-2b-permissions.md) (slice 2b), [0004](../features/0004-slice-2c-projects.md) (slice 2c), [0005](../features/0005-slice-2d-snapshots-and-diff.md) (slice 2d), [0006](../features/0006-slice-2e-command-sandbox.md) (slice 2e), [0007](../features/0007-slice-3a-agent-and-skill-files.md) (slice 3a), [0008](../features/0008-slice-3b-declared-output.md) (slice 3b), [0009](../features/0009-slice-3c-import.md) (slice 3c), [0020](../features/0020-slice-5a-commit.md) (slice 5a: the commit-message draft sends the diff to the thread's provider; the commit carries the user's git identity into their own repository), [0044](../features/0044-slice-7a-the-drawer-and-command-tabs.md) (slice 7a: lines of a command's output that the user attaches to a message go to the thread's provider when they press Send), [0045](../features/0045-slice-7b-your-shell.md) (slice 7b: the user's own shell, held in memory; lines they attach go to the provider) · **Proposal:** [0001](../proposals/0001-architecture-plan.md), [0002](../proposals/0002-saffron-owned-command-sandbox.md) (narrows what a command can read; keeps a command's whole output, up to 4M characters, where the CLI's shortened copy was kept), [0048](../features/0048-selecting-text-across-a-thread.md) (selecting text, built)
**Date:** 2026-11-30
**Author:** Architect Agent
**Screening answers that triggered it:** 1, 2, 3, 4, 5

This began as an assessment of a plan, before any code existed. Slice 1 is now built
(2026-11-30), and the rows it makes real cite a file and line and the test that proves each
deletion. Rows for later slices still name the section of the proposal that specifies them, and
the slice that builds each must replace that with a file and line here and in
[`data-inventory.md`](data-inventory.md). Saffron has no accounts, no server and no operator: the
only person whose data it holds is the person running it, plus people who appear in what that
person works on (authors in a repository, correspondents in email).

## What changes

Saffron starts keeping a local record of every thread: the task text, the conversation, what each
tool was given and returned, command output, and later the email an agent reads and drafts. To run
an agent it sends that thread's instructions, messages and tool results to Anthropic, and later to
the services and MCP servers the user connects.

**Addition, 2026-12-29 ([feature 0049](../features/0049-leave-it-and-come-back.md), section 3):** agents are told the names of the sites on the user's own list of allowed sites, with
every turn, so that they don't ask for the network without need. A name can tell of an employer or a private registry. Only host names go, at most 40: never a path, a user name, a key or another setting. The provider keeps
them as it keeps the rest of a turn. Telling agents the list was accepted by the owner (Gareth Hughes), 2026-12-29 ("Yes to all"). Built 2026-12-29.

**Addition, 2026-12-30 ([feature 0054](../features/0054-fewer-wasted-commands.md), section 4; accepted by the owner, 2026-12-30; built 2026-12-30):** what an agent's commands write to `/tmp` stays on the user's disk, in Saffron's data folder, from one command to the next, for all the thread's agents, until the thread is deleted or Saffron starts again. Before, it was in memory for one command. It can hold anything the project holds. None of it is logged or sent by Saffron. It is on disk at `<data>/tmp/<thread>`, 0700, and a copy put out of the way is deleted at once in the background; what can't be is tried again at the next start.

**Addition, 2026-12-30 ([feature 0051](../features/0051-a-check-that-covers-the-project.md), sections 1 to 4):** agents are told the names of the folders in the user's repository that hold a project of their own, with
every turn, so that they know where each command runs. A name can tell of a client, a person or an unannounced product. Until now the provider saw such a name only when an agent listed or read the folder, or when the user or a command's output gave it. Only the
folder's path below the project's own goes, for at most 16 folders: never the path of the project on the computer. The names are also in a check's result, which later steps of a workflow are given. The provider keeps them as it keeps the rest of a turn. Saffron keeps
them in its database until the project is removed, and a thread's copy and events until the thread is deleted. They are in no log and no notification. The user sees them in Settings, Projects. Leaving a folder out there keeps it out of the check, not out of what agents
are told. Accepted by the owner (Gareth Hughes), 2026-12-30 ("Yes to all"). Built 2026-12-30: finding, keeping and telling the names (piece 1). A check's result names them too (piece 2, built 2026-12-30): what ran, what was covered and what wasn't. Agents are told only the names of the projects and workspace members that the thread keeps from the last commit (without a commit, from the project's folder). Any other folder is only counted for them; the user's row names it. Each sentence names at most 16 folders and counts the rest. A check that seems not to have started for want of a tool's version also
says, in the result later steps are given, which plain version the repository names and in which file, a CI file by name only when that is plain.

**Addition, 2026-12-30 ([ADR 0090](../decisions/0090-commands-on-a-mac-run-in-a-seatbelt-sandbox.md), M-1, M-6, M-7 and M-9):** on a Mac, a command can read the arguments of the user's other programs and the environment of most, which can hold passwords and keys, and paths that name clients or people. What it
prints is kept with the thread and goes to the provider, as any output does. A hostile package's script could also publish what it reads through the package registries, after one approval for the thread, or use a program on `localhost`. The Claude token is to be kept out of reach by handing it over through a pipe, and commands and
connections with a key kept apart. Accepted by the owner (Gareth Hughes), 2026-12-30 ("Yes,accept"). Not built; no command runs on a Mac yet.

## Data

Sources are sections of [proposal 0001](../proposals/0001-architecture-plan.md); "data folder" is
the per-user folder named in its section 7. Nothing is stored outside the user's machine by
Saffron. The slice column says when the row first becomes real.

**Slice 1 (condition 2), 2026-11-30, as built.** The rows slice 1 makes real cite the file and
line that holds the code and the test that proves the deletion
([feature 0001](../features/0001-slice-1-shell-and-streaming-thread.md): section 3 for the store,
3.5 for deletion, 4 for the CLI, 5 for the keychain). Line numbers are those of the tree on
2026-11-30, after the slice's security and code reviews; a later edit moves them, the names do not
move. "AC" numbers are that document's acceptance criteria. Test files are under `tests/`:
`Engine` is `Saffron.Engine.Tests`, `Adapter` is `Saffron.Providers.ClaudeCode.Tests`, `Store` is
`Saffron.Storage.Sqlite.Tests`, `Platform` is `Saffron.Platform.Tests`.

What is **not** proven, and stays `unverified` wherever a row leans on it:

- **No run has been made with a real token.** Everything about the CLI below was observed with no
  token at all (the CLI stops at "not logged in" after its `init`) or comes from spike S3's
  recorded streams, which were made without the telemetry variables. What the CLI sends to
  Anthropic or anyone else during a real turn under Saffron's spawn contract has not been measured.
- Deleting a thread after a real conversation (manual check M4) has been run only on a no-token
  thread.
- The scrub of deleted rows is a scrub of the database file, not of the disk (see "User rights").

**Slice 2a (feature 0002, section 13; its AC-26), 2026-12-01, as built.** Built-in file tools (Read,
Grep, Glob, Edit, Write) run in Scratchpad threads, fenced to the thread's folder. The rows below
that 2a makes real cite the file and line on branch `slice-2a-tools` at 2026-12-01 and the test
that proves each deletion; "AC" numbers in these additions are feature 0002's. 2a stores file-tool
input and output, not command output: no tool that runs a command is offered (its O-1 b). Still
`unverified`: every tool run was recorded with the CLI's own login or with no token (feature 0002,
section 9.1); no tool run has been made under Saffron with the owner's token (manual checks M-A1 to
M-A4 not run). Deleting a thread after a real tool run (M4 rerun) has not been done. **Review fixes,
2026-12-01:** the gaps the slice 2a infosec review found in these rows are corrected below (logs and tool
names, the working folder's fence, blob deletion, the CLI's transcript after a breach), and the line
numbers are those of `slice-2a-tools` after the review fixes.

| Field / record | Class | Source | Purpose | Who can read it | Where stored (service, region) | Retention and how it is deleted | Protection |
|---|---|---|---|---|---|---|---|
| Project path and name, with the folder's device and inode, its position and when it was added | internal | **Slice 2c, real:** `src/Saffron.Storage.Sqlite/Migrations/0004_projects.sql:2` (table `project`) | Find the folder a thread works in | the user; agents the user runs | `saffron.db` in the data folder, on the user's machine | Until the project is removed from Saffron (`src/Saffron.Core/Projects/ProjectService.cs:145`, which also removes its draft; refused while it has threads) | OS account and disk encryption; never logged (feature 0004, section 10; checked in its integrated run, 12.2) |
| Where a project thread runs: kind, working folder, repository and git folders, branch, base ref and base commit. The branch is made from the thread's title | confidential | slice 2c: `src/Saffron.Storage.Sqlite/Migrations/0004_projects.sql:13` (table `thread_workspace`) | Run each turn in the thread's folder with its git folders protected | the user | `saffron.db` | Until the thread is deleted (cascade with the thread row) | OS account and disk encryption; never logged |
| A New worktree thread's worktree: a full checkout of the user's repository plus the agent's changes | confidential | slice 2c: `<data>/worktrees/<project>/<thread>/` (`src/Saffron.Platform/AppPaths.cs:64`), made by `src/Saffron.Core/Threads/ThreadEngine.Workspaces.cs:146` with `src/Saffron.Git/GitCommands.cs:45` | The agent's working folder, away from the user's own checkout | the user; the agent of that thread; Anthropic, for what a tool reads | The data folder (0700 above it) | Removed with the thread on **Remove** (`ThreadEngine.Workspaces.cs:237`); with **Keep**, until the user removes it: it outlives the thread | OS account and disk encryption; the user chooses at deletion (AC-6) |
| In the user's own repository: the branch `refs/heads/saffron/…` (named from the thread's title) and git's record `<common dir>/worktrees/<thread>/`, which holds the data folder's path | confidential | slice 2c: `src/Saffron.Git/GitCommands.cs:45` (made), `:65` (branch deleted) | Git's own bookkeeping of the worktree | anyone who can read the repository; a remote once the user pushes the branch (slice 5) | The user's repository | Remove deletes both (the branch only at the tip the user saw, review E); Keep unlocks and leaves both; a moved repository keeps the branch | At most 32 characters of the title, `saffron/` prefix (R-038) |
| The `workspace` event: a project thread's kind and, for a worktree, branch, base ref and base commit; no path | confidential (the branch) | slice 2c: `src/Saffron.Core/Threads/ThreadEngine.cs:511` (written with the thread; kind `src/Saffron.Core/Threads/EventPayloads.cs:32`) | Where the thread runs, in its own record | the user (the event log shows its kind only) | `saffron.db`, table `event` | Until the thread is deleted | OS account and disk encryption; never logged |
| A worktree being made: common dir, path and branch | internal | slice 2c: `saffron.db`, setting `workspace.pending.<thread>` (`src/Saffron.Core/Threads/ThreadEngine.Workspaces.cs:21`) | Remove a worktree whose thread was never written | the user | `saffron.db` | Cleared with the thread's first write; at the next start its worktree and branch are removed, then the key (`ThreadEngine.Workspaces.cs:199`) | OS account and disk encryption |
| Thread title, task text, per-project draft. With the thread: the alias of the model it runs on (`thread.model_alias`) and the provider's session handle (`thread.provider_session`, a UUID Saffron chose; it names the CLI's transcript file) | confidential | slice 1: `src/Saffron.Storage.Sqlite/Migrations/0001_initial.sql:10` (table `thread`; `model_alias` line 17, `provider_session` line 18), `:44` (table `draft`); written by `src/Saffron.Core/Threads/ThreadEngine.cs:336` (thread row), `:609` (session handle), `src/Saffron.Core/Workspace/WorkspaceService.cs:120` (draft, scope at `:16`) | The thread itself; resume the same session on the next message | the user; the provider, as part of a run | `saffron.db` | Thread: until it is deleted (`IThreadService.DeleteAsync`, `src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:167`; test `Engine/DeletionTests.cs:20` `Delete_removes_everything_the_thread_owned`, AC-15). Draft: until it is sent or emptied (test `Engine/WorkspaceTests.cs:38`); it belongs to no thread. An emptied draft's row is deleted and zeroed in the database file, but its earlier text can remain in write-ahead-log frames until a later checkpoint (see "User rights") | OS account and disk encryption; the data folder is created 0700 and the database, its `-wal` and `-shm` files 0600 on Linux (`src/Saffron.Storage.Sqlite/Migrations/Migrator.cs:45`; tests `Store/MigrationTests.cs:127`, `Engine/LifecycleAndRedactionTests.cs:126`); never logged |
| Events: messages, tool inputs and results, approvals, denials, overrides, timestamps | confidential | slice 1: `0001_initial.sql:23` (table `event`), `:33` (table `message_in_flight`, the text of a message still streaming, checkpointed at most every 200 ms). Slice 1 writes `message`, `step_started`, `step_finished`, `usage` (token counts and durations per turn), `state_changed`, `error`: `ThreadEngine.cs:433` (user message, state, step), `:666` (checkpoint), `:691` (agent message), `:737` (usage), `:301` (recovery after a kill). **Slice 2a:** `tool_call` and `tool_result` (outcomes `succeeded`, `failed`, `denied`, `interrupted`), with the columns `blob_ref` and `ref_seq` (`src/Saffron.Storage.Sqlite/Migrations/0002_tool_events.sql:2`, `:3`); payloads `src/Saffron.Core/Threads/EventPayloads.cs:62`, `:68`; written at `ThreadEngine.cs:965` (call), `:998` (result), `:1012` (calls still open at a turn's end, closed `interrupted`; the event at `:1017`), `:392` (the same at recovery). A payload holds file paths, the contents read and written, search patterns and matches, and the CLI's error text. A field over 8 KiB goes to a blob, capped at 4 MiB (`src/Saffron.Core/Storage/BlobStore.cs:22`, `:25`, `:30`). Approval and override events are 2b | Draw the thread, replay after a failure, audit what was approved | the user; the provider, as conversation context | `saffron.db`. Slice 2a: payloads over 8 KiB in `blobs/<threadId>/<sha256>` in the data folder (`src/Saffron.Platform/AppPaths.cs:59`) | Until the thread is deleted: the foreign keys cascade from `thread` (AC-15, same test). Blobs: the thread's blob folder is removed with its other folders (`ThreadEngine.Deletion.cs:268`; test `Engine/DeletionTests.cs:20` `Delete_removes_everything_the_thread_owned`, which writes a blob first and fails when that removal is skipped: broken once and seen red, 2026-12-01); a failed removal is recorded and finished at the next start, and a blob folder with no thread is removed then (`ThreadEngine.Deletion.cs:71`; test `Engine/DeletionTests.cs:178` `The_start_up_sweep_removes_folders_with_no_thread_and_leaves_a_live_threads_alone`). Removing a blob unlinks the file; it does not overwrite it, so its content can stay in the disk's free blocks (unlike the database rows below). Deleted rows are zeroed in the file (`secure_delete`, `src/Saffron.Storage.Sqlite/SqliteConnections.cs:10`) and the write-ahead log is truncated after each thread delete (`src/Saffron.Storage.Sqlite/SqliteThreadStore.cs:448`); the test searches every file under the data folder for a canary phrase | As above; blob folders 0700 and files 0600 (`BlobStore.cs:43` to `:76`; test `Engine/ToolEventTests.cs:129` `Large_payloads_go_to_blobs`); never logged (test `Engine/LifecycleAndRedactionTests.cs:26`; for tool content `Engine/ToolEventTests.cs:274` `No_tool_content_reaches_a_log` and `Adapter/ToolTurnTests.cs` `No_tool_content_reaches_the_log`, feature 0002 AC-19). The event log panel shows sizes and names, not text, nor a tool's target, input or output |
| Settings: the last opened thread (until feature 0037, which stops keeping it and deletes the key); whether the provider last accepted the token, and when; for a thread whose rows are deleted and whose folders are not yet: its id, its provider's id and its session handle | internal | slice 1: `0001_initial.sql:50` (table `setting`). Keys `workspace.selection` (`WorkspaceService.cs:28`), `provider.<id>.auth` (`src/Saffron.Core/Providers/ProviderSettingsService.cs:163`), `deletion.pending.<threadId>` (`ThreadEngine.Deletion.cs:24`). The first two are new in slice 1 and not in the proposal; the third was added by the security review. Slice 2a adds `provider.<id>.runtime`: its own row below | Reopen where the user was; show "Token rejected" after a restart; finish a deletion that a failure or a kill cut short | the user | `saffron.db` | The selection is cleared when its thread is deleted (AC-15); the auth state is replaced when a token is saved or removed; a pending-deletion record is removed when the folders are gone, at once or at the next start (tests `Engine/DeletionTests.cs:114`, `:146`) | As above |
| Returned JSON and summary of each step | confidential | proposal §8, §11; slice 3 | Status marks, workflow conditions, the report | the user; later steps of the same thread; the provider | `saffron.db` | Until the thread is deleted | As above |
| Folders of a repository that hold a project (feature 0051, built): the path below the project's folder, the kind, the order, whether the user left it out, whether a cap was reached; with each command, rule, card and result that belongs to one; in a check's row, for the user alone, also the folders Saffron skips in which the thread changed a file (piece 3) | confidential | feature 0051, sections 1 to 4; `src/Saffron.Storage.Sqlite/Migrations/0021_project_parts.sql:45`, `:57`; `src/Saffron.Core/Threads/SaffronPreamble.cs:14` | Run each project's check in its folder and say what was covered | the user; the thread's agents; the provider, with every turn | `saffron.db` | The project's: until a new detection replaces them or the project is removed. A thread's: until the thread is deleted. Test: `tests/Saffron.Storage.Sqlite.Tests/ProjectPartsMigrationTests.cs` `Removing_the_thread_and_the_project_removes_every_folders_name` | As above; in no log, exception text or notification (AC-25) |
| Command output and terminal scrollback | confidential | proposal §9; slice 2b (the CLI's copy of a Bash result; no command ran on the owner's machine, Y-1); **slice 2e** (real: Saffron runs the command and records its whole output, up to 4M characters, with its exit code: `src/Saffron.Core/Commands/CommandRunner.cs:195`, `src/Saffron.Core/Threads/ThreadEngine.Commands.cs:57`, the `tool_result` at `ThreadEngine.cs:1175`; the model is sent at most 30,000 characters); slice 7 (scrollback) | Show what a command did | the user; the agent that ran the command; the provider (the model's copy, at most 30,000 characters, and from slice 7a the lines the user attaches to a message, kept in that message's event) | Output in `blobs/`, from slice 7a a stopped command's too (accepted by the owner, 2026-12-26); scrollback in memory only, capped at 10,000 lines a tab | Output until the thread is deleted; scrollback until its tab closes or the app exits | Never logged (`AGENTS.md` rule) |
| Shadow snapshots (slice 2d, real): a commit of the thread's working folder before its first turn and after every turn. The store holds every tracked, or untracked and not ignored, file there whose content the user's repository does not already hold; for My checkout the baseline holds the user's uncommitted and untracked files, secrets included when they are not ignored. From feature 0051, for a check of several projects, the folder's content is also captured before the first project and after each one, when a loop's round ends, before the run at a loop's end is asked about and again when its answer comes, so a file a check made and removed again can be in the store. With each snapshot is kept whether the folder held something no snapshot looks into (a submodule, a file git was told not to look at): a yes or no, no name. | confidential | **Slice 2d, real:** `src/Saffron.Git/GitTool.Snapshots.cs:31` (capture), `:82` (commit and ref), store made at `:256`; when, at `src/Saffron.Core/Threads/ThreadEngine.Snapshots.cs:301` | Show what a thread changed; later, restore and review | the user. No agent and no provider: nothing of a snapshot or a diff is sent in 2d | `<data>/snapshots/<thread>/store.git`, Saffron's own bare repository on the user's machine. **Not the user's repository** (feature 0005 O-1, pending review; amends ADR 0012): there only the modification time of an object or pack file a snapshot borrowed can change (V2d-14) | Until the thread is deleted: the folder goes with it in every path (`src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:364`, sweep `:84`; `Deleting_a_thread_removes_its_real_store_whether_the_worktree_is_kept_or_removed`, both answers, against real git) | 0700 folder in the 0700 data folder; outside every agent tool's reach (`denyRead`, the working-folder fence); never logged |
| The private index beside the store (slice 2d): the path of every tracked file in the working folder | confidential | `src/Saffron.Git/SnapshotStoreFiles.cs:173` (copied once from the checkout's own index, which is only read) | Know what changed without reading every file | the user | `<data>/snapshots/<thread>/index` | With the store | As the store |
| `git_snapshot` rows and `snapshot` events (slice 2d): number, kind, commit and tree ids, the checkout's `HEAD`, times, counts of what was left out, whether the folder held something no snapshot looks into (yes or no; from feature 0051, on the row only), whether a step of the thread ran since the one before (yes or no; from issue #114, on the row only), a failure's code. No path | internal | `src/Saffron.Storage.Sqlite/Migrations/0005_git_snapshots.sql:2`, `0022_snapshot_unseen.sql` and `0023_snapshot_own_work.sql`; `src/Saffron.Core/Threads/ThreadEngine.Snapshots.cs:390` (row and event in one write), `:448` (a failure) | Pair snapshots into rounds; say when changes could not be recorded | the user | `saffron.db` | Cascade with the thread | OS account; logged only as counts, kinds and codes (ids 1068 to 1073, 6006 to 6008; `Nothing_of_a_snapshot_or_a_diff_but_counts_codes_and_kinds_reaches_a_log`, and with real git `A_git_that_changed_after_it_was_pinned_fails_the_snapshot_and_leaves_the_turn_alone`) |
| A core dump of git (slice 2d, Z2d-2): if git dies under a snapshot, the system's crash handler can keep its memory (file paths, possibly content) outside the data folder | confidential | V2d-12 | None: a side effect | the user; an administrator | The operating system's crash store | The system's own rules | Core-file limit 0 at the Linux head's start (`src/Saffron.App.Linux/Program.cs:33`); not on the never-built Windows and Mac head |
| A thread's commit (slice 5a, stream A, real): `commit_made` events with the commit id, snapshot tree, branch, covering reviews or "without review", and the commit message as the user gave it; `review_waived` with the tree. In the user's repository: the commit with the user's own git identity and, when their configuration asks, signature | confidential (the identity is the user's own pii) | `src/Saffron.Core/Threads/ThreadEngine.Commits.cs` (events), `src/Saffron.Git/GitTool.Commit.cs` (the commit) | Show what was committed, how it was reviewed, and count the next commit's files from it | the user; anyone the repository is shared with | `saffron.db` (table `event`); the user's repository | Events until the thread is deleted (cascade); the commit is the user's | Never logged: logs hold codes and counts (`Integrated/CommitTests.The_message_is_never_logged`, `Saffron.Git.Tests/CommitTests.Neither_the_message_nor_a_path_nor_gits_reason_reaches_the_log`); git's reason for a refusal is shown once and neither logged nor stored |
| The drafted commit message (slice 5a, stream B, real) and the diff it is drafted from | confidential | `src/Saffron.Core/Threads/ThreadEngine.CommitDrafts.cs` (the call); asked for by `src/Saffron.UI/Commits/CommitViewModel.cs` `SetShown` | Suggest a message | the user; **the thread's provider receives the diff**, on its small model (`IProvider.SmallModelAlias`; Claude: `haiku`), with no tools | memory and the panel's box; the provider's session files and a scratch folder for the length of the call | Not kept unless committed: the session files and the folder are removed when the call ends, and a pair left by a crash is swept at the next start as folders of no thread | Sent only when the Commit panel is shown, for a thread with changes and an empty box: opened by the user, or opened on its own when a thread being watched reaches Done (AC-3); never when a thread already Done is selected or the app starts (`CommitInThreadTests.A_done_thread_opened_with_the_panel_closed_sends_no_diff_for_a_draft`); the call is cancelled when the thread view goes. **The diff is the thread's folder now against its start**, so it can hold the user's own edits made since and any file git does not ignore; at most 32 KiB of it and 100 files, fenced as data. Removal: `CommitDraftTests.The_call_leaves_no_session_or_folder_behind`. Neither the diff nor the draft is logged (`CommitDraftTests.Neither_the_diff_nor_the_draft_is_logged`) |
| File contents and diffs of the project, including authors' names and emails in git history | confidential | proposal §8, §11; slice 2. **Slice 2a, partly real:** the "project" is the Scratchpad thread's folder; what Read, Grep and Glob return, and what Edit and Write are given, is a tool result or input (Events row) and reaches Anthropic in the conversation. The fence: `src/Saffron.Providers.ClaudeCode/SpawnContract.cs:137` (arguments), `:230` (policy), checked per call by `src/Saffron.Providers.ClaudeCode/Tools/ScratchpadToolPolicy.cs:59` (tests `Adapter/ToolTurnTests.cs` `Calls_outside_the_folder_that_the_cli_refused_are_denied_and_the_turn_carries_on`, `An_out_of_policy_success_is_a_breach`). **Slice 2c, real for projects:** the project is the user's own folder (My checkout) or a worktree of it (rows above); file tools are held to that folder and refused in every git folder (`src/Saffron.Providers.ClaudeCode/Tools/FolderToolPolicy.cs`); git history reaches the agent only through a git command the user allows. **Disclosure (X2c-I8, R-042):** in My checkout a Glob listing may name paths under `.git/` (branch, ref and hook names, not contents), and those names reach Anthropic. Diffs and shadow refs stay 2d, `unverified` | The agent's work; the diff panel | the user; the agent; the provider, for what a tool reads | The project folder and worktrees; shadow snapshot commits in the project's own git store (2d). 2a: `scratch/<threadId>/` only | Worktree removed on request with the thread; shadow refs deleted with the thread | Saffron adds no copy outside the repository and the data folder |
| Provider session transcripts and other files written by the Claude Code CLI. The transcript is a full second copy of the conversation, including the system prompt (spike S3). **From slice 2a it also holds every tool call and its result**: file paths, the contents read and written, search matches. Observed in slice 1 with no token: `projects/<slug>/<session>.jsonl`, `.claude.json`, `backups/`, `plugins/store/` in the thread's folder (about 20 KB), and, **even with tools off**, a folder `/tmp/claude-<uid>/<slug of the working directory>/<session id>/tasks` | confidential | slice 1: the folder is made at `src/Saffron.Providers.ClaudeCode/ClaudeCodeProvider.cs:447` and named by `CLAUDE_CONFIG_DIR` (`src/Saffron.Providers.ClaudeCode/SpawnContract.cs:97`); spikes/s3-cli/RESULT.md part (f) | Resume a run after a failure | the user | `provider/claude/threads/<threadId>/` in the data folder, one folder per thread; `/tmp/claude-<uid>/` | Until the thread is deleted: the thread's folder is removed whole, and every folder under a `claude-*` folder of the temp roots whose name holds the thread id is removed (`src/Saffron.Providers.ClaudeCode/SessionFiles.cs:18`; tests `Adapter/PartsTests.cs:167` `Deleting_a_threads_data_removes_its_state_folder_and_its_folders_under_the_temp_root_and_nothing_else`, `Engine/DeletionTests.cs:20`). If that fails, or Saffron is killed first, it is recorded and done at the next start (`ThreadEngine.Deletion.cs:34`; tests `Engine/DeletionTests.cs:114`, `:146`, `:170`). **After a policy breach** (slice 2a, infosec F2) the transcript holds what the policy should have kept out: the adapter tells Core the session is lost, so no later message or Retry resumes it, and deletes the thread's state folder and its folders under the temp roots once the process has gone (`ClaudeCodeProvider.cs:410`; tests `Adapter/ToolTurnTests.cs:156` `A_breach_forgets_the_session_and_deletes_the_clis_folders_for_the_thread`, `Adapter/StoppingTests.cs` for a breach seen while the CLI answers an interrupt). `unverified`: what a real conversation leaves (manual check M4 was run on a no-token thread only: nothing was left) | Kept inside Saffron's data folder, not the user's `~/.claude`; the folder is created 0700 |
| The thread's working folder. With the scrub variable on, the CLI puts about 19 to 22 empty placeholder entries in it (`.env*`, `package.json`, lock files, `.claude/`, `node_modules/`; feature 0002 V-10). **From slice 2a it holds every file the agent wrote.** The fence is the CLI's own permission handling (allow rules for Edit and Write, the two `block…OutsideWorkingDirectories` keys): Saffron does not stop a write outside the folder; its tripwire sees the call and its result after the tool ran and stops the turn (R-023, R-027). From the infosec review (F1), writes to the CLI's placeholders are denied by rule and a placeholder that is not empty, or is a link, stops the next spawn (`src/Saffron.Providers.ClaudeCode/Tools/FolderPlaceholders.cs:38`, `ClaudeCodeProvider.cs:460`; R-026) | confidential | slice 1: `ThreadEngine.cs:342`; now made at `ThreadEngine.cs:427` and given to the CLI as its working directory at `:655` | The folder the CLI runs in | the user; the agent child process | `scratch/<threadId>/` in the data folder | Until the thread is deleted (AC-15; same tests as the row above, and the start-up sweep removes a folder with no thread row, `Engine/DeletionTests.cs:178`). Slice 2a: `Engine/DeletionTests.cs:20` writes a file in the folder through a tool call first and checks the folder is gone (feature 0002 AC-20) | Created 0700 (`Engine/LifecycleAndRedactionTests.cs:126`) |
| Claude token (subscription token first, API key second) | confidential | slice 1: stored by `src/Saffron.Platform.Linux/Secrets/LibsecretClient.cs:69` (attributes at `:15`), through `src/Saffron.Platform.Linux/Secrets/LibsecretSecretStore.cs`; saved from the Providers screen at `ProviderSettingsService.cs:189`. Read in one place, for the spawn of a turn (`ThreadEngine.cs:177`), and put only in the child's environment (`SpawnContract.cs:71`). Whether one is stored is asked without reading it (`LibsecretSecretStore.cs:67`, `ProviderSettingsService.cs:220`). Windows and macOS have a store that refuses every call until slice 9 (`src/Saffron.Platform/Secrets/UnavailableSecretStore.cs:13`) | Authenticate to the provider | the user; the agent child process, in its environment | OS keychain only (Linux: Secret Service, attributes `service=saffron`, `kind=claude-token`, `id=default`) | Until the user disconnects (`IProviderSettings.DisconnectAsync` deletes the item, AC-19; test `Engine/ProviderSettingsTests.cs:170`) or replaces it | Keychain; never in a file, log, event or argument list. Tests: `Engine/LifecycleAndRedactionTests.cs:26` `A_seeded_token_is_found_nowhere_but_the_keychain_and_no_message_text_is_in_a_log` (every file Saffron wrote, real log files); `Adapter/SpawnContractTests.cs:138` `A_seeded_token_is_found_nowhere_but_the_child_environment` (arguments, standard input, log); `Engine/ProviderSettingsTests.cs:139` (the value is read once per turn and by nothing else); `scripts/secrets/check-libsecret.sh` on a real keyring (AC-14, AC-16, AC-17). Manual check M3 with a real token: not run |
| Connection credentials and MCP environment values | confidential | proposal §8, §10; slice 5 and 6 | Authenticate to GitHub, Google and MCP servers | the user; the server process that needs the value | OS keychain only | Until the connection is removed | As above |
| Connection definitions (which services, which tools are Off, Ask or Allow) | confidential | proposal §7; slice 6 | Configure connections | the user; anyone the project is shared with, if the file is checked in | `.saffron/connections.yml`, without secrets | Until the user deletes it | No secret is written to it |
| Agent, skill, workflow and schedule files | internal | proposal §7; slice 3 | Definitions | the user; anyone the project is shared with | `.saffron/` in the project, `~/.saffron/` | Until the user deletes them | None needed |
| Reports | confidential | proposal §11; slice 4 | One Markdown summary of a run | the user; anyone the project is shared with, if checked in | `.saffron/reports/` | Until the user deletes them | A one-time offer to add the folder to `.gitignore` (proposed, D-11) |
| Email read, drafted and sent, with correspondents' names and addresses | pii | proposal §7, §8; slice 10 | Reply to email with the user's approval of the exact text | the user; the provider, for the thread that handles it; Google, which already holds it | Events of that thread in `saffron.db` | Until the thread is deleted | Never logged; nothing is sent without the user approving the exact text (settled rule) |
| Log lines: state changes, step boundaries, exit codes, durations, sizes, thread, run and step ids, timestamps. From slice 1 also: the CLI's version and built-in plugin names, token counts per turn, the kind and code of a failure, the outcome and duration of each keychain call, counts from the start-up sweep. From a framework (anything not Saffron's own): the category, level, event id and exception type only | internal | slice 0: `src/Saffron.Platform/Logging/SaffronFileLogging.cs`. Slice 1: `[LoggerMessage]` methods in `ThreadEngine.cs:924` onward, `ClaudeCodeProvider.cs:470` to `:500`, `SqliteThreadStore.cs`, `src/Saffron.Core/Secrets/LoggingSecretStore.cs:71`; framework events reduced at `SaffronFileLogging.cs:110`. **Slice 2a adds** tool names, effects, verdicts, outcomes, input and output sizes, blocks omitted, how long a call was open, whether a payload went to a blob and its size (`ThreadEngine.cs:1307`, `:1310`; `BlobStore.cs:101`; `ClaudeCodeProvider.cs:676` to `:688`), a policy breach's tool and verdict, and the runtime and preflight outcome codes, version, link-hop count and duration (`src/Saffron.Providers.ClaudeCode/Runtime/RuntimeResolver.cs:152`, `src/Saffron.Providers.ClaudeCode/Runtime/Preflight.cs:221`). A tool name is runtime data: only a name on the known list is logged (Core: the five file tools; the adapter: those and the tools the policy denies by name); any other is logged as `other (N characters)` (infosec F6; `src/Saffron.Core/Providers/ToolNames.cs:11`; tests `Engine/ToolEventTests.cs:252`, `Adapter/ToolTurnTests.cs:200`) | Diagnose Saffron itself | the user | `logs/` in the data folder, made 0700 with each file 0600 before the first line (`SaffronFileLogging.cs:35`, `:95`; test `Platform/SaffronFileLoggingTests.cs:107`) | 14 daily files (D-11, ADR 0014). Deleting a thread does not remove log lines that carry its id, its run ids and its step ids: they stay until the file ages out, up to 14 days | No task text, tool input or output, file contents, email, terminal contents or secrets; no line of the CLI's output or standard error; no absolute path (AC-14; tests `Engine/LifecycleAndRedactionTests.cs:26`, `Adapter/SpawnContractTests.cs:213`, `Platform/SaffronFileLoggingTests.cs:77` for a framework warning that carries a canary). Slice 2a: no tool target, input, output, tail, file name, path, search pattern or blob hash, and not the pinned path (feature 0002 AC-19: `Engine/ToolEventTests.cs:252`, `Adapter/ToolTurnTests.cs` `No_tool_content_reaches_the_log`, `Adapter/RuntimeResolverTests.cs:21`) |
| Pre-migration copy of the database | confidential | slice 1: `src/Saffron.Storage.Sqlite/Migrations/Migrator.cs:69` (taken), `:35` (deleted). **Slice 2a takes the first real copy:** `0002_tool_events.sql` upgrades a slice 1 database (tests `Store/MigrationTests.cs:147` `Tool_events_upgrade_a_slice_1_database_with_threads_in_it_and_take_the_copy_first`, `:166` for the failure that puts it back) | Roll back a failed migration | the user | `saffron.db.pre-migration` in the data folder | Until the first successful start after the migration (tests in `Store/MigrationTests.cs`). It still holds threads deleted since it was taken | Same as the database (0600) |
| The CLI's configuration folder for the version run: when Saffron asks the CLI its version (resolving the pin, slice 2a; slice 1's probe is removed) it points the CLI at a folder of Saffron's own, so the user's `~/.claude` is not touched. No conversation is in it | internal | `src/Saffron.Providers.ClaudeCode/Runtime/RuntimeResolver.cs:123`, `:125`; the folder is chosen at `src/Saffron.App.Linux/Composition/EngineServices.cs:51` | Find out which version the pinned CLI is | the user | `provider/probe/` in the data folder | Not deleted; it belongs to no thread. `unverified`: what, if anything, the CLI writes there for `--version` was not looked at | Created 0700 |
| The pinned CLI (slice 2a, R-020): the path where `claude` was found and the final target (both contain the user's home folder and so usually the user's login name), device, inode, size, modification time, version, when it was resolved, the preflight's outcome and code, and whether the user chose "Use this version anyway" | internal | `setting` key `provider.<id>.runtime` (`src/Saffron.Core/Providers/ProviderSettingsService.cs:126`, written at `:443`); the record `src/Saffron.Core/Providers/ProviderContracts.cs:35`, `:48` | Start only the binary the user resolved; show it on the Providers card | the user (the card shows the paths with the home folder as `~`, `ProviderSettingsService.cs:605`) | `saffron.db` | Replaced whole at each resolution ("Check again"). Not removed when threads are deleted (it is no thread's); left with the data folder on uninstall | As the database; never logged (`RuntimeResolver.cs:150` logs version, code and hop count only; test `Adapter/RuntimeResolverTests.cs:21` `Resolving_records_the_final_targets_identity` checks the log holds no path) |
| The preflight's folders (slice 2a, R-021): `config` and `work`, given to a no-token run of the CLI with the fixed text `Saffron preflight`. No user data; the CLI writes its empty placeholders and its own config files there | internal | `src/Saffron.Providers.ClaudeCode/Runtime/Preflight.cs:67` to `:75` (made fresh, 0700), `:94` to `:99` (deleted); chosen at `src/Saffron.App.Linux/Composition/EngineServices.cs:52` | Check a CLI binary against the spawn contract before any user message reaches it | the user | `provider/preflight/` in the data folder | Deleted at the end of every preflight, passed or failed (tests `Adapter/PreflightTests.cs:23` `The_recorded_run_with_no_token_passes` and the failing cases at `:90`, `:151`, `:183`, which each check the folder is gone) | Created 0700 (test `Adapter/PreflightTests.cs:49`) |

**Addition of 2026-12-29, proposal [0005](../proposals/0005-saffron-on-the-mac.md) (accepted, not built).** Commands will run on a
Mac as they do on Linux, with the same record and the same provider. One thing differs: with M-1 (a), a command can reach
services on the user's own computer through `localhost`, such as a development database, and what it prints is stored with the
thread and sent to the provider. The approval card and the agent's preamble will say so. M-1 (a) was accepted by Gareth
Hughes, 2026-12-29; revisit this addition before part 4 is built.

## Necessity and proportionality

- **Why this data:** the thread view is drawn from the event log and a failed run resumes from it;
  without it there is no history, no retry and no record of what the user approved. The provider
  must receive the conversation to run the agent.
- **What less would do:** logs carry ids, sizes and durations and no content. Terminal scrollback
  is memory-only. **Slice 7b:** what the user types and sees in their own shell stays in memory until its tab closes; it can
  show passwords and other people's details. Saffron gives nothing of it to an agent or the provider but the lines the user attaches
  and sends; a connection's local server, which runs as the user, could read it (R-099); Saffron reminds them to check, and doesn't look for secrets. What they copy is on the system clipboard. **Feature 0048 (built: the selection, its copy and the menu, parts 1 and 2; the cards and panels, part 3):** a selection in a thread can run over many rows, some scrolled out of view. On Linux what the user selects by hand is on the primary selection, which their other programs can read without a copy, until they let go of it; Select all isn't, nor is a selection that began as Select all and was then changed with Shift, until a new one begins. The same goes for what they select in their own shell (slice 7b; accepted with the menu, below). Saffron stores and logs none of it, and doesn't look for passwords in it. Accepted (Gareth Hughes, 2026-12-27: "Yeah, that's fine"). Built since: the menu puts on the clipboard, only when the user chooses it, a whole command, a command's kept output, a reply or a message, also the parts that aren't on the screen; Copy as Markdown also puts there the addresses and titles of links, which weren't drawn and can hold personal details or keys. Nothing from the menu goes to the primary selection. The shell's selection and the menu: accepted (Gareth Hughes, 2026-12-28: "Yes to both"). **Part 3 (built):** the same goes for what the user selects in a card, the Changes panel, a file, a stage's detail or a dialog. It can be a command, what a connection is sent, lines of their project's files with any keys in them, what an agent was given, a text about to be pasted, or a link's whole address, also parts scrolled out of view. On Linux what they select there by hand is on the primary selection, which their other programs, a connection's local server among them, can read until they let go of it. What they copy is on the clipboard. Select all isn't put on the primary selection. A field they type in, a password or token, and an imported value shown with Show are never part of it. Saffron stores and logs none of it, and doesn't look for passwords in it. Accepted (Gareth Hughes, 2026-12-28: "Yes to all 3"). **Slice 7b, too:** so that a command can be run again
  in its own folder, its result now keeps that folder, relative to the thread's; it goes with the thread. Accepted
  with R-099 (Gareth Hughes, 2026-12-26: "yes to all"). Email content is kept only inside the thread that handled it. Text deltas are
  not stored as rows, only the finished message. Saffron itself has no telemetry and no crash
  reporting. The CLI it drives has both; they are switched off in the spawn contract (see
  "Processors and transfers").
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
  and shadow snapshot refs, and offer to remove its worktree (proposal §7). **Slice 2d, built:** the
  "shadow snapshot refs" are the thread's own store, one folder in the data folder, deleted with the
  thread whether its worktree is kept or removed and whether or not the repository can still be reached
  (feature 0005 section 11.1). **No code exists, so
  none of this is "covered" yet.** The slice that adds each store adds the deletion and a test
  for it, and cites the line here. **Slice 1, built (feature 0001 §3.5;
  `src/Saffron.Core/Threads/ThreadEngine.Deletion.cs:167`):** deleting a thread stops its run and
  waits until the CLI's process is dead; deletes its database rows; then its working folder, the
  CLI's folder for it and any folder the CLI named for it under `/tmp/claude-<uid>/`. One test
  fails if any of those is skipped (`Delete_removes_everything_the_thread_owned`, AC-15; each step
  was broken once to see it fail). The row delete also records, in the same transaction, that the
  folders are still to go; if removing them fails or Saffron is killed first, the next start
  finishes it, and also removes any folder that has no thread row (tests
  `Files_that_could_not_be_removed_are_recorded_said_in_the_log_and_removed_at_the_next_start`,
  `A_delete_cut_short_by_a_kill_is_finished_at_the_next_start`,
  `The_start_up_sweep_removes_folders_with_no_thread_and_leaves_a_live_threads_alone`). Between
  the failure and that next start the transcript is still on disk, with no thread shown for it.
  That record also holds the worktree's paths and its branch, whose name is made from the first
  message. It goes when the folders are gone, and the log is truncated then too (feature 0044); if a
  folder can't be removed, it stays until a start that succeeds. A message sent as a new task leaves
  the drafts in the transaction that writes its thread.
  Disconnecting the provider deletes the keychain item (AC-19).
  **What "deleted" does and does not mean on disk.** Deleted rows are overwritten with zeros in
  the database file (`secure_delete`) and the write-ahead log is truncated after each thread
  delete, so the text is not left readable in Saffron's files (the test searches every file under
  the data folder for a canary phrase). That is all it means. Truncating the log and deleting a
  folder free disk blocks without overwriting them: on the disk itself the bytes can remain until
  the file system reuses the blocks, and on an SSD or a copy-on-write or journalling file system
  longer. An emptied draft is zeroed in the database file, but its earlier text can stay in
  write-ahead-log frames until a later checkpoint (a thread delete, or a clean close). Log lines
  keep the thread's id and its run and step ids for up to 14 days. Disk encryption is what
  protects all of these, and Saffron relies on the user's.
  **Slice 2a, built:** the thread's blob folder (`ThreadEngine.Deletion.cs:268`) and every file the
  agent wrote in its working folder go with the thread, in the same test
  (`Delete_removes_everything_the_thread_owned`, which fails when the blob step is skipped: broken
  once and seen red, 2026-12-01). The pinned CLI's setting and the preflight's folders belong to no
  thread (Data table).
  Still not built and not covered: project removal, run folders, shadow refs, worktrees. Removing a project, disconnecting a provider or connection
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
  intends. Shown for slice 1 by two tests, each of which seeds a token and a canary phrase and
  searches for them: `A_seeded_token_is_found_nowhere_but_the_keychain_and_no_message_text_is_in_a_log`
  (the engine against a real database and the real log files) and
  `A_seeded_token_is_found_nowhere_but_the_child_environment` (the adapter: argument list, standard
  input and log). Not shown: anything about a real run (no token run has been made).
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
  and retention: `unverified` until Anthropic's documentation is cited. **Slice 2a:** tool inputs
  and results are now real: whatever Read, Grep and Glob return from the thread's folder is sent as
  part of the conversation. The preflight sends nothing: it has no token, its only input is the
  fixed text `Saffron preflight`, and under `strace` it opened no internet socket (feature 0002,
  V-10; tests `Adapter/PreflightTests.cs:23`). The Providers card's line already names "tool
  results and the files the agent reads" (slice 1 AC-20).
- **The CLI's own telemetry and error reporting (risk R-015), slice 1.** The CLI's documentation
  says that by default it sends usage metrics "to Anthropic and to third-party logging
  infrastructure" and error reports "to a third-party error tracking service"; it names no hosts.
  Saffron sets three variables on every spawn to turn these off
  (`src/Saffron.Providers.ClaudeCode/SpawnContract.cs:40` to `:42`):
  `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`, `DISABLE_TELEMETRY=1`, `DISABLE_ERROR_REPORTING=1`.
  It then checks the CLI's `init` line on every turn and fails the turn unless the CLI reports
  `analytics_disabled: true` and lists no `cc-plugin-telemetry` plugin
  (`src/Saffron.Providers.ClaudeCode/InitVerifier.cs:55`, `:60`; a list it cannot read in full
  fails too; tests in `Adapter/TurnOutcomeTests.cs`). **The check detects, it does not prevent:**
  `init` is written only after the user's message has been handed to the CLI, so on the turn where
  a CLI stops honouring the variables, that message has already reached it.
  **Observed** (CLI 2.1.332, no token, every request sent to a local proxy that refuses it and
  writes down the host): without the three variables the CLI reports analytics on, lists the
  telemetry plugin and asks for `api.anthropic.com:443` once; with them it reports analytics off,
  does not list the plugin and asks for no host at all.
  **Not observed, `unverified`:** any traffic during a run with a real token. No such run has been
  made under this contract. What the CLI sends besides the model calls when it is signed in, to
  whom, and whether the three variables stop all of it, is not known from measurement; the claim
  rests on the CLI's documentation and on the `init` check. What `cc-plugin-privacy` does is not
  documented and was not looked at. Until a token run has been measured, "no telemetry" is true of
  Saffron's own code and is an intention, enforced by a check, for the CLI it drives.
- **Anthropic, slice 2c:** the file contents of the user's own repositories that file tools return, and command
  output in a worktree. With `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1` the CLI's git status snapshot (branch names,
  commit subjects, the git user's name) is not sent unasked (feature 0004, O-13, V2c-6). **Named disclosure (X2c-I8,
  R-042):** in a My checkout thread, a Glob whose listing names paths under the project's `.git/` folder sends those
  names (branch and ref names, hook names, object ids) to Anthropic; the contents of git files are not sent, because
  every file tool is refused there.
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
  checked in; no thread export exists; processor region and retention are unverified; the CLI's
  traffic on a real token is unmeasured (R-015); deletion zeroes database rows but only unlinks blob
  files and the agent's files, and scrubs none of the disk's free blocks; a deletion that could not finish leaves the CLI's transcript on disk until the next
  start. Register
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
