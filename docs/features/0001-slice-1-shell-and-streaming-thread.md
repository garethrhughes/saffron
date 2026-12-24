# 0001 — Slice 1: the shell and one streaming thread

**Date:** 2026-11-30
**Status:** Built, in review (2026-11-30). Sections 4.1, 4.3 and AC-6 were brought in line with the
code after the slice's security and code reviews; the rest is the brief as written, and where the
build departs from it the departure is in the developer's report, not yet here.
**Source:** Manual (slice 1 as fixed by `AGENTS.md` and
[proposal 0001 §16](../proposals/0001-architecture-plan.md#16-build-order))
**Related proposal:** [docs/proposals/0001-architecture-plan.md](../proposals/0001-architecture-plan.md)
(accepted). No new proposal: this brief stays inside that plan and its decision records
[0003](../decisions/0003-native-maui-xaml-renderer.md) to
[0018](../decisions/0018-slice-0-departures-from-the-plan.md). Where it departs from their wording
the departure is listed under [Decisions](#decisions) as pending review.
**Author:** Architect Agent. I had no shell: nothing here was built or run. A claim about the
Claude Code CLI, libsecret or the GTK4 backend is either cited to a spike write-up or marked
**unverified**.

## Summary

On Linux, the owner types a message in a Scratchpad thread, watches the reply stream from the
installed Claude Code CLI on his subscription token, quits, reopens the app, and the thread is
there, with its event log visible underneath. Two developers build it at the same time: one the
engine, one the UI, meeting only at `Saffron.Contracts`.

## Background / Motivation

Slice 0 left a window with a top bar, a rail and an empty side panel, and no engine. Spikes S1,
S2, S3, S5 and S6 have results, and each changed what slice 1 must build: a Saffron virtual panel
in place of `CollectionView` ([0003](../decisions/0003-native-maui-xaml-renderer.md)), a spawn
contract and an `init` check for the CLI ([0006](../decisions/0006-provider-interface-claude-code-cli-first.md)),
a secret store with a third outcome ([0007](../decisions/0007-secrets-keychain-store.md)), and a
1 px geometry tolerance on Linux ([0015](../decisions/0015-design-fidelity.md)). Slice 1 is the
first code that stores what a person typed and the first that sends it to a processor, so
PIA 0001's conditions 2 and 3 fall due here.

## Scope

**In scope**

- The window: side panel content, the New thread view, the active thread view, the composer, the
  Providers screen with token entry, and an event log panel under the thread.
- One kind of thread: a Scratchpad thread run by one agent with **no tools**, in an empty folder
  Saffron creates, under a configuration directory Saffron owns.
- Follow-up messages in the same thread (the CLI session is resumed), and Pause.
- `Saffron.Contracts` for threads, the workspace, provider settings and engine start-up.
- `Saffron.Core`: thread model, event projection, the 30 Hz delta stream, the provider interface.
- `Saffron.Storage.Sqlite`: schema, single-writer path, numbered SQL migrations, thread deletion.
- `Saffron.Providers.ClaudeCode`: spawn, stream parsing, `init` check, failure mapping, process-tree
  kill, deletion of the CLI's own files.
- `ISecretStore` with three outcomes; the libsecret implementation on Linux; fail-closed stubs on
  Windows and macOS.
- The Linux corrections slice 0 left owed (`src/Saffron.Platform.Linux/README.md`): `Entry`
  `activate` to `Completed` and its icon slot, the `Editor` fixes, text-only button classes.
- A fake provider for engine tests and in-memory fakes of the Contracts for UI tests and fixtures.
- The updates PIA 0001 conditions 2 and 3 require.

**Out of scope** (each is a later slice in the plan's section 16 unless noted)

- Project folders, worktrees, git, shadow snapshots, the diff panel, the Diff and Terminal buttons.
- Any tool: no built-in tools, no `saffron-bridge`, no MCP hub, no permission engine, no approval
  card. `TurnRequest.GrantedTools` exists and must be empty; the adapter refuses anything else.
- The failed card with Retry (WsFailed) and Switch provider. Slice 1 shows a plain error row; a new
  message resumes the session.
- Agents, skills and workflows as files; the workflow strip; step headers; the Stages view.
- The running cap and the Queued state (the enum value exists, nothing enters it). All threads.
- Model, provider, workflow and permission pickers. Chips are drawn and do nothing (DQ-8, DQ-20).
- The command bar, notifications, tray, theme picker, Settings pages other than Providers.
- The API key path and `--bare`. `CompleteAsync` on the provider interface.
- Blobs. No event in slice 1 is large enough to need one; the `blob_ref` column arrives with tools.
- Thread export (R-013). Full Markdown: slice 1 renders a fixed subset (section 6.5).
- Real keychain code for Windows and macOS (section 5.4). Fidelity on Windows and macOS (slice 9).
- Automatic retry by the adapter. A failed turn is surfaced; the user sends again.

## 1. Shape of the slice

```mermaid
sequenceDiagram
    participant VM as View model (Saffron.UI)
    participant TS as IThreadService (Saffron.Core)
    participant W as Store writer (Saffron.Storage.Sqlite)
    participant AD as ClaudeCodeProvider
    participant CLI as claude child process

    VM->>TS: StartAsync(Scratchpad, text)
    TS->>W: thread row, message(user), state_changed, step_started [flush]
    TS-->>VM: batch: Reset(snapshot), state = working
    TS->>AD: StreamAsync(TurnRequest, host)
    AD->>TS: host.ReadCredentialAsync
    AD->>CLI: spawn (section 4), write one user line to stdin
    CLI-->>AD: system/init
    AD->>AD: verify init, or fail the turn
    AD-->>TS: SessionStarted
    loop text deltas
        CLI-->>AD: stream_event text_delta
        AD-->>TS: TextDelta
        TS->>W: in-flight checkpoint, at most every 200 ms
        TS-->>VM: one batch at most every 33 ms
    end
    CLI-->>AD: assistant, result
    AD-->>TS: MessageCompleted, UsageReported, TurnCompleted
    TS->>W: message(agent) replaces the in-flight row, usage, step_finished, state_changed [flush]
    TS-->>VM: batch: BlockClosed, MessageClosed, state = done
    AD->>CLI: close stdin, wait for exit, else kill the tree
```

Reference graph after slice 1 (new projects in bold). `ReferenceGraphTests` is updated to exactly
this in step 0 (section 7.1).

| Project | May reference |
|---|---|
| `Saffron.Contracts` | nothing |
| `Saffron.Core` | Contracts. Still no package (`Contracts_and_the_tools_use_no_package_at_all`) |
| **`Saffron.Storage.Sqlite`** | Core. Package: `Microsoft.Data.Sqlite` |
| **`Saffron.Providers.ClaudeCode`** | Core. No package |
| `Saffron.Platform` | Core |
| `Saffron.Platform.Linux` | Core |
| `Saffron.UI` | Contracts only |
| `Saffron.App.Linux` | all of the above |
| `Saffron.App` | all but `Saffron.Platform.Linux` |

## 2. Contracts

### 2.1 `Saffron.Contracts` (what the UI may call)

Written once, in step 0, by the engine developer, exactly as below, and then frozen
(section 7.2). Every type is immutable. No type here names a vendor, a model or a CLI flag:
provider names and labels arrive as data.

```csharp
namespace Saffron.Contracts.Common;

/// <summary>A secret on its way from an input field to the keychain. Not a record: a record prints its members.</summary>
public sealed class SecretText(string value)
{
    private readonly string _value = value;
    public bool IsEmpty => _value.Length == 0;
    /// <summary>The only way to read the value. Callers: the secret store, and a provider adapter building a child environment.</summary>
    public string Reveal() => _value;
    public override string ToString() => "[redacted]";
}

/// <summary>Why the system keychain cannot be used. <see cref="None"/> means it can.</summary>
public enum SecretStoreProblem { None, NoSessionBus, NoProvider, LibraryMissing, Locked, NotSupportedOnThisPlatform, Failed }
```

```csharp
namespace Saffron.Contracts.Hosting;

public enum EngineStartOutcome { Ready, MigrationFailedAndRestored, DatabaseNewerThanApp, StorageUnavailable }

/// <param name="LogDirectory">Shown on the start-up error page so the user can find the log.</param>
public sealed record EngineStart(EngineStartOutcome Outcome, string LogDirectory);

/// <summary>Opens the store, runs migrations and recovers interrupted threads. Called once by a head, off the UI thread.</summary>
public interface IEngineHost
{
    Task<EngineStart> StartAsync(CancellationToken cancellationToken);
    /// <summary>Pauses every working thread (kills its process tree) and flushes the store.</summary>
    Task StopAsync(CancellationToken cancellationToken);
}
```

```csharp
namespace Saffron.Contracts.Threads;

public readonly record struct ThreadId(string Value);

/// <summary>ADR 0011. Slice 1 enters Working, Done, Failed and Stopped only.</summary>
public enum ThreadState { Draft, Queued, Working, NeedsYou, Failed, Done, Stopped }

/// <summary>ADR 0011. Slice 1 produces None and Paused only.</summary>
public enum ThreadStateReason { None, Paused, Approval, Gate, Question, RoundsExhausted, HeldSend, HeldPublish }

/// <summary>Why a run broke or could not start. The UI writes the sentence; it never shows provider prose.</summary>
public enum RunErrorKind
{
    CredentialMissing, CredentialRejected, SecretStoreUnavailable,
    RuntimeMissing, RuntimeIncompatible, UsageLimit, ModelUnavailable,
    ProviderError, TimedOut, ProcessExited, Interrupted, StorageFailed,
}

/// <summary>Why the composer cannot send right now.</summary>
public enum SendBlock { None, ThreadBusy, CredentialMissing, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing }

public abstract record ThreadSource;
public sealed record ScratchpadSource : ThreadSource;
/// <summary>Slice 2. The engine refuses it in slice 1; the fidelity fixtures use it.</summary>
public sealed record ProjectSource(string ProjectId) : ThreadSource;

/// <param name="IsLiteral">True for a literal thing (a model name, a branch): drawn in Geist Mono.</param>
/// <param name="HasMenu">Draws the chevron. No menu opens in slice 1.</param>
public sealed record ComposerChip(string Id, string Label, bool IsLiteral, bool HasMenu);

public sealed record ComposerState(SendBlock Block, IReadOnlyList<ComposerChip> Chips)
{
    public bool CanSend => Block == SendBlock.None;
}

public enum ThreadLocationKind { Scratchpad, Project }
/// <param name="Label">"Scratchpad", or a project name.</param>
public sealed record ThreadLocation(ThreadLocationKind Kind, string Label);

public sealed record ThreadHeader(ThreadId Id, string Title, ThreadLocation Location, ThreadState State, ThreadStateReason Reason, bool CanPause);

public enum TextBlockKind { Paragraph, Heading, ListItem, Code }
[Flags] public enum SpanStyle { None = 0, Strong = 1, Emphasis = 2, Code = 4 }
public sealed record TextSpan(string Text, SpanStyle Style = SpanStyle.None);

/// <param name="Level">Heading level 1 to 6, or list nesting depth from 0.</param>
/// <param name="Marker">For a list item, what is drawn before it: a bullet or "3.".</param>
/// <param name="IsClosed">False only for the tail block of a streaming message, whose one span is the plain source text.</param>
public sealed record TextBlock(TextBlockKind Kind, IReadOnlyList<TextSpan> Spans, int Level = 0, string? Marker = null, bool IsClosed = true);

/// <summary>One thing the thread view draws. <paramref name="Seq"/> is the event sequence number it is keyed and ordered by.</summary>
public abstract record ThreadItem(long Seq);
public sealed record UserMessageItem(long Seq, string Text) : ThreadItem(Seq);
public sealed record AgentMessageItem(long Seq, IReadOnlyList<TextBlock> Blocks, bool IsStreaming, bool WasInterrupted) : ThreadItem(Seq);
public sealed record RunErrorItem(long Seq, RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter) : ThreadItem(Seq);

/// <param name="OldestLoadedSeq">The lowest Seq in <paramref name="Items"/>; pass it to ReadOlderAsync.</param>
public sealed record ThreadSnapshot(ThreadHeader Header, IReadOnlyList<ThreadItem> Items, long OldestLoadedSeq, bool HasOlder, ComposerState Composer);
public sealed record ThreadPage(IReadOnlyList<ThreadItem> Items, bool HasOlder);

/// <summary>A change to one subscription's view state. A closed set; the view model ignores a kind it does not know.</summary>
public abstract record ThreadDelta;
/// <summary>Always the first delta of a subscription, and sent again if the service has to resynchronise.</summary>
public sealed record ThreadReset(ThreadSnapshot Snapshot) : ThreadDelta;
public sealed record HeaderChanged(ThreadHeader Header) : ThreadDelta;
public sealed record ComposerChanged(ComposerState Composer) : ThreadDelta;
public sealed record ItemsAppended(IReadOnlyList<ThreadItem> Items) : ThreadDelta;
public sealed record ItemReplaced(ThreadItem Item) : ThreadDelta;
/// <summary>A new tail block on a streaming message; the previous tail was closed by a BlockClosed in the same or an earlier batch.</summary>
public sealed record BlockOpened(long Seq, int BlockIndex, TextBlockKind Kind) : ThreadDelta;
/// <summary>Text to append to the tail block. At most one per message per batch.</summary>
public sealed record TailTextAppended(long Seq, int BlockIndex, string Text) : ThreadDelta;
/// <summary>The parsed block that replaces the tail's plain text, once. It never changes again.</summary>
public sealed record BlockClosed(long Seq, int BlockIndex, TextBlock Block) : ThreadDelta;
public sealed record MessageClosed(long Seq, bool WasInterrupted) : ThreadDelta;
/// <summary>The thread was deleted; the subscription then completes.</summary>
public sealed record ThreadRemoved : ThreadDelta;

/// <summary>Everything to apply in one dispatcher post. The service sends at most 30 a second per subscription.</summary>
public sealed record ThreadDeltaBatch(IReadOnlyList<ThreadDelta> Deltas);

public abstract record StartThreadResult;
public sealed record ThreadStarted(ThreadId Id) : StartThreadResult;
/// <summary>Nothing was created; the draft is kept.</summary>
public sealed record ThreadRefused(SendBlock Reason) : StartThreadResult;

/// <summary>One row of the event log panel. Carries sizes and names, never message text.</summary>
public sealed record EventLogField(string Name, string Value);
public sealed record EventLogRow(long Seq, DateTimeOffset At, string Kind, string? StepExecutionId, IReadOnlyList<EventLogField> Fields);
public sealed record EventLogPage(IReadOnlyList<EventLogRow> Rows, bool HasOlder);
/// <param name="IsReset">True for the first batch: replace what is shown.</param>
public sealed record EventLogBatch(bool IsReset, IReadOnlyList<EventLogRow> Rows, bool HasOlder);

/// <summary>Commands return once accepted; what they cause arrives on the delta stream (proposal 0001, section 4).</summary>
public interface IThreadService
{
    /// <summary>Creates the thread record with its first message and starts the turn. The thread record is created here, not when the form opens.</summary>
    Task<StartThreadResult> StartAsync(ThreadSource source, string text, CancellationToken cancellationToken);
    /// <summary>Returns <see cref="SendBlock.None"/> when accepted. Refused while the thread is working.</summary>
    Task<SendBlock> SendAsync(ThreadId thread, string text, CancellationToken cancellationToken);
    /// <summary>Stops the running turn; the thread becomes Stopped with reason Paused. A later SendAsync continues it.</summary>
    Task PauseAsync(ThreadId thread, CancellationToken cancellationToken);
    /// <summary>Removes everything section 3.5 lists. Completes when all of it is gone.</summary>
    Task DeleteAsync(ThreadId thread, CancellationToken cancellationToken);

    /// <summary>The newest <paramref name="newestItems"/> items as a ThreadReset, then changes, until cancelled or the thread is removed.</summary>
    IAsyncEnumerable<ThreadDeltaBatch> ObserveAsync(ThreadId thread, int newestItems, CancellationToken cancellationToken);
    Task<ThreadPage> ReadOlderAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);

    IAsyncEnumerable<EventLogBatch> ObserveEventLogAsync(ThreadId thread, int newestRows, CancellationToken cancellationToken);
    Task<EventLogPage> ReadOlderEventsAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken);
}
```

```csharp
namespace Saffron.Contracts.Workspace;

using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;

public sealed record ThreadRow(ThreadId Id, string Title, ThreadState State, ThreadStateReason Reason);
/// <summary>Always empty from the engine in slice 1; the side panel still draws it for the fixtures.</summary>
public sealed record ProjectRow(string Id, string Name, IReadOnlyList<ThreadRow> Threads);

public abstract record WorkspaceSelection;
public sealed record NewThreadSelected(ThreadSource Source) : WorkspaceSelection;
public sealed record ThreadSelected(ThreadId Id) : WorkspaceSelection;

/// <summary>The side panel's footer line: the default provider and how it is signed in.</summary>
public sealed record ProviderFooter(string ProviderName, string CredentialLabel, ProviderConnection Connection);

public sealed record WorkspaceSnapshot(
    IReadOnlyList<ThreadRow> Scratchpad, IReadOnlyList<ProjectRow> Projects,
    WorkspaceSelection Selection, int NeedsYouCount, ProviderFooter? Footer);

public abstract record WorkspaceDelta;
public sealed record WorkspaceReset(WorkspaceSnapshot Snapshot) : WorkspaceDelta;
/// <param name="ProjectId">Null for a Scratchpad thread.</param>
/// <param name="Index">Where the row sits in its list after the change.</param>
public sealed record ThreadRowChanged(ThreadRow Row, string? ProjectId, int Index) : WorkspaceDelta;
public sealed record ThreadRowRemoved(ThreadId Id) : WorkspaceDelta;
public sealed record SelectionChanged(WorkspaceSelection Selection) : WorkspaceDelta;
public sealed record NeedsYouCountChanged(int Count) : WorkspaceDelta;
public sealed record ProviderFooterChanged(ProviderFooter? Footer) : WorkspaceDelta;
public sealed record WorkspaceDeltaBatch(IReadOnlyList<WorkspaceDelta> Deltas);

/// <param name="OtherWorkingThreads">For the line under the composer ("Runs now. One other thread is working.").</param>
public sealed record NewThreadState(ThreadSource Source, ThreadLocation Location, string DraftText, ComposerState Composer, int OtherWorkingThreads);

public interface IWorkspaceService
{
    /// <summary>A WorkspaceReset first, then changes.</summary>
    IAsyncEnumerable<WorkspaceDeltaBatch> ObserveAsync(CancellationToken cancellationToken);
    /// <summary>Remembered across launches. At launch the selection is the last opened thread, or a new Scratchpad thread.</summary>
    Task SelectAsync(WorkspaceSelection selection, CancellationToken cancellationToken);
    /// <summary>The draft and what a thread from this source would start with. Changes while the form is open arrive here.</summary>
    IAsyncEnumerable<NewThreadState> ObserveNewThreadAsync(ThreadSource source, CancellationToken cancellationToken);
    /// <summary>The half-written task, one per source. The caller debounces; an empty text removes the draft.</summary>
    Task SaveDraftAsync(ThreadSource source, string text, CancellationToken cancellationToken);
}
```

```csharp
namespace Saffron.Contracts.Providers;

using Saffron.Contracts.Common;

public readonly record struct ProviderId(string Value);

public enum ProviderConnection { NotConnected, Connected, CredentialRejected, SecretStoreUnavailable, SecretStoreLocked, RuntimeMissing }

/// <param name="Kind">Opaque id of the credential kind; pass it back to SaveCredentialAsync.</param>
/// <param name="Label">What the card calls it. It comes from the adapter.</param>
/// <param name="EntryHint">The entry field's placeholder, which may name the adapter's own tooling. It comes from the adapter.</param>
public sealed record CredentialCard(string Kind, string Label, string EntryHint, bool IsStored);

public enum RuntimeState { Found, Missing, Unusable }
/// <summary>A program on the user's machine the provider needs. Null on a provider that needs none.</summary>
/// <param name="IsTestedVersion">False when the version is outside the range the adapter was tested with (R-002).</param>
public sealed record RuntimeCard(string Name, RuntimeState State, string? Version, bool IsTestedVersion);

public sealed record ModelChip(string Alias, bool IsDefault);

public sealed record ProviderCard(
    ProviderId Id, string Name, bool IsDefault, ProviderConnection Connection, SecretStoreProblem StoreProblem,
    CredentialCard Credential, RuntimeCard? Runtime, IReadOnlyList<ModelChip> Models);

public enum CredentialSaveOutcome { Saved, Empty, Malformed, StoreUnavailable }
public sealed record CredentialSaveResult(CredentialSaveOutcome Outcome, SecretStoreProblem StoreProblem = SecretStoreProblem.None);

public interface IProviderSettings
{
    /// <summary>The whole list each time something changes. Small, so there are no deltas.</summary>
    IAsyncEnumerable<IReadOnlyList<ProviderCard>> ObserveAsync(CancellationToken cancellationToken);
    /// <summary>Stores the credential in the keychain and nowhere else. May show the keychain's unlock prompt.</summary>
    Task<CredentialSaveResult> SaveCredentialAsync(ProviderId provider, string credentialKind, SecretText value, CancellationToken cancellationToken);
    /// <summary>Deletes the keychain item. Threads keep their history.</summary>
    Task<SecretStoreProblem> DisconnectAsync(ProviderId provider, CancellationToken cancellationToken);
    /// <summary>Looks again for the runtime and the keychain. <paramref name="mayPrompt"/> lets the keychain show its unlock prompt.</summary>
    Task RefreshAsync(ProviderId provider, bool mayPrompt, CancellationToken cancellationToken);
}
```

The existing `Saffron.Contracts.Input` and `Saffron.Contracts.Windowing` types are unchanged.
`ISettingsService`, `IChangesService`, `ITerminalService` and the libraries the plan's table names
are not written until a slice needs them.

### 2.2 The provider interface (`Saffron.Core.Providers`)

Trimmed to slice 1. Every later addition named in the comments is a new member, a new optional
`init` property or a new `ProviderEvent` subtype; nothing here is renamed or removed in slice 2.
Core's `switch` over `ProviderEvent` has a default arm that logs the unknown type name, so a new
subtype cannot break an older consumer.

```csharp
namespace Saffron.Core.Providers;

using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Secrets;

/// <summary>What an adapter can and cannot produce. Core reads these; it never asks which adapter it has.</summary>
/// <param name="StreamsToolOutput">False for the CLI adapter: output arrives with the tool result (S3 part g).</param>
/// <param name="ReportsExitCodes">False for the CLI adapter: a failed command is text and an error flag (S3).</param>
/// <param name="StreamsThinkingText">False for the CLI adapter: thinking deltas carry a token estimate and no text (S3).</param>
public sealed record ProviderCapabilities(bool ExecutesTools, bool StructuredOutput, bool Resume, bool StreamsToolOutput, bool ReportsExitCodes, bool StreamsThinkingText);

public sealed record ModelInfo(string Alias, bool IsDefault);

/// <param name="Id">Opaque to Core and the UI, for example the id the Providers card passes back.</param>
public sealed record CredentialKind(string Id, string Label, string EntryHint, SecretKey Key);
public enum CredentialShape { Ok, Empty, Malformed }

/// <summary>How a provider signs in: what the Providers card draws.</summary>
public interface ICredentialScheme
{
    IReadOnlyList<CredentialKind> Kinds { get; }
    /// <summary>A local check of shape only. It makes no network call.</summary>
    CredentialShape Check(CredentialKind kind, SecretText value);
}

public sealed record RuntimeProbe(string Name, RuntimeState State, string? Version, bool IsTestedVersion);

public readonly record struct RunId(string Value);

public abstract record SessionRef;
/// <summary>The adapter must start a session with exactly this id, so Core knows it before the first event.</summary>
public sealed record NewSession(Guid Id) : SessionRef;
public sealed record ResumeSession(string Handle) : SessionRef;

/// <param name="Connect">From spawn to a verified session.</param>
/// <param name="Idle">Longest silence allowed while a turn is open. Slice 2 suspends it while a tool call or an approval is pending (S3: the stream is silent then).</param>
public sealed record TurnTimeouts(TimeSpan Connect, TimeSpan Idle)
{
    public static TurnTimeouts Default { get; } = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(180));
}

public sealed record TurnRequest
{
    public required RunId RunId { get; init; }
    public required SessionRef Session { get; init; }
    public required string UserMessage { get; init; }
    public required string ModelAlias { get; init; }
    /// <summary>The thread's own folder. The same folder on every turn: the CLI finds a session by it (S3 part f).</summary>
    public required string WorkingDirectory { get; init; }
    /// <summary>A folder Saffron owns where the adapter's runtime keeps its files for this thread.</summary>
    public required string ProviderStateDirectory { get; init; }
    public required CredentialKind Credential { get; init; }
    /// <summary>Empty in slice 1. An adapter that is given a tool it does not support for this slice throws NotSupportedException before starting anything.</summary>
    public IReadOnlyList<string> GrantedTools { get; init; } = [];
    public TurnTimeouts Timeouts { get; init; } = TurnTimeouts.Default;
    // Slice 2 and later, each an optional init property: InstructionsFile, ExtraReadableDirectories,
    // McpEndpoint, PermissionMode, PermissionRules, OutputSchema, Limits.
}

/// <summary>What Core does for a running turn. Slice 2 adds RequestPermissionAsync and ExecuteToolAsync.</summary>
public interface ITurnHost
{
    /// <summary>The credential, read from the keychain now and not cached. Never prompts.</summary>
    ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken);
}

public enum LimitState { Allowed, Warning, Rejected }

/// <summary>Counts the provider reported for one turn. No cost figure: on a subscription it is notional (S3).</summary>
public sealed record TurnUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, TimeSpan Duration, TimeSpan ProviderDuration);

/// <summary>A closed set. Exactly one TurnCompleted or TurnFailed ends every stream that is not cancelled.</summary>
public abstract record ProviderEvent;
/// <summary>The session exists and passed the adapter's start-up checks. Nothing before this is shown to the user.</summary>
public sealed record SessionStarted(string SessionHandle, string RuntimeVersion) : ProviderEvent;
public sealed record MessageStarted : ProviderEvent;
public sealed record TextDelta(string Text) : ProviderEvent;
/// <summary>The whole text of the message that just ended. It is the durable text; if it differs from the deltas, it wins.</summary>
public sealed record MessageCompleted(string Text) : ProviderEvent;
public sealed record LimitStatus(LimitState State, DateTimeOffset? ResetsAt) : ProviderEvent;
public sealed record UsageReported(TurnUsage Usage) : ProviderEvent;
public sealed record TurnCompleted : ProviderEvent;
/// <param name="Code">A short machine code for the log and the event row, for example "api_status_429" or "init_mcp_servers". Never provider prose.</param>
public sealed record TurnFailed(RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter, string Code) : ProviderEvent;
// Slice 2 adds: ToolCallStarted(id, name, input), ToolResult(id, isError, text, int? ExitCode),
// StructuredResult(json), ThinkingProgress(estimatedTokens). There is deliberately no tool-output-chunk
// event and no non-nullable exit code: an adapter that has them says so in ProviderCapabilities.

public sealed record SessionDataRef(string? SessionHandle, string WorkingDirectory, string ProviderStateDirectory, string ThreadKey);

public interface IProvider
{
    ProviderId Id { get; }
    /// <summary>The provider's name as the user sees it. The only place it is written is the adapter.</summary>
    string DisplayName { get; }
    ProviderCapabilities Capabilities { get; }
    ICredentialScheme Credentials { get; }
    Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken);
    /// <summary>Whether the program the adapter drives is installed, and its version.</summary>
    Task<RuntimeProbe> ProbeRuntimeAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Runs one turn. A provider failure is a TurnFailed event, never an exception. Cancelling stops the turn:
    /// every process the adapter started is dead before the enumerator completes with OperationCanceledException.
    /// </summary>
    IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken);
    /// <summary>Removes every file the adapter's runtime wrote for a thread, inside and outside the state directory.</summary>
    Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken);
    // Slice 5 adds CompleteAsync (a call with no tools, for the commit message draft).
}
```

What S3 found, and where each finding lands:

| Finding ([S3](../../spikes/s3-cli/RESULT.md)) | In the contract |
|---|---|
| No output from a running command until its result (g) | No chunk event; `StreamsToolOutput` |
| No numeric exit code for a command | Slice 2's `ToolResult.ExitCode` is nullable; `ReportsExitCodes` |
| Thinking deltas have no text | No thinking-text event; `StreamsThinkingText` |
| Failures arrive as `subtype: "success"` with `is_error` | The adapter never reads `subtype`; Core only ever sees `TurnCompleted` or `TurnFailed` |
| `init` on every turn, to be checked | `SessionStarted` is emitted only after the check passes (section 4.3) |
| A command outlives a killed CLI | The cancellation rule on `StreamAsync`; section 4.5 |
| Resume needs the same working directory and config directory | Both are per thread and passed on every `TurnRequest` |
| The stream is silent during an approval or a command | `TurnTimeouts.Idle` is documented as suspended then |

## 3. Storage

### 3.1 Files

`<data>` is the app-data folder from `AppPaths` (`~/.local/share/saffron` on Linux). `IAppPaths`
gains the members the engine needs; nothing outside `AppPaths` builds these paths.

| Path | What | Created by |
|---|---|---|
| `<data>/saffron.db` (+ `-wal`, `-shm`) | The database | Storage, at first start |
| `<data>/saffron.db.pre-migration` | The copy taken before a migration | Storage, section 3.4 |
| `<data>/scratch/<threadId>/` | The thread's working directory. Empty: the agent has no tools | Core, when the thread is created |
| `<data>/provider/claude/threads/<threadId>/` | The CLI's configuration directory for this thread | The adapter, at first spawn |
| `<data>/logs/` | As slice 0 | unchanged |

`<data>`, `scratch/` and `provider/` are created with mode 0700 and the database files with 0600 on
Linux (R-010 relies on the OS account; this stops another account on the same machine).
A thread id is `Guid.CreateVersion7().ToString("N")`: 32 lower-case hex characters, so it survives
unchanged in any folder name the CLI derives from a path (section 3.5).

### 3.2 Schema (`Migrations/0001_initial.sql`)

```mermaid
erDiagram
    THREAD ||--o{ EVENT : logs
    THREAD ||--o| MESSAGE_IN_FLIGHT : "streams into"
    THREAD {
        text id PK
        text project_id "null for Scratchpad"
        text title
        text state
        text state_reason
        text provider_id
        text model_alias
        text provider_session "null until the first SessionStarted"
        int created_at
        int updated_at
    }
    EVENT {
        text thread_id PK
        int seq PK
        text step_execution_id
        text kind
        int ts
        text payload_json
    }
    MESSAGE_IN_FLIGHT {
        text thread_id PK
        int seq PK "reserved for the message event"
        text step_execution_id
        text run_id
        int started_at
        int checkpointed_at
        text text
    }
    DRAFT {
        text scope PK
        text text
        int updated_at
    }
    SETTING {
        text key PK
        text value_json
        int updated_at
    }
    SCHEMA_VERSION {
        int version PK
        int applied_at
        text script_sha256
    }
```

```sql
CREATE TABLE schema_version (
    version       INTEGER PRIMARY KEY,
    applied_at    INTEGER NOT NULL,
    script_sha256 TEXT    NOT NULL
) STRICT;

CREATE TABLE thread (
    id               TEXT PRIMARY KEY,
    project_id       TEXT,
    title            TEXT    NOT NULL,
    state            TEXT    NOT NULL CHECK (state IN ('draft','queued','working','needs_you','failed','done','stopped')),
    state_reason     TEXT,
    provider_id      TEXT    NOT NULL,
    model_alias      TEXT    NOT NULL,
    provider_session TEXT,
    created_at       INTEGER NOT NULL,
    updated_at       INTEGER NOT NULL
) STRICT;

CREATE TABLE event (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    seq               INTEGER NOT NULL,
    step_execution_id TEXT,
    kind              TEXT    NOT NULL,
    ts                INTEGER NOT NULL,
    payload_json      TEXT    NOT NULL,
    PRIMARY KEY (thread_id, seq)
) STRICT, WITHOUT ROWID;

CREATE TABLE message_in_flight (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    seq               INTEGER NOT NULL,
    step_execution_id TEXT    NOT NULL,
    run_id            TEXT    NOT NULL,
    started_at        INTEGER NOT NULL,
    checkpointed_at   INTEGER NOT NULL,
    text              TEXT    NOT NULL,
    PRIMARY KEY (thread_id, seq)
) STRICT, WITHOUT ROWID;

CREATE TABLE draft (
    scope      TEXT PRIMARY KEY,      -- 'scratchpad', later 'project:<id>'
    text       TEXT    NOT NULL,
    updated_at INTEGER NOT NULL
) STRICT;

CREATE TABLE setting (
    key        TEXT PRIMARY KEY,
    value_json TEXT    NOT NULL,
    updated_at INTEGER NOT NULL
) STRICT;
```

Times are Unix milliseconds, UTC. `seq` starts at 1 per thread and is allocated in memory by Core
(the one writer makes that safe); at load it is the highest `seq` in `event` and
`message_in_flight` plus one. Columns the plan's diagram has and slice 1 never writes
(`position_json`, `workspace_json`, `permission_mode`, `schedule_id`, `blob_ref`) and the tables
`project`, `thread_snapshot`, `step_execution`, `permission_rule`, `git_snapshot` are not created;
the slice that first writes one adds it in its own numbered script. `provider_session` sits on
`thread` because a single-agent thread has one session; it moves to `step_execution` with slice 4.

Setting keys in slice 1: `workspace.selection` (the last opened thread, or the new-thread form) and
`provider.<id>.auth` (`ok` or `rejected`, and when). Nothing else.

Event kinds slice 1 writes, with their payloads (source-generated `System.Text.Json`, one record
per kind in `Saffron.Core`). The thread view and the event log panel are both projections of these.

| Kind | Payload | Written |
|---|---|---|
| `message` | `role` (`user` or `agent`), `text`, and for an agent `interrupted` | User: at send. Agent: when the message closes |
| `step_started` | `agent` (`assistant`), `model` (the alias), `run_id`; on a workflow step that starts again, `resumed` (`true`: sent only words, in its session; `false`: sent everything again; ADR 0065, point 4) | Before the provider is called |
| `step_finished` | `outcome` (`completed`, `failed`, `interrupted`); `session_began` (`false` when the turn ended before its session began, `true` when it began and a workflow's step did not complete, else absent; ADR 0069, amendment 7); `stopped` (`true` beside it when the user stopped that turn, else absent) | After the turn ends |
| `usage` | The `TurnUsage` counts | With `UsageReported` |
| `state_changed` | `from`, `to`, `reason` | On every state change |
| `error` | `kind`, `retryable`, `retry_after`, `code` | With `TurnFailed`, a refused start after the record exists, or recovery |

### 3.3 Write path

As the plan's section 6 has it, made concrete:

- **One writer.** One task owns the only write connection and drains a bounded
  `Channel<WriteCommand>` (capacity 4,096, the producer waits when it is full). Readers use their
  own read-only connections. Pragmas on every connection: `journal_mode=WAL`,
  `synchronous=NORMAL`, `foreign_keys=ON`, `busy_timeout=5000`.
- **Batching.** The writer groups what is waiting into one transaction and commits at most 50 ms
  after the oldest command in it arrived. A caller's cost for an ordinary append is the enqueue
  (budget: p95 1 ms).
- **Flush.** A command marked `Flush` commits at once and its task completes after the commit.
  Flushed in slice 1: the thread row and the user's `message`, every `state_changed`,
  `step_started`, the closing of an agent message, `step_finished`, deletion. Slice 2 adds
  `tool_call` ("durable before it runs").
- **Text deltas are never rows.** When a message opens, Core reserves the next `seq` and the writer
  inserts one `message_in_flight` row. While it streams, Core enqueues a checkpoint (the whole
  text so far) when 200 ms have passed since the last one; the writer keeps only the newest
  checkpoint per message in a batch. 200 ms plus the 50 ms batch is the 250 ms window. When the
  message closes, one transaction inserts the `message` event at the reserved `seq` and deletes
  the in-flight row. No timer runs when nothing is streaming.
- **What the 250 ms covers.** A crash or kill of the Saffron process. With `synchronous=NORMAL`
  an operating-system crash or power loss can lose more; the plan accepts that setting.
- **Recovery at start.** For each `message_in_flight` row: insert the `message` event at its `seq`
  with `interrupted: true`, delete the row, append `step_finished` (`interrupted`), `error`
  (`Interrupted`, retryable) and `state_changed` to `failed`. A thread still `working` with no
  in-flight row gets the same last three. This is "killed with the app: failed, retryable".
- **Disk full or a write error.** The writer stops the affected run as `failed` (`StorageFailed`)
  and logs the SQLite result code. Nothing is dropped silently.
- **Never on the UI thread.** `Saffron.UI` cannot reference SQLite (banned API, slice 0).

A clean quit is not a crash: `IEngineHost.StopAsync` pauses each working thread (process tree
killed, the partial message closed as `interrupted`, state `stopped` with reason `paused`) and
flushes.

### 3.4 Migrations

Numbered SQL scripts embedded in `Saffron.Storage.Sqlite`: `Migrations/NNNN_name.sql`, applied in
order at start, off the UI thread, before the first read.

1. No database file: create it and apply every script. No copy is taken.
2. `schema_version` is behind: checkpoint the WAL, copy `saffron.db` to
   `saffron.db.pre-migration`, then apply each pending script in its own transaction with its
   `schema_version` row (the script's SHA-256 recorded).
3. A script fails: close, put the copy back, return `MigrationFailedAndRestored`. The app shows the
   start-up error with the log folder and starts no thread.
4. `schema_version` is ahead of the app: return `DatabaseNewerThanApp`; nothing is written.
5. The copy is deleted at the first successful start after the one that migrated. Until then it
   still holds threads deleted since (data inventory, finding 3).

An applied script is never edited: a test recomputes each script's hash against a committed list.

### 3.5 Deleting a thread

`IThreadService.DeleteAsync` removes, in this order, and completes only when all are done:

| # | What | How |
|---|---|---|
| 1 | The running turn, if any | Cancel it; the adapter kills the process tree and the CLI has exited |
| 2 | `thread`, its `event` rows and any `message_in_flight` row | One flushed transaction; the foreign keys cascade |
| 3 | `workspace.selection`, if it names the thread | Same transaction |
| 4 | `<data>/scratch/<threadId>/` | Recursive delete |
| 5 | `<data>/provider/claude/threads/<threadId>/`: the CLI's transcript (`projects/<slug>/<session>.jsonl`, which S3 found holds the full system prompt and every message), `sessions/`, `.claude.json`, `backups/`, `plugins/` and anything else it wrote | `IProvider.DeleteSessionDataAsync`: recursive delete of the thread's state directory |
| 6 | Anything the CLI wrote for this thread under `/tmp/claude-<uid>/` (S3: task output goes there, in a folder named from the working directory) | Same call: delete each folder directly under `/tmp/claude-<uid>/` whose name contains the thread id |

Not deleted, and said so in the PIA: log lines that carry the thread id (they age out in 14 days),
the pre-migration copy (until the next successful start), and what Anthropic holds (R-013).
The draft is not part of a thread. There are no blobs, run folders, shadow refs or worktrees yet;
the slice that adds each adds a row here and a test.

Row 5 is why the configuration directory is per thread (decision A-2): deletion is the removal of
a folder Saffron created, not a search through a layout the CLI may change. Row 6 is a search, and
is **unverified** with tools off: S3 saw that folder only for shell tasks. Manual check M4 settles
whether anything is left.

**Known limits of the new-thread draft (2026-12-24, issue #83's follow-up):**

- Sent before the draft loaded, left while the thread is starting, reopened and typed in: the first form's save can
  overwrite the new words. The window is as long as making the worktree.
- A draft whose save failed after a start is shown, but is lost if the user leaves without typing.

## 4. The Claude Code CLI adapter

`Saffron.Providers.ClaudeCode` is the only project where a CLI flag, an environment variable name
of the CLI, a model alias or the word "Claude" may appear. An architecture test greps the other
production projects for `CLAUDE_`, `--setting-sources` and `claude` (case-sensitive, as a word).

### 4.1 Environment

Built from nothing, never inherited. The head captures the pass-through variables once at start-up
(the one place the environment is read) and hands them to the adapter as options.

```
CLAUDE_CONFIG_DIR=<data>/provider/claude/threads/<threadId>
CLAUDE_CODE_OAUTH_TOKEN=<from the keychain, read at spawn>
CLAUDE_CODE_SUBPROCESS_ENV_SCRUB=1
CLAUDE_CODE_DISABLE_AUTO_MEMORY=1
CLAUDE_CODE_DISABLE_CLAUDE_MDS=1
CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
DISABLE_TELEMETRY=1
DISABLE_ERROR_REPORTING=1
```

The last three are for risk R-015 and were added while the slice was built. The CLI's documentation
says the first stops "auto-updates, telemetry, error reporting" and other nonessential traffic, the
second opts out of usage metrics (and is what stops the built-in telemetry plugin sending), and the
third opts out of error reports; the second and third are named as well so that a later narrowing
of the first does not turn them back on. Observed with no token on CLI 2.1.332: with them the CLI
reports `analytics_disabled: true`, does not list `cc-plugin-telemetry`, and asks for no host;
without them it reports analytics on, lists the plugin and asks for `api.anthropic.com` once.
**Unverified:** what the CLI sends during a turn on a real token. No such run has been measured.

Passed through by name when set, and nothing else: `PATH`, `HOME`, `USER`, `LOGNAME`, `LANG`,
`LC_ALL`, `LC_CTYPE`, `TZ`, `TMPDIR`, `SSL_CERT_FILE`, `SSL_CERT_DIR`, `NODE_EXTRA_CA_CERTS`,
`HTTPS_PROXY`, `HTTP_PROXY`, `ALL_PROXY`, `NO_PROXY` and the lower-case forms of the last four.
No other `CLAUDE*` variable, no `ANTHROPIC*` variable, no `DBUS_SESSION_BUS_ADDRESS`, no
`XDG_RUNTIME_DIR`.

S3 ran with everything inherited except `CLAUDE*` and `ANTHROPIC*`. An allow-list is what
[0006](../decisions/0006-provider-interface-claude-code-cli-first.md) asks for ("built from a known
list"). As built: the CLI starts under the allow-list and writes its `init` with no token; a real
child was seen to receive only the names above (test
`A_child_ends_by_itself_when_its_standard_input_is_closed_and_gets_only_the_built_environment`).
**Unverified:** that it authenticates and completes a request under it; that needs the token. If it
will not, the missing variable is added to the list by name; the adapter never falls back to
inheriting.

The first five `CLAUDE_*` lines are the contract in ADR 0006, except that the configuration directory is
a per-thread folder inside `provider/claude/` (decision A-2). The scrub variable has no effect
while tools are off; it is set so the contract does not change when slice 2 turns them on.

### 4.2 Arguments

Passed as an argument list, never through a shell. The executable is `claude`, found on the
captured `PATH`; its absolute path is not logged.

```
claude -p --verbose
  --input-format stream-json --output-format stream-json --include-partial-messages
  --setting-sources ""
  --strict-mcp-config
  --disable-slash-commands
  --tools ""
  --model <alias>
  --session-id <uuid>          first turn of a thread
  --resume <session handle>    every later turn
```

Working directory: `<data>/scratch/<threadId>/`.

This is S3's run `a-session` flag for flag, plus the session flags from `x-session-id` and part
(f). Not passed in slice 1, each because its subject does not exist yet: `--mcp-config` and
`--permission-prompt-tool` (no bridge), `--settings` with `ask` and `deny` rules (no tool to ask
about or deny; decision A-5), `--append-system-prompt-file` (no agent files), `--json-schema`,
`--max-turns`, `--add-dir`. Never passed: `--bare`, `--safe-mode`.

One process per turn. The adapter writes one line to standard input,
`{"type":"user","message":{"role":"user","content":[{"type":"text","text":"…"}]}}`, keeps standard
input open until the `result` line, closes it, and waits up to 5 s for the exit (S3 measured
about 0.7 s) before killing the tree. Lines are parsed as JSON objects and read by key: key order
is not fixed, and unknown keys and unknown line types are ignored.

### 4.3 What is verified on every `init` event

The CLI emits `system/init` at the start of every turn. The adapter checks each one before it
emits `SessionStarted`. Any mismatch kills the tree and ends the turn with
`TurnFailed(RuntimeIncompatible, retryable: false, code: "init_<field>")`: a CLI update that
changes what a flag covers shows up as a failed turn, and as a failure of every later turn.

**What the check does not do.** The CLI writes `init` only after it has read the user's message
from standard input (S3). So the check detects a broken contract after the first message of that
turn has been handed to the CLI; it does not prevent that turn. On the turn where a CLI update
first loads something it should not, or stops honouring a variable, that one message has already
reached a CLI that was not as expected, and the CLI may have acted on it before the adapter kills
it. Nothing of the turn is shown and no later turn starts. Preventing the first one needs a start
with no message that is checked before any message is written; that is a slice 2 entry condition.

| `init` field | Must be | Why |
|---|---|---|
| `mcp_servers` | empty | `--strict-mcp-config` with no config file. Slice 2 changes this to "exactly the bridge" |
| `tools` | empty | `--tools ""`. Recorded empty in the owner's S3 token run and in workstream A's no-token run under this contract; the latter is the committed fixture. It is not relaxed to "anything" |
| `skills` | empty | `--disable-slash-commands`, `--setting-sources ""` |
| `slash_commands` | empty | same |
| `memory_paths` | absent or empty | `CLAUDE_CODE_DISABLE_AUTO_MEMORY=1` |
| `analytics_disabled` | `true`. Absent or anything else fails | The three telemetry variables of section 4.1 (R-015). A CLI that drops the field fails every turn until the adapter is changed: that is intended, not relaxed |
| `plugins` | a list, every entry an object with a string `name`, none named `cc-plugin-telemetry`. A missing list, or one that cannot be read in full, fails | The same; the check fails closed |
| `cwd` | the thread's scratch folder | resume depends on it |
| `session_id` | the id asked for, or the handle resumed | Core stored it before the event |

Recorded and not enforced: `claude_code_version` (compared with the tested range, which starts as
2.1.332 alone; outside it the Providers card says so, R-002), the other built-in plugin names
(logged), `agents` (built-in, unreachable without the Agent tool) and `sandbox_enabled`
(S5: true whenever the scrub is on; slice 2 decides whether to enforce it).

### 4.4 How failures reach the user

The adapter reads `is_error` and `api_error_status` on `result`, never `subtype`. Core stores an
`error` event and sets the thread `failed`; the UI writes the sentence from the kind.

| Situation | Detected by | `RunErrorKind` | What the user sees |
|---|---|---|---|
| No token stored | Core, before any spawn | `CredentialMissing` | The composer is blocked: "Add your Claude token in Settings to start a thread." with a button to Providers. No thread is created |
| Keychain unavailable or locked | Core, from `ISecretStore` | `SecretStoreUnavailable` | Section 5.3 |
| CLI not installed | `ProbeRuntimeAsync` at start and when Providers opens; `Win32Exception` at spawn | `RuntimeMissing` | Composer blocked: "Claude Code isn't installed, or isn't on your PATH." The Providers card shows the CLI row as not found |
| CLI reports it is not logged in (the token was not accepted before any request) | `result` with `is_error`, no `api_error_status`, and the text starting "Not logged in" | `CredentialRejected` | As the next row |
| Token rejected | `result` with `is_error` and `api_error_status` 401 | `CredentialRejected`, not retryable | An error row in the thread: "Anthropic didn't accept your Claude token." with a button to Providers. The card shows "Token rejected" until a token is saved. `provider.<id>.auth` is set to `rejected` |
| Usage limit | A `rate_limit_event` with `status: "rejected"` (its `resetsAt` is kept), then `result` with `is_error` and `api_error_status` 429 | `UsageLimit`, retryable, `RetryAfter` | "You've reached your plan's usage limit. It resets at 12:30. Send a message after that to continue." The time is formatted by the UI from `RetryAfter` |
| Unknown model | `api_error_status` 404 | `ModelUnavailable` | "This model isn't available on your plan." |
| Any other error result | `is_error` | `ProviderError`, retryable | "The run stopped because of a provider error. Send a message to try again." |
| The process ends with no `result` | Exit observed (code 1, 137, any) | `ProcessExited`, retryable | "The run stopped unexpectedly. Send a message to continue." |
| No `init` within `Connect`, or silence longer than `Idle` | Timers on the adapter's clock | `TimedOut`, retryable | "The run stopped responding." |
| `init` check failed, or a line that should parse does not | Section 4.3 | `RuntimeIncompatible` | "This version of Claude Code doesn't behave the way Saffron expects." with the version, and a pointer to Providers |
| The user pressed Pause, or quit | Cancellation | (no error) | The partial message, marked interrupted; state Stopped |

The "Not logged in" match is the one place a string from the CLI decides anything. It lives in the
adapter with a recorded fixture; if the wording changes the result is still an error, as
`ProviderError`. Saffron never tells the user to run `claude login`: it uses its own configuration
directory and its own token, and the user's own CLI login is not involved.

The provider's name in these sentences is `ProviderCard.Name`, "Claude token" is
`CredentialCard.Label` and "Claude Code" is `RuntimeCard.Name`. None of the three is written in
`Saffron.UI`: the sentences there are templates with those values put in.

### 4.5 Stopping

Pause, delete, quit and every failure path end the same way: the adapter writes the interrupt
request S3 measured (`{"type":"control_request","request_id":"…","request":{"subtype":"interrupt"}}`,
undocumented), waits up to 2 s for the `result`, closes standard input, waits up to 5 s for the
exit, then kills the process tree. In slice 1 the tree is `Process.Kill(entireProcessTree: true)`
behind `IProcessLauncher`. With tools off the CLI has no children; slice 2, which has, owes a
process group on Unix and a job object on Windows, because a descendant that has been re-parented
is not found by walking the tree. If Saffron itself is killed, the CLI sees its standard input
close and exits (S3).

### 4.6 What is logged

Source-generated `[LoggerMessage]` only, inside a scope carrying `threadId`, `runId` and
`stepExecutionId`. Event id ranges: Core 1000, heads 2000 (both in use), Storage 3000, the adapter
4000, secrets 5000, UI 6000.

| Logged | Fields |
|---|---|
| Turn started | new or resumed session, model alias, count of pass-through variables present |
| Process started, process exited | exit code, milliseconds alive |
| `init` verified, or which field failed | CLI version, counts of `mcp_servers`, `tools`, `skills`, `slash_commands`; the built-in plugin names; `sandbox_enabled` |
| First text delta | milliseconds since spawn |
| Turn ended | outcome, the `TurnUsage` counts and durations, characters of text |
| Turn failed | `RunErrorKind`, `Code`, `api_error_status`, exit code |
| Limit state changed | `LimitState` (no utilisation figure is kept or logged) |
| Tree killed | reason (pause, delete, timeout, quit) |
| Standard error | byte count, and a leading `[claude-code:<tag>]` tag when the line has one. Never the line |
| Store | migration applied (version), batch sizes and commit time at debug level, SQLite result code on failure |
| Secret store | operation, outcome (`Found`, `NotFound`, `Unavailable` and the problem), milliseconds. Never the key's id or the value |

Never logged, by rule in `AGENTS.md`: the token, message text, a line of the stream, standard
error content, an environment value, an absolute path (the working directory is logged as
`scratch/<threadId>`). The redaction test (AC-14) searches for a seeded token and a canary phrase.

## 5. Secrets

### 5.1 The interface (`Saffron.Core.Secrets`)

The plan puts `ISecretStore` in `Saffron.Platform`. `Saffron.Platform` references `Saffron.Core`,
and Core is the caller, so the interface lives in Core and the implementations in the platform
projects (decision A-3).

```csharp
namespace Saffron.Core.Secrets;

using Saffron.Contracts.Common;

/// <summary>Maps to the keychain attributes service=saffron, kind, id (ADR 0007).</summary>
public readonly record struct SecretKey(string Kind, string Id);

/// <summary>Whether an operation may make the keychain show its own unlock prompt. Only something the user just did may.</summary>
public enum SecretPrompt { Never, Allowed }

public abstract record SecretReadResult;
public sealed record SecretFound(SecretText Value) : SecretReadResult;
/// <summary>The keychain answered, and it has no such item. Never returned for a locked keychain.</summary>
public sealed record SecretNotFound : SecretReadResult;
public sealed record SecretUnavailable(SecretStoreProblem Problem) : SecretReadResult;

public interface ISecretStore
{
    Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);
    /// <summary>Returns <see cref="SecretStoreProblem.None"/> when stored. There is no other place it can be stored.</summary>
    Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken);
    /// <summary>Deleting an item that does not exist is a success.</summary>
    Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);
}
```

The token's key is `SecretKey("claude-token", "default")`, defined by the adapter's
`ICredentialScheme`. Nothing caches a `SecretFound`: the token is read at each spawn and dropped.

### 5.2 Linux: `LibsecretSecretStore` (`src/Saffron.Platform.Linux/Secrets/`)

As [S5](../../spikes/s5-keychain/RESULT.md) recommends and ADR 0007's amendment records:

- `[LibraryImport]` on `libsecret-1.so.0`, the non-varargs functions
  (`secret_password_storev_sync`, `secret_password_lookupv_sync`, `secret_password_clearv_sync`)
  with a glib `GHashTable` for the attributes, schema `org.freedesktop.Secret.Generic`. No
  `secret-tool`, no D-Bus library, no new package. `AllowUnsafeBlocks` is already on in that
  project.
- Calls run on a dedicated thread (they block while a prompt is open) and pass a `GCancellable`
  tied to the `CancellationToken`.
- Before any call: is there a session bus (`DBUS_SESSION_BUS_ADDRESS` set, or
  `$XDG_RUNTIME_DIR/bus` exists)? Both are captured by the head at start-up. If not,
  `NoSessionBus`, and libsecret is not called (S5: with a display and no bus, GDBus would try to
  start one).
- Errors map by `GError` domain and code: no provider on the bus is `NoProvider`; a missing
  library is `LibraryMissing`; anything else is `Failed`.
- **The locked trap.** A lookup that returns nothing is followed by a search that lists locked
  matches without unlocking. A locked match means `SecretUnavailable(Locked)`, never
  `SecretNotFound`. With `SecretPrompt.Allowed` the store asks the service to unlock first.
  **Unverified:** S5 described this and did not build it; workstream A proves it on S5's private
  bus with the fake prompter (`locked-cases.sh`).
- No file is written in any case. There is no fallback store.
- Tested against gnome-keyring only. KWallet as the Secret Service provider is untested (S5).

### 5.3 What the UI shows when the keychain is unavailable

No frame draws this (plan DQ-3). The minimal state built, to be replaced when it is designed (DQ-13):

- **Providers card.** The status at the right of the card's header, where the frame has
  "Connected", reads "Keychain unavailable" or "Keychain locked" with the cross mark in `danger`.
  The credential row keeps its title; its second line becomes the explanation, and the buttons
  become one:
  - `NoSessionBus`, `NoProvider`, `LibraryMissing`, `Failed`: "Saffron can't reach a system
    keychain on this computer, so it has nowhere to keep your token. Start a Secret Service
    provider such as GNOME Keyring or KWallet, then try again. Saffron never keeps a token in a
    file." Button: "Try again" (`RefreshAsync`, no prompt).
  - `Locked`: "Your keychain is locked. Unlock it to use your Claude token." Button: "Unlock"
    (`RefreshAsync` with the prompt allowed).
  - `NotSupportedOnThisPlatform`: "Keeping a token isn't built for this operating system yet."
    No button.
  The token field is not shown in any of these: there is nowhere to put what it would take.
- **Thread.** The composer is blocked with one line above it, "Saffron can't reach your keychain."
  or "Your keychain is locked.", and a button "Open Providers". No thread starts.
- **Side panel footer.** The dot is the waiting ring, and the right-hand text is "Not connected".

### 5.4 Windows and macOS

Slice 1 builds **stubs that fail closed**: `UnavailableSecretStore` in `Saffron.Platform`, which
returns `NotSupportedOnThisPlatform` from every call, registered by the `Saffron.App` head. Not
real implementations left unverified, because:

- Neither could be run. The Windows and Mac Catalyst head has never been built (R-016), spike S4
  (Keychain from a Mac Catalyst dev build) has no write-up in `spikes/`, and ADR 0007 records
  both platforms as untested.
- Keychain code that has never executed is the worst kind to ship unread: a wrong access-control
  flag or a silent fallback is a security defect nobody would see.
- The slice's end state is on Linux. On the other two the app builds, starts, and says plainly
  that it cannot keep a token.

The real stores are built with the slice that first runs on each platform (the API key path and
the Windows and macOS pass are both slice 9), after S4.

## 6. UI

All of it is `Saffron.UI` against `Saffron.Contracts`, with the three guards from slice 0 still in
force. Every size goes into `Metrics`, every text style into `TextStyles`, every colour is a
generated role. Sizes below are read from the frames; the developer re-reads them from the frame,
not from this table.

### 6.1 Surfaces, and what each is checked against

Geometry is compared with the frame's `reference/<Frame>.geometry.json` at 1440 by 900, 1 px on
any edge (ADR 0015), in all three themes; colours are sampled against the generated palette; an
overlay of the window on `reference/<Frame>.<theme>.png` goes in the PR (manual check M8).
Fixtures come from the in-memory fakes and carry the frame's own example content.

| Surface | Built | Frame and reference | Compared (design ids), and what is left out |
|---|---|---|---|
| Side panel | Title; SCRATCHPAD section with thread rows; PROJECTS section with project rows and indented thread rows (drawn from `WorkspaceSnapshot`; the engine sends none); status marks; the provider footer | `WsNew.dc.html`, `reference/WsNew.*` | `aside:Projects and threads`, the marks `Working` and `Needs you`, `Connected`. Left out: nothing in this frame |
| New thread | Header (title "New thread", location pill); the empty state (28 px mark, "Send a message to start the thread."); the composer in its new-thread form (64 px minimum input, chips, key cap, Start thread); the row under it (location chip, the "Runs now" line) | `WsNew.dc.html`, `reference/WsNew.*` | `main`, the header, `h1`, `#nt-task`, the three chips, `Start thread`, the location chip. Left out: `Diff`, `Terminal` (no diff or terminal), `New worktree`, `main` (slice 2) |
| Active thread | Header (title, Pause); the transcript on the virtual panel: user bubble, agent blocks, error row; the composer in its reply form; the event log panel | `Main.dc.html`, `reference/Main.*` | `h1`, `Pause` (size), `#dr-msg` (left, top, height), the chips `developer`, `sonnet`, `Ask before edits`, `Send` (size), the side-panel marks. Left out: the Changes panel and everything that depends on its 420 px (so right edges in the thread column are not compared), the workflow strip, step headers, the plan row, the tool box, `Open folder`, "Agents in this thread", the `@` and `/` hints |
| Providers | The Settings side panel (six rows; only Providers is built, the others open a "Not built yet." page); the page header; the first provider card: name, Default badge, status, credential row with Replace token and Disconnect, Models row | `Providers.dc.html`, `reference/Providers.*` | `aside:Settings sections`, the header, `h1`, `#pv-anthropic`, `Replace token`, `Disconnect`. Left out: the card's own box (slice 1 adds rows below the frame's), the Amazon Bedrock card and the dashed "What a provider has to supply" card (not built, DQ-27) |
| Providers, additions with no frame | Token entry; the CLI row; the data line; the rejected, unavailable and locked states | none | Built from parts the frames do draw (below). Reviewed by eye; each is a design question |
| Event log panel | Section 6.4 | none; the row style is the "Event kinds in the log" list in `WsStates.dc.html` | By eye against `reference/WsStates.*` for the row style only |
| Status marks | One `StatusMark` control: ring, bar, dot, diamond, tick, cross | `WsStates.dc.html` | Sizes by unit test against the frame's values (8, 8 by 2, 8, 7 rotated, 12 with stroke 3, 12 with stroke 3); in place through the side-panel marks above |

The minimum window size is not decided (DQ-9). Slice 1 sets a provisional 960 by 640 and checks, by
a layout test and by eye, that nothing overlaps or is clipped at that size.

**Token entry (no frame, DQ-12).** With no token stored the credential row shows, in place of the
two buttons, a field and a raised button "Save token". The field is the bordered input the same
frame draws for the Bedrock card (Geist Mono 12, padding 8 by 10, radius 8, 1 px border; S6
measured it at 355 by 34), in password mode, with the label "Claude token" as its accessible name
and the placeholder "Paste the token from `claude setup-token`", which is `CredentialCard.EntryHint`
and is written only in the adapter. Enter in the field saves. On `Saved` the field is cleared and the
row returns to the frame's two buttons; `Empty` and `Malformed` show one line under the field in
`danger`. "Replace token" swaps the row to the same field with a "Cancel" button. The view model
passes the text to `SaveCredentialAsync` as a `SecretText` and keeps no copy.

**The CLI row and the data line (DQ-14).** Under the Models row, in the frame's row style: "Claude
Code" with the version in Geist Mono, or "Not found on your PATH", or the version and "not a
version Saffron was tested with". Under that, one line of 12 px secondary text, which is PIA 0001's
condition 3: "Running a thread sends its messages, tool results and the files the agent reads to
Anthropic." (the name is `ProviderCard.Name`).

### 6.2 Custom controls needed now

| Control | Why now | Notes |
|---|---|---|
| `VirtualList` (the Saffron virtual panel) | ADR 0003: `CollectionView` cannot be used for a list that appends or streams | Section 6.3 |
| `StatusMark` | Side panel, footer, card status, error row | Shapes, never an image |
| Chip (a `ContentButton` variant) | Composer and the row under it | Label, optional chevron, mono flag. Inert in slice 1 |
| `KeyCap` | "Ctrl ↵" beside Start thread | Text from `IKeyboardService.Describe` |
| `Composer` | Both forms | `Border`, `Editor` in a `ScrollView`, the placeholder as an overlay `Label`, chips, Send |
| `Field` | Token entry | `Entry` in password mode, chrome removed |
| Side-panel row (a `ContentButton` variant) | Thread and project rows | Selected ground, 31 px child indent, tail truncation |
| Block views | Agent text | One `SelectableLabel` with spans per block; a bordered mono container for a code block |
| Text-only button classes | Pause, Save token, Replace token, Disconnect, Try again, Unlock | Stock `Button` with a stylesheet class per variant: raised, ghost, ghost-danger |

Linux corrections owed from S6, in `Saffron.Platform.Linux`, each a named file registered in
`Gtk4Backend`: `Entry` `activate` to `Completed`; the `Entry` icon slot's minimum size; `Editor`
`SetAcceptsTab(false)`, `valign` fill, the key controller (Enter, Shift+Enter, Ctrl+Enter), the
auto-size that re-measures over the next three frames and resets the scroll, scroll-bar styling;
accessible names for `Entry` and `Editor`.

Not needed until later: segmented control, switch, select and its popover layer, dashed outline,
the diff and terminal views.

Keys. The reply composer sends on Enter and inserts a line on Shift+Enter (S6). The new-thread
composer follows its frame: the key cap beside Start thread is the primary modifier with Enter, so
Enter inserts a line and Ctrl+Enter starts (DQ-21). Tab leaves the composer.

### 6.3 Streaming rules (plan section 6, as the UI must hold them)

1. **A row is a block, not a message.** The transcript's rows are: a user bubble, each block of an
   agent message, an error row. A closed block is frozen: its row is never measured again.
2. **Only the tail block changes.** `TailTextAppended` sets `Text` on one `Label`. While a block
   streams it is plain text.
3. **One post per batch.** The view model receives at most 30 `ThreadDeltaBatch` a second and
   applies each in one dispatcher post. Coalescing is Core's job (section 2.1); the view model adds
   no timer of its own.
4. **Markdown never runs on the UI thread.** Core parses a block when it closes and sends
   `BlockClosed`; the view replaces the plain text with spans once.
5. **Stick to the bottom is a flag on the list**, cleared when the user scrolls up and set again
   at the bottom. It is applied after the layout pass that follows a batch (S2: a scroll requested
   before GTK has the new extent lands one update short). There is no scroll call per token.
   Exception (feature 0027): a card that waits for the user (approval, sign-off, rounds) sets the flag
   again once per request, so it comes into view even after a scroll up.
6. **The panel measures dirty rows only**, keeps a prefix sum of heights with an estimate for rows
   not yet measured, pools row views, and holds a window of the thread: opening reads the newest
   200 items, scrolling to the top pages 200 older ones and keeps the view anchored on the row it
   was showing. The scroll extent uses the sentinel child S2 needed (backend gap 17).
7. **Fixed heights where the design fixes them**: event log rows.
8. **Nothing else on the UI thread.** No service call is awaited there; commands are fired and
   their result arrives as a batch.

Owed by the panel and in scope: anchoring when estimates are replaced and when a page is
prepended; Page Up, Page Down, Home and End when the list has focus; selection inside one block.
Recorded as gaps, not built: selection across rows, and accessibility of rows that are not
realised.

### 6.4 The event log panel (no frame, DQ-16)

"The event log underneath" is built as a panel under the transcript, above the composer's row,
232 px high (the smaller drawer height the frames use), shown and hidden by a ghost button
"Events" in the thread header and closed by default. One fixed-height row per event on a second
`VirtualList`, newest at the bottom, in the row style of the "Event kinds in the log" list on the
states frame: `seq` and the time in Geist Mono 12, the kind in Geist Mono 12 in `title-ink` in a
150 px column, then the fields as `name value` pairs. It shows sizes and names, never text
(`message`: role and characters; `usage`: the counts; `state_changed`: from and to; `error`: kind
and code). It is read-only.

### 6.5 Text in an agent message

Amended by [ADR 0084](../decisions/0084-replies-are-drawn-as-markdown.md): tables, links, quotes and
nested lists are now read too, as [feature 0041](0041-replies-as-markdown.md) says. What follows is slice 1 as it was built.

Core splits a message into blocks as it streams and parses each when it closes. Slice 1 parses a
fixed subset with a small parser in Core, because Core carries no package (decision A-6):
paragraphs, fenced code blocks, ATX headings, list items one level deep, and three inline styles
(code, strong, emphasis). Everything else (tables, links, quotes, nested lists, HTML) is shown as
its source text. Nothing is dropped: a test asserts that the text of a message's spans, with the
markers removed by a rule the test states, is the message. `TextBlock` already carries what a full
parser would return, so replacing the subset later changes no contract.

### 6.6 What the other destinations show

Workflows, Agents and skills, Run history and the five Settings sections that are not built show
one page: the destination's name as the title and "Not built yet." in secondary text (the words the
Providers frame uses for its own unbuilt card). The command field and the avatar stay as slice 0
left them. The status pill is fed from `WorkspaceSnapshot.NeedsYouCount`, which is always zero in
slice 1, so it stays hidden.

## 7. Two workstreams

### 7.1 Step 0: one commit before either starts

Written by the engine developer, reviewed by the UI developer (who is its consumer), merged to
`main`. After it, no file is edited by both sides.

- `src/Saffron.Contracts/**`: every type in section 2.1, as written there.
- Empty, building projects: `src/Saffron.Storage.Sqlite`, `src/Saffron.Providers.ClaudeCode`,
  `tests/Saffron.Storage.Sqlite.Tests`, `tests/Saffron.Providers.ClaudeCode.Tests`,
  `tests/Saffron.Engine.Tests`, `tests/Saffron.Engine.Testing`, `tests/Saffron.Contracts.Fakes`.
- `Saffron.slnx`, `Saffron.Desktop.slnf`, `Directory.Packages.props` (adds `Microsoft.Data.Sqlite`
  and `NSubstitute`, each called out with version and licence in the commit), every
  `packages.lock.json` that changes, `ReferenceGraphTests.AllowedProjectReferences`.
- Both head project files: references to the two new projects; in `Saffron.App.Linux`, the
  fakes' source files linked in when the fidelity hooks are compiled, so a release build has none.
- `src/Saffron.App.Linux/Composition/EngineServices.cs` and
  `src/Saffron.App/Composition/EngineServices.cs`: one method each,
  `AddSaffronEngine(this IServiceCollection, IAppPaths)`, empty for now.
- `LaunchOptions`: `--fidelity-fixture` no longer needs `--fidelity-out`, so the head can be run
  by hand on the fakes; its test updated.

**No package is added after step 0** except by one commit to `main` that both developers rebase
onto: a new package changes the heads' lockfiles, which belong to the UI side.

### 7.2 Ownership

| Area | A: engine | B: UI |
|---|---|---|
| `src/Saffron.Contracts/**` | **Owner.** Frozen after step 0. A change is one commit to `main` by A, agreed with B, then both rebase | Reads only |
| `src/Saffron.Core/**` (thread model, projection, coalescer, block parser, provider interface, `Secrets/`, `Diagnostics/`, `IAppPaths`) | Owner | — |
| `src/Saffron.Storage.Sqlite/**` | Owner | — |
| `src/Saffron.Providers.ClaudeCode/**` | Owner | — |
| `src/Saffron.Platform/AppPaths.cs`, `Logging/`, and the new `Secrets/UnavailableSecretStore.cs` | Owner | — |
| `src/Saffron.Platform/Startup/LaunchOptions.cs`, `Windowing/`, `Input/` | — | Owner (`LaunchOptions` is changed in step 0 and is B's from then on) |
| `src/Saffron.Platform.Linux/Secrets/**` | Owner | — |
| `src/Saffron.Platform.Linux/**` everything else (`Corrections/`, `Input/`, `Windowing/`, `Gtk4Backend.cs`, `README.md`) | — | Owner |
| `src/Saffron.UI/**` | — | Owner |
| `src/Saffron.App.Linux/Composition/EngineServices.cs`, `src/Saffron.App/Composition/EngineServices.cs` | Owner | Calls them |
| `src/Saffron.App.Linux/**` and `src/Saffron.App/**` everything else (`MauiProgram`, `SaffronApp`, `Gtk4Shell`, `Fidelity/`, project files after step 0) | — | Owner |
| `tests/Saffron.Core.Tests`, `Saffron.Storage.Sqlite.Tests`, `Saffron.Providers.ClaudeCode.Tests`, `Saffron.Engine.Tests`, `Saffron.Engine.Testing`, `Saffron.Platform.Tests` | Owner | — |
| `tests/Saffron.Platform.Linux.Tests/Secrets/**` | Owner | — |
| `tests/Saffron.Platform.Linux.Tests/**` everything else, `tests/Saffron.UI.Tests`, `tests/Saffron.Contracts.Fakes`, `tests/Saffron.Fidelity.Compare.Tests`, `tools/Saffron.Fidelity.Compare` | — | Owner |
| `tests/Saffron.Architecture.Tests/**` | Owner of the new "vendor words stay in the adapter" test | Owner of any UI guard. `ReferenceGraphTests.cs` is frozen after step 0 |
| `tests/Saffron.Testing/**`, `tools/Saffron.Tokens.Generator/**` | Frozen | Frozen |
| `scripts/fidelity/**`, `.github/workflows/ci.yml`, `docs/ci.md`, `CHANGELOG.md` | — | Owner |
| `scripts/secrets/**` (the private-bus checks), READMEs inside A's projects | Owner | — |
| `docs/privacy/**` (file and line citations when the code lands) | Owner, at integration | — |
| `AGENTS.md`, `docs/decisions/**`, `docs/risk-register.md` | Neither. The decisions in this brief go to the `decision-log` skill once the owner has answered | |

### 7.3 Order

1. **Step 0** lands on `main`.
2. **A and B work at the same time**, each on its own branch.
   - A needs no window: everything is driven by tests and by a console harness in
     `tests/Saffron.Engine.Testing` for the manual CLI runs.
   - B needs no engine: `MauiProgram` composes the fakes when `--fidelity-fixture` is given, and
     the empty `AddSaffronEngine` otherwise. Fixtures: `WsNew`, `Main`, `Providers`, and scripted
     ones for states no frame has (`first-run`, `keychain-unavailable`, `keychain-locked`,
     `token-rejected`, `usage-limit`, `streaming`, `long-thread`).
3. **A merges first.** Its change to the heads is the body of `EngineServices.cs` only, so the
   app's behaviour does not change yet.
4. **B rebases and merges.** Its last commit makes the engine the default composition and calls
   `IEngineHost.StartAsync` before the first frame and `StopAsync` on closing.
5. **Integration on the owner's Linux machine**: manual checks M1 to M9 below, then A replaces the
   planned citations in `docs/privacy/` with file and line, and B writes the changelog entry.
6. Slice 1 is not finished until the owner's questions O-1 to O-4 are answered and the
   acceptance criteria are checked one by one against their tests.

### 7.4 Test strategy

Both sides: TDD; each guard test is broken once and seen to fail before it is kept
(`RULES.md#testing`); no test is committed skipped; time comes from `TimeProvider` and is pinned.

**A: engine**

| Layer | What | How |
|---|---|---|
| Adapter, unit | Stream parser; `init` verifier (one test per field in section 4.3); result mapping (one test per row of section 4.4); argument and environment builder; timeouts | Recorded streams as fixtures under `tests/Saffron.Providers.ClaudeCode.Tests/Fixtures/`, taken from S3's results and from A's own runs, with session ids, paths and any account field scrubbed before they are committed. `FakeProcessLauncher` captures the start info. Fake clock |
| Adapter, process | Kill the tree; exit with no result; standard input closed | A real child tree started from a shell script on Linux |
| Core, unit | State machine; events to items; the block splitter and parser; the coalescer (N deltas in one second of fake time give at most 30 batches, in order, with all the text); recovery | No I/O |
| Storage | Fresh create; upgrade with a copy; a failing script restores the copy; a newer database is refused; batch and flush timing; newest checkpoint wins; cascade on delete; file modes | A real SQLite file in a temp folder |
| Engine, integration | The acceptance criteria end to end against a real SQLite file and a `FakeProvider` that plays a script of `ProviderEvent`s (ADR 0014) | `tests/Saffron.Engine.Tests` |
| Secrets | Result mapping with the native calls behind an interface; the pre-check for a bus | Unit |
| Secrets, native | Store, read, delete; no bus; no provider; locked with the prompt dismissed; locked then unlocked | `scripts/secrets/check-libsecret.sh`: S5's private D-Bus session, private `HOME`, throwaway keyring and fake prompter. Run locally and reported in the PR; whether it can run on the CI image is unverified |
| Manual, real CLI | M1 to M6 | The console harness, then the app |

**B: UI**

| Layer | What | How |
|---|---|---|
| View models | Batches applied in order; a closed block's object is the same instance after later batches; send blocked for each `SendBlock`; the three secret outcomes; the token field cleared after save; draft debounce | `tests/Saffron.UI.Tests` with `tests/Saffron.Contracts.Fakes`. No MAUI handlers |
| Panel maths | Prefix sums, visible range, anchoring on replace and on prepend, stick-to-bottom flag | A pure class under `Saffron.UI`, unit-tested without a window |
| Guards | No raw colour; UI references Contracts only; banned APIs | Slice 0's tests, unchanged and still passing |
| Platform, Linux | New stylesheet classes; key map for Enter, Shift+Enter, Ctrl+Enter; the `Entry` and `Editor` corrections | `tests/Saffron.Platform.Linux.Tests` |
| Fidelity | Geometry for `WsNew`, `Main` and `Providers` in three themes; sampled colours | `scripts/fidelity/check-geometry.sh` extended; under Xvfb, in CI on Linux |
| Performance | Frame time while the `long-thread` fixture (5,000 items) streams at 100 tokens a second | GTK frame clock, `before-paint` to `after-paint`, as S2 measured it; under Xvfb in the suite, and once in a real window (M7) |
| Accessibility | Role and name of every interactive element (composer, Send, rows, the token field, buttons) | The AT-SPI tree read in an isolated session, as S6 did |
| Manual | M7 to M9 | |

**Manual checks** (named so an acceptance criterion can cite one)

| # | Check |
|---|---|
| M1 | On the owner's machine with his token in the keychain: type a message in a new Scratchpad thread, watch it stream, quit, reopen; the thread and its text are there and the event log panel lists the events |
| M2 | Kill Saffron with `SIGKILL` mid-stream; reopen; the thread is Failed with the partial text; send "continue"; the same session answers |
| M3 | After M1, search `<data>/` (database, WAL, logs, scratch, provider folder) and the process list's arguments for the token; a script prints only a count, which must be zero |
| M4 | Send a message containing a canary phrase; delete the thread; search `<data>/` and `/tmp/claude-<uid>/` for the canary, the thread id and the session id; the count must be zero outside `logs/` (which may hold the thread id only) |
| M5 | Start Saffron on S5's private bus with no Secret Service provider: Providers shows the unavailable state, the composer is blocked, no thread can start, and no file under `<data>/` contains the token |
| M6 | With a locked keyring and the prompt dismissed: "Keychain locked", not "no token". Then unlock: Connected, with the token still there |
| M7 | The performance run in a real window |
| M8 | Overlay review of each surface in section 6.1 against its reference, in three themes |
| M9 | Every action reachable and operable from the keyboard alone: new thread, type, start, pause, open Providers, save a token, disconnect, delete a thread |

## Acceptance Criteria

Each is checked by the test or manual check named. "Engine test" means `tests/Saffron.Engine.Tests`
against a real SQLite file and the fake provider.

| # | Criterion | Checked by |
|---|---|---|
| AC-1 | Given a stored token and an installed CLI, when the owner sends a message in a new Scratchpad thread, text appears in the thread while the CLI is still running, and the thread ends Done | M1 |
| AC-2 | After AC-1, quitting and reopening shows the same thread selected with the same text | M1; engine test `Reopening_the_store_shows_the_same_items` |
| AC-3 | A finished turn leaves `message` (user), `state_changed`, `step_started`, `message` (agent), `usage`, `step_finished`, `state_changed` in the store in that order, and the event log panel lists them | Engine test; UI test on the event log view model; M1 |
| AC-4 | The thread record is created by the first send, not by opening the form; the draft survives switching away and restarting | Engine tests `No_thread_row_until_the_first_message`, `Draft_is_kept_per_source` |
| AC-5 | A second message in a Done, Stopped or Failed thread resumes the same session (`ResumeSession` with the stored handle, same working and state directories) | Engine test; adapter test on the built arguments; M2 |
| AC-6 | The child process is started with exactly the arguments in section 4.2 and exactly the environment in section 4.1 (the eight variables the adapter sets, the three telemetry ones among them, and the allow-listed names that are set); no inherited `CLAUDE*` or `ANTHROPIC*` variable reaches it; the working directory is the thread's scratch folder and the configuration directory is the thread's folder under Saffron's data | Adapter tests `Arguments_are_exactly_the_contract`, `Environment_is_built_from_the_list_only` with `FakeProcessLauncher`; `A_child_ends_by_itself_when_its_standard_input_is_closed_and_gets_only_the_built_environment` on a real child |
| AC-7 | `StreamAsync` throws before starting a process when `GrantedTools` is not empty | Adapter test |
| AC-8 | For each field in section 4.3, an `init` that breaks it ends the turn `RuntimeIncompatible` with that field's code, the process is killed, and no text reaches the thread | Adapter tests, one per field |
| AC-9 | Each row of section 4.4 produces its `RunErrorKind`; in particular a `result` with `subtype: "success"` and `is_error: true` is never a completed turn | Adapter tests on recorded streams, one per row |
| AC-10 | The usage limit carries the reset time to the thread's error row | Adapter test on S3's recorded 429 stream; view-model test |
| AC-11 | With no token, with a rejected token, and with the CLI missing, the composer is blocked with its sentence and no thread record is created | Engine tests; view-model tests; fixtures `first-run`, `token-rejected` |
| AC-12 | Pause returns only after the provider has stopped, leaves the partial message marked interrupted, and sets Stopped with reason Paused; no process started by the adapter is alive afterwards. The stop sequence is an interrupt (2 s), close of standard input (5 s to exit), then a kill of the tree; there is no wall-clock bound (reworded 2026-11-30: "within 8 s" could not hold on a 2 s + 5 s path) | Engine tests in `StoppingMidStreamTests`; adapter process test `Cancelling_kills_the_whole_tree` |
| AC-13 | Killing Saffron mid-stream and reopening shows the thread Failed and retryable, with at most 250 ms of streamed text missing | Storage test with a fake clock (the writer is abandoned without closing, the store reopened, the recovered text compared with what had been sent 250 ms before); M2 |
| AC-14 | A seeded token and a canary phrase in a message appear in no log file; the token appears in no database file, no file under `scratch/` or `provider/`, and no argument list | Engine test `A_seeded_token_is_found_nowhere_but_the_child_environment`; M3 |
| AC-15 | Deleting a thread removes its rows, its scratch folder, its provider state folder and any matching folder under the CLI's temp root; the test fails if any one of the six rows in section 3.5 is skipped | Engine test `Delete_removes_everything_the_thread_owned` (each removal broken once to prove the test fails); adapter test for `DeleteSessionDataAsync`; M4 |
| AC-16 | `ISecretStore.GetAsync` returns `SecretUnavailable(Locked)`, not `SecretNotFound`, for an item in a locked collection | Secrets unit test; `check-libsecret.sh`; M6 |
| AC-17 | With no session bus, and with a bus and no provider, the store returns `SecretUnavailable` with the matching problem in under 100 ms and writes no file | `check-libsecret.sh`; M5 |
| AC-18 | With the keychain unavailable, Providers shows the state in section 5.3, no thread starts, and no file under the data folder contains the token | View-model tests; fixture `keychain-unavailable`; M5 |
| AC-19 | Saving a token stores it in the keychain only; the field is empty afterwards; Disconnect deletes the item | Engine test with an in-memory store; view-model test; M1 |
| AC-20 | The Providers card carries the line "Running a thread sends its messages, tool results and the files the agent reads to Anthropic." | UI test on the view; M8 |
| AC-21 | The first start creates the database from `0001_initial.sql`; a failing later script restores the copy and reports `MigrationFailedAndRestored`; a database from a newer app is refused untouched | Storage tests |
| AC-22 | The store's caller cost for an append is p95 under 1 ms, and a batch commits within 50 ms of its oldest command | Storage test with a fake clock for the 50 ms; a measured test for the 1 ms, reported, on the reference machine |
| AC-23 | A subscription delivers at most 30 batches a second, each holding at most one `TailTextAppended` per message, and the concatenated text equals what the provider sent | Core test with a fake clock |
| AC-24 | After a block is closed, later batches do not change it (same instance in the view model; no measure call on its row) | View-model test; panel test counting measures |
| AC-25 | While the 5,000-item fixture streams at 100 tokens a second, p95 UI frame time is at most 16.7 ms | Performance test under Xvfb; M7 |
| AC-26 | On Linux, for the `WsNew`, `Main` and `Providers` fixtures in all three themes, every design id listed in section 6.1 is within 1 px of its reference box on every edge, and every sampled colour equals its generated role | Fidelity suite in CI |
| AC-27 | No `CLAUDE_`, CLI flag or model alias appears in a production project other than `Saffron.Providers.ClaudeCode`; `Saffron.UI` still references `Saffron.Contracts` only | Architecture tests |
| AC-28 | Every interactive element has a role and a name in the accessibility tree, and every action in M9 works from the keyboard | AT-SPI test; M9 |
| AC-29 | The solution builds with warnings as errors and its tests pass on Linux; the Windows and macOS job builds the desktop solution filter and passes its tests | CI. See O-1 for "launches" |
| AC-30 | `node --test scripts/__tests__/privacy-screening.test.mjs` passes with this document and PIA 0001 linked both ways | The guard. Not run by the author, who had no shell |

## Privacy screening

| # | Question | Answer | Why |
|---|---|---|---|
| 1 | Does it collect, derive, log, store, expose or send any new data about a person (identifiers included: account ids, entity ids, key prefixes, IPs, emails, timestamps, usage or behaviour)? | Yes | First code that stores what the user typed: thread text, events with timestamps, token counts per turn, the last opened thread, and log lines carrying thread and run ids |
| 2 | Does it change who can see existing data (the user, an operator or admin, another user, a processor or sub-processor, an AI agent or integration)? | Yes | A thread's messages now reach Anthropic through the CLI, and the CLI process is given the token in its environment |
| 3 | Does it change how long data is kept, or how it is deleted, exported or purged (account deletion, purge jobs, backups, archives)? | Yes | It builds thread deletion, the pre-migration copy of the database, and the CLI's own transcript files that deletion must remove |
| 4 | Does it add or change a third party, a region, a model, analytics, telemetry or a network call that carries user data? | Yes | The first network call that carries user data, to Anthropic; the CLI also loads a built-in telemetry plugin whose traffic is not yet known (R-015) |
| 5 | Does it derive new information about people (profiling, inference, embeddings, activity summaries)? | No | Nothing is inferred: the title is the first line of the user's own message, and usage rows are counts the provider reported |

**Result:** PIA: [docs/privacy/0001-architecture-plan.md](../privacy/0001-architecture-plan.md)

PIA 0001 already assesses this slice's stores; no second assessment is opened. Its conditions that
fall due here, and how this brief meets them:

- **Condition 2** (file-level sources and a tested deletion path): section 3.5 and AC-15. The PIA's
  Data table and the data inventory now name the files and tests slice 1 will add; they stay marked
  `unverified` until the code exists, and workstream A replaces them with file and line at
  integration.
- **Condition 3** (the Providers wording before anyone but the owner has slice 1): AC-20.
- What the PIA did not list and slice 1 adds, now in its table: the two setting keys; the CLI's
  transcript being a full second copy that includes the system prompt; the CLI's files under
  `/tmp`.
- Not added to the PIA, because it is outside the two conditions this brief was allowed to act on:
  the CLI's telemetry plugin under "Processors and transfers". It belongs there once R-015 is
  investigated (section 8).

Infosec review is required for this slice (`RULES.md#privacy`: any Yes).

## Open Questions

### For the owner

**O-1 Is "launches on Windows and macOS in CI" still an exit condition of slice 1?** The plan says
so (section 16, and its acceptance criteria). Since then: the Windows and Mac Catalyst head has
never been built (R-016), CI has never run, and I found no S4 write-up under `spikes/`.

- *Keep it.* Slice 1 is not done until both heads launch on hosted runners. Consequence: the
  slice's end depends on first-run CI problems that have nothing to do with the thread.
- *Build and test only, launch later.* The desktop solution filter must build and pass its tests
  on both; launching moves to the first green CI run or to slice 9. Consequence: a head that
  builds and does not start would not be caught until then.
- **Recommendation:** build and test only, and record "launch" as not met rather than dropping it.

**O-2 May slice 1 run on your machine before the CLI's telemetry plugin is understood (R-015)?**
The register's treatment is "before slice 1 goes to anyone but the owner", which leaves your own
use open, and `AGENTS.md` says "No telemetry".

- *Yes, with the investigation as a slice 1 task.* You can use the slice at once; until the task
  reports, each run may send whatever that plugin sends.
- *No, investigate first.* A day or so before the first real run.
- **Recommendation:** yes. It is the same binary you already run daily, and the investigation
  needs real runs to observe.

**O-3 Are follow-up messages and Pause inside slice 1?** The slice is defined as "one single-agent
thread streaming". This brief includes a second and later message (the session is resumed) and a
Pause button, because without them a reply cannot be continued or stopped, and resume is what
makes a Failed thread usable before the failed card exists in slice 2.

- *Yes* (as written). About two days more across both workstreams.
- *No.* One message per thread; a runaway reply can only be stopped by quitting.
- **Recommendation:** yes.

**O-4 The keychain item you stored by hand.** S5 names an existing item with `service=saffron
kind=claude-token`. This brief's key also has `id=default`, so a lookup will not find an item
stored without an `id`.

- *Enter the token once in Providers* and remove the old item first. Consequence: one paste.
  Remove the old one first, because clearing by `service` and `kind` alone would also match the
  new item.
- *Have Saffron adopt an item with no `id`.* Consequence: a special case in the store for one
  hand-made item.
- **Recommendation:** enter it once. I could not check what attributes your item has.

### For the designer

Listed for the notes; none blocks the build, because each has a minimal state decided in this
brief. Numbers continue the plan's DQ-1 to DQ-11.

- **DQ-12** Token entry on the Providers card: first run, and Replace token (section 6.1).
- **DQ-13** Keychain unavailable and keychain locked: the card, the thread, the footer (section 5.3).
- **DQ-14** The rest of the Providers card that has no frame: the CLI row (the plan's DQ-2), where
  the "what is sent" line sits, the "Token rejected" state, and a CLI version Saffron was not
  tested with.
- **DQ-15** The New thread screen when no provider is connected (first run).
- **DQ-16** The event log panel: where it sits, how it opens, what a row looks like.
- **DQ-17** A single-agent thread: is there a step header, how the reply follows the user's bubble,
  what shows that text is still arriving, and how an interrupted message is marked.
- **DQ-18** An error in a thread before the failed card exists, including the usage-limit form
  with its reset time.
- **DQ-19** Scratchpad rows: does a working or failed one carry a status mark (the frames draw
  none), the order of rows, and what the panel shows with no threads and no projects.
- **DQ-20** Chips that have one fixed choice: are they shown, and how; which chips a Scratchpad
  thread with one agent shows, and the label for "no workflow".
- **DQ-21** Keys in the composer: the new-thread form starts on the primary modifier with Enter
  while the reply form sends on Enter. Intended? And the return glyph, which is not in Geist Mono.
- **DQ-22** Code blocks, inline code, headings and lists inside agent text.
- **DQ-23** Deleting a thread: where the action is and whether it asks first (the plan's DQ-3).
- **DQ-24** The start-up error page (a migration failed; the database is from a newer version).
- **DQ-25** What a destination that is not built yet shows.
- **DQ-26** Pause on a thread with one agent: the label, and what the header offers when the thread
  is Stopped or Failed.
- **DQ-27** Are the Amazon Bedrock card and "What a provider has to supply" product screens, or
  notes for the builder?
- **DQ-28** The header of a Scratchpad thread: a "Scratchpad" pill, a path, or nothing.
- Still open from the plan and touched here: **DQ-7** (hover, pressed, focused, disabled),
  **DQ-9** (minimum window size), **DQ-11** (the avatar).

## Decisions

The owner answered the four questions O-1 to O-4 on 2026-11-30; his answers are recorded under
"Owner's answers" at the end of this document. Settled earlier and relied on, not reopened: the 1 px geometry tolerance on Linux
([0015](../decisions/0015-design-fidelity.md), "Yes 1px is fine", 2026-11-30); scrub only, no
bubblewrap wrapper ([0007](../decisions/0007-secrets-keychain-store.md), "Agree", 2026-11-30); the
virtual panel on all three platforms ([0003](../decisions/0003-native-maui-xaml-renderer.md),
"Sure", 2026-11-30); D-4 closed.

Taken by the architect on the owner's behalf. **All pending review.**

| # | Decision | Why | Departs from |
|---|---|---|---|
| A-1 | One CLI process per turn, resumed by session, not one long-lived process per thread | The same path serves a follow-up, a restart and a failure; S3 passed resume on the token | Nothing. The plan says "one per running step" |
| A-2 | The CLI's configuration directory is per thread: `provider/claude/threads/<threadId>/` | Deleting a thread becomes deleting one folder Saffron made. **Unverified:** the size of a fresh configuration directory and what it adds to start-up; if either is unreasonable (over about 1 MB, or 300 ms), fall back to one shared directory and delete by name | ADR 0006's `CLAUDE_CONFIG_DIR=<data>/provider/claude` |
| A-3 | `ISecretStore` is declared in `Saffron.Core`; implementations in the platform projects | Core calls it and cannot reference `Saffron.Platform` | Plan section 10, "in `Saffron.Platform`" |
| A-4 | The adapter asks Core for the credential through `ITurnHost`; it holds no secret store | One place reads secrets; an adapter cannot read another provider's | Nothing |
| A-5 | No `--settings` argument in slice 1 | There is no tool to ask about or deny, and the set passed is exactly one S3 ran | Plan section 8, "always ... deny rules". They return with the first tool |
| A-6 | A small Markdown subset parsed in Core; no Markdig yet | Core carries no package, and Markdig's trimming and AOT behaviour is unverified | Plan section 12 lists Markdig as proposed |
| A-7 | Windows and macOS secret stores are fail-closed stubs | Section 5.4 | Plan section 16 puts `ISecretStore` in slice 1 without saying which platforms |
| A-8 | Chips are drawn and inert; the default model is the adapter's default alias (`sonnet`), with no picker | No dropdown is designed (DQ-8) | Nothing |
| A-9 | The title is the first line of the first message, cut at 60 characters | No model call for a title in slice 1 | Nothing |
| A-10 | Sending is refused while a thread is working; there is no queued message | The frame's "queue a message for the next step" needs steps | The handoff's note on `message` |
| A-11 | A clean quit pauses working threads (Stopped, Paused); only a crash gives Failed | The user chose to quit; nothing broke | Nothing |
| A-12 | No cost figure is stored or shown, and no plan-utilisation figure is kept | Notional on a subscription; utilisation is data about the user that nothing needs | Nothing |
| A-13 | The token is not checked against the network when it is saved | Any check is a model call on the user's plan; the first run checks it | Nothing |
| A-14 | The adapter never retries by itself in slice 1 | S3 saw no retry event; a blind re-spawn could double a turn | Plan section 12, "adapter retries with backoff" |
| A-15 | The side panel's project rows, the Diff and Terminal buttons, the Bedrock card and the dashed card are, in order: drawn from data but always empty, not drawn, not built, not built | Nothing inert is put in front of the user | The frames |
| A-16 | At launch the app opens the last thread, or a new Scratchpad thread | All threads (the frame's launch screen) is slice 5 | Handoff note F |
| A-17 | The fidelity suite gains colour sampling in slice 1; the pixel layer stays an overlay reviewed by eye | `docs/ci.md` records only boxes are compared today | ADR 0015's three layers, the third still manual |
| A-18 | The child's environment is an allow-list (section 4.1) | ADR 0006 asks for a known list; S3 measured a deny-list | Unverified until the first run |

## 8. Risks this slice adds or changes

| ID | Change | What slice 1 does about it |
|---|---|---|
| R-001 | More code leans on the experimental GTK4 backend: the virtual panel, the `Entry` and `Editor` corrections | Each correction is one named file that can be deleted; the panel is plain MAUI |
| R-002 | Now real: a parser and an `init` check written against CLI 2.1.332 | The tested version range is recorded in the adapter and shown on Providers; a changed `init` fails the turn; recorded streams are fixtures |
| R-005 | The token is in the child's environment for the first time. With tools off no agent command exists to read it | The scrub variable is set anyway; AC-14 |
| R-007 | Three more frames are compared at 1 px | Colour sampling added; boxes that depend on an absent panel are left out by name, not by widening the tolerance |
| R-010 | First real data in a database Saffron does not encrypt. Review date "slice 1 landing" falls due | Folder and file modes (section 3.1). The owner re-reads the row |
| R-013 | Still no export; Anthropic's region and retention still uncited. Review date "slice 1 landing" falls due | Nothing new. The owner re-reads the row |
| R-014 | Not exercised: no agent command can run. macOS and Windows stay open | Nothing; review stays "slice 2 entry" |
| R-015 | See below | |
| R-016 | The never-built head now composes the engine and two more projects, so its first build has more to trip on | O-1; the stub secret store keeps it honest |
| new (a) | The CLI keeps its own copy of every conversation, system prompt included, and may write under `/tmp`. Deletion depends on the per-thread folder (unverified size) and a name search under `/tmp` (unverified with tools off) | A-2, AC-15, M4. If M4 finds a survivor, the PIA row stays `unverified` and the slice is not done |
| new (b) | The Linux keychain store is tested against gnome-keyring only; KWallet as the provider, and the unlock path, are unverified | `check-libsecret.sh`; said on no screen as "supported on KDE" |
| new (c) | The child's environment allow-list has never been run | First manual run in workstream A; add by name, never inherit |

The three new rows need ids and the owner's status; this brief does not write the register.

**R-015, before slice 1 goes to anyone but the owner.** All four, with evidence, and then the
owner's decision recorded in the register:

1. **What it sends.** Observe the CLI under the spawn contract of section 4 for one turn and for an
   idle start: the hosts it connects to and, where it can be read, what is posted. Read the CLI's
   documentation for its telemetry and error-reporting settings. Candidates to check, from memory
   and **unverified**: `DISABLE_TELEMETRY`, `DISABLE_ERROR_REPORTING`,
   `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC`.
2. **Turn it off in the contract.** Add the setting that stops it to section 4.1, by an amendment
   to ADR 0006, and repeat the observation to show the traffic is gone. If `init` can show the
   plugin as inactive, add that to section 4.3.
3. **If it cannot be turned off:** the owner decides whether "No telemetry" in the posture is
   reworded to say what the CLI sends, or the build stays with him.
4. **Say it.** PIA 0001 "Processors and transfers" and the data inventory name what is sent and to
   whom; the Providers line (AC-20) is already there.

Until then slice 1 is not given to anyone else in any form, including a build from source by a
second person. The same gate carries PIA 0001's condition 3.

## Notes

- **Corrections log, patterns applied.** 3 (a test that cannot fail): AC-15 and the guard tests
  are to be broken once each. 4 (say what a mitigation does not cover): sections 3.3, 3.5, 4.5 and
  5.2 each state it. 7 (generating from a source of truth moves the risk): the per-thread folder
  moves the deletion risk to the `/tmp` search, named in new risk (a). 10 (cheap confirmation):
  every **unverified** above is one short run in workstream A.
- **Things I could not check.** Whether the guard passes (no shell). What attributes the owner's
  existing keychain item has. Whether S4 ran (no write-up found). Whether S3's raw result files are
  in the repository for use as fixtures. How `Saffron.Core` resolves the logging abstractions with
  no package reference; it builds today, and this brief adds none.
- **Dependencies called out.** `Microsoft.Data.Sqlite` (plan section 12; licence to be stated with
  the version in step 0) and `NSubstitute` (ADR 0014). No other package.
- **For the developers.** `docs/design/README.md` first, then the frame. The `.dc.html` files are
  read, never run. Do not `cd`.

## Owner's answers, 2026-11-30

Gareth Hughes, answering the four owner questions above by number, then "Lets proceed to build
slice 1".

- **O-1** Is launching on Windows and macOS in CI still an exit condition? "No, just linux is
  fine". Slice 1's exit is on Linux only; the Windows and Mac Catalyst head stays unbuilt.
- **O-2** May slice 1 run on his machine before the CLI's telemetry plugin (R-015) is
  understood? "Yes". The investigation is a slice 1 task.
- **O-3** Are follow-up messages (session resume) and Pause inside slice 1? "Yes".
- **O-4** Paste the token once in the app and remove the old keychain item? "Sure".

The architect's own choices (A-1 to A-18) were put to him in summary with the departures from
the plan named; he did not answer them one by one. They are built as written and stay open to
review.

