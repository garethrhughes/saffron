# Feature 0029: a small model names each thread

**Status:** Built (2026-12-15); reviewer and infosec blocked, fixed the same day; re-checked 2026-12-21: reviewer PASS WITH COMMENTS, infosec APPROVED WITH COMMENTS, their comments fixed. **Decision:** [ADR 0070](../decisions/0070-a-small-model-names-each-thread.md).
**Asked for by the owner:** "Do a small model call to name the threads instead of just taking the first line".

## What changes

A new thread starts with its first-line title, as now. Straight after it starts, Saffron asks the thread's provider's
smallest model for a title of a few words, and replaces the first-line title with it when it arrives.

## Acceptance criteria

- **AC-1.** A new thread, in a project or in the Scratchpad, single agent or workflow, starts at once with its
  first-line title (unchanged) and is never delayed by the title call.
- **AC-2.** Once the thread has started, Saffron asks the provider for a title, once per thread. When it comes back
  usable, the stored title and every place it is shown (side panel, thread header, window title, delete dialog)
  change to it without a restart.
- **AC-3.** The provider operation is optional in `IProvider`. Only the adapter names the model (Haiku for the Claude
  Code adapter) and the CLI flags. The call has no tools, no MCP bridge, no session kept or resumed, no project files
  and an empty working folder of Saffron's own. It uses the provider's existing credentials.
- **AC-4.** The answer is treated as data. One line, plain text, no surrounding quotes, markdown or control
  characters, at most 60 characters, and used only if non-empty. Otherwise the first-line title stays.
- **AC-5.** Failure, timeout (a short limit, about 20 s), a blocked or unconnected provider, or cancellation all leave
  the first-line title, with nothing shown to the user. Deleting the thread cancels the call. A late answer for a
  deleted thread changes nothing.
- **AC-6.** A title the user has set is never replaced. If Saffron has no rename yet, say so in the As built section.
- **AC-7.** Logging: one event with an outcome code and duration. No task text, no title, no model output.
- **AC-8.** Tests run against the fake provider. They cover: success, each failure kind, sanitising (quotes, newlines,
  markdown, a 300-character answer, an empty answer), a provider without the operation, and a deleted thread. They
  also cover the adapter's spawn arguments (model, no tools, no bridge, no session persistence), checked as data, not
  by a live call.

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | The title is derived from the user's task text, which may hold personal data, and stored where the first-line title is stored now; nothing about the title is logged |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | No | The task text already goes to the same provider and account when the thread runs |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | No | The title replaces the stored title and is deleted with the thread |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | A new call carries up to 4,000 characters of the task to the provider's small model, under the account that already receives it; the owner asked for it (ADR 0070) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | A title summarises the task, not the person |

**Result:** PIA: [docs/privacy/0003-thread-titles-from-a-small-model.md](../privacy/0003-thread-titles-from-a-small-model.md)

## As built

**Where.** `IProvider.TitleAsync(TitleRequest, ITurnHost, CancellationToken)` returns `TitleReply?` and defaults to null, meaning
the provider has no title operation. It sits in `src/Saffron.Core/Providers/ProviderContracts.cs`. Core sends only the message and its
folders. The engine part is `src/Saffron.Core/Threads/ThreadEngine.Titles.cs`. The message and the cleaning are in `ThreadTitles.cs`
in the same folder. The store has a new write, `SetThreadTitle`, which leaves `updated_at` as it was. The catalog has a new
`TitleChanged`, which sends the row where it already is, so a title never moves a thread. The adapter part is `ClaudeCodeProvider.TitleAsync`.
`SpawnContract.NoSessionPersistence` is the one new flag.

**How each criterion is met.**

- **AC-1.** `CreateThreadAsync` starts the title call after the thread is stored and listed, beside the turn, which never waits on
  it, and before the turn is queued: deletion and quit find the call through the thread, so it is recorded before either can
  reach the turn. Scratchpad, project and workflow threads all start through this one method; the engine tests cover each.
- **AC-2.** The call runs once, from thread creation only. A later message, a retry or a restart never asks again. A usable
  answer goes through these steps, in order:
  1. It is written with `SetThreadTitle`.
  2. It is posted as `HeaderChanged`, which updates the thread header.
  3. It is published as `ThreadRowChanged` at the row's current index. That updates the side panel, the window title (through
     `OpenThreadTitle`) and the delete dialog, which reads the row's title.

  The UI already applied both deltas, so it needed no change. A UI test shows a title-only row change reaching the row and the
  window title.
- **AC-3.** Only the adapter names the model (`haiku`) and the flags. The call uses the text-only turn's contract:
  - `--setting-sources ""` and `--strict-mcp-config`, as turns and the preflight use, so no project settings, CLAUDE.md, hooks or
    MCP servers load;
  - `--tools ""`, `--permission-prompts none` and no bridge or `--mcp-config`;
  - `--no-session-persistence` with a new `--session-id`, and never `--resume`.

  It runs in `<data>/scratch/<key>`, which the adapter makes empty. Its CLI state folder is `<data>/provider/claude/threads/<key>`.
  Core removes both through `DeleteSessionDataAsync` once the call is over. The call uses the thread's start approval (the same pin
  and untested allowance) and reads the credential through the host, as a turn does. With no pin, an untested version that was
  not allowed, or no credential, nothing is started.
- **AC-4.** `ThreadTitles.Cleaned` keeps the first line with text, skipping code-fence lines. It drops control and hidden
  characters, using `HiddenCharacters`. It turns runs of white space into one space. It removes `**`, `__`, leading `#`, `>` and
  list markers, a `Title:` label, surrounding quotes (straight, curly, backtick and guillemets, repeatedly) and a final full stop.
  It cuts the result to 60 characters, at a word boundary when one falls in the second half, and never inside a surrogate pair.
  An empty result keeps the first-line title. The task is sent at most 4,000 characters long, in a fence longer than any run of
  backticks inside it, after instructions to treat it as data.
- **AC-5.** These all leave the first-line title and show nothing:
  - a failure code;
  - an exception;
  - a 20 s timeout, measured on the engine's `TimeProvider`;
  - a stop;
  - an empty answer.

  Delete and quit (`PauseAllAsync`) cancel the call and wait for it, so its folders are gone before the rows or the store go. An
  answer that arrives after a stop or the timeout is not used. `ApplyTitleAsync` also refuses a thread marked deleted: an answer
  can arrive after deletion has marked the thread and before it stops the call, while it waits for the turn to end. Each of the
  two checks alone fails a test when it is made always false.

  `StartNaming` reads whether the engine is still running, and the thread not deleted, under the thread's lock, after it has recorded the call (infosec L-1).
  Quit marks the engine stopped first and then stops each call under that lock, so either quit finds the call or the call sees
  quit and never runs. A test begins quit at that moment through the `NamingStarting` hook. The call's stop source is
  disposed when the call ends; it is marked ended under the thread's lock first, and a stop is only made under that lock on a
  call not yet ended.

  The catalog reads a thread's row when it publishes it, under its own lock (`TitleChanged` and `RowChanged`), as `AddAndSelect`
  does, so a title and a state change published in either order never undo each other.
- **AC-6.** Saffron has no rename, so no title a user set exists. The only title a call replaces is the first-line one. A future
  rename needs a "set by the user" flag that this path checks.
- **AC-7.** One log event, 1249: "Thread title call ended: {Outcome}, code {Code}, {Milliseconds} ms, thread {ThreadId}". The
  outcome is one of a closed set:
  - `named`
  - `unsupported`
  - `failed`
  - `empty`
  - `timed_out`
  - `cancelled`
  - `thread_gone`

  The code is the provider's machine code or the exception's type name. A test checks that neither the task nor the title reaches
  the log files.
- **AC-8.** The tests:
  - `tests/Saffron.Core.Tests/Threads/ThreadTitlesTests.cs`: cleaning and the message, 34 cases.
  - `tests/Saffron.Engine.Tests/ThreadTitleTests.cs`: 30 tests against the fake provider. They cover success, each failure kind,
    a throw, the timeout, an answer after the timeout, cleaning, a provider without the operation, delete with a late answer, an
    answer while deletion waits for the turn, quit, a late answer after quit, quit while the thread is being made, once per thread, a title that does not move its thread, a project thread, a
    workflow thread, a restart, clean-up and the log. The delete and timeout tests read every row and header sent until the
    thread is removed.
  - `tests/Saffron.Core.Tests/Threads/ThreadCatalogRowTests.cs`: a title and a state change published in either order.
  - `tests/Saffron.Providers.ClaudeCode.Tests/TitleCallTests.cs`: 11 tests. The spawn arguments, environment, folder and refusals
    are checked as data against a fake process.
  - A storage test for `SetThreadTitle`, and a UI test for the row and the window title.

**Re-check (2026-12-21).** The reviewer passed with comments and infosec approved with comments. Each was fixed:

1. Quit while the thread is being made (infosec). A test begins quit between the start's ready check and `StartNaming`, and
   the fake provider is asked for no title. The seam is a new `EngineSignals.NamingStarting` hook, called at the top of
   `StartNaming`; the heads set none. The test failed first with the lock read in `StartNaming` forced to ready.
2. An answer after quit (reviewer). A test whose fake answers anyway once quit has cancelled it; the stored title stays the first
   line. It failed first with the stop check disabled.
3. The stop is checked again under the lock (reviewer). `ApplyTitleAsync` reads stopped and timed out under the thread's lock as
   well as before it, so a stop made under that lock after the first check still keeps the title out. With the first check
   removed, the title tests still pass.
4. Deletion is checked in `StartNaming` (infosec): `ready = lifecycle.IsReady && !entry.Deleted`. No test: deletion cannot reach
   the thread's call before its turn is queued, so this is defence in depth.
5. Log outcome order (reviewer). `OutcomeAsync` reads stopped and timed out before the provider's failure code, so a stopped call
   is logged `cancelled` and a timed-out one `timed_out`. A test, red under the old order, checks a stopped call whose runtime
   reports a failure is logged `cancelled`.
6. `ThreadCatalog.TitleChanged` and `RowChanged` say they read `Title`, `State` and `Reason` under the catalog's lock, not the
   thread's: atomic reads, and the last publish wins.
7. Accepted on record, no code change: the title is shown before the store write completes. If `SetThreadTitle` fails, this
   session shows the new title and the first-line title returns after a restart. This is cosmetic.

**Decided on record.**

- The turn contract stays at version 11, because a turn's arguments are unchanged. The preflight does not exercise the title
  call's `--no-session-persistence`. If a CLI rejects the flag, the call fails and the first-line title stays.
- The call reuses the approval the thread was just started on and does not run the check again.
- A call cut short by quitting is not retried: that thread keeps its first-line title.

**Open.**

- No live call was made by the build. In review (2026-12-15) the reviewer confirmed on CLI 2.1.347 that `--no-session-persistence`
  with `--session-id` still reports that id in `init`, which the init check requires. The owner's live run should confirm that a
  thread gets a Haiku title.
- The PIA is [0003](../privacy/0003-thread-titles-from-a-small-model.md); its regimes field is the owner's.

