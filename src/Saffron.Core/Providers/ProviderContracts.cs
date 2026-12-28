using System.Text.Json;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Secrets;

namespace Saffron.Core.Providers;

/// <summary>What an adapter can and cannot produce. Core reads these; it never asks which adapter it has.</summary>
/// <param name="StreamsToolOutput">False for an adapter whose runtime gives a command's output only with its result (spike S3, part g).</param>
/// <param name="ReportsExitCodes">False for an adapter whose runtime reports a failed command as text and an error flag (spike S3).</param>
/// <param name="StreamsThinkingText">False for an adapter whose thinking deltas carry a token estimate and no text (spike S3).</param>
public sealed record ProviderCapabilities(bool ExecutesTools, bool StructuredOutput, bool Resume, bool StreamsToolOutput, bool ReportsExitCodes, bool StreamsThinkingText);

/// <summary>A model a provider lists, by the name it is asked for.</summary>
public sealed record ModelInfo(string Alias, bool IsDefault)
{
    /// <summary>
    /// The exact model the alias stood for when the adapter was written, as replies name it (feature 0046); null when the adapter doesn't know. The provider can change it, so what a
    /// reply reports decides (<see cref="CheckReply.Model"/>).
    /// </summary>
    public string? Model { get; init; }
}

/// <param name="Id">Opaque to Core and the UI, for example the id the Providers card passes back.</param>
/// <param name="SetupCommand">The command the user runs to get the credential, for the line under the field (DQ-12); null when there is none.</param>
public sealed record CredentialKind(string Id, string Label, string EntryHint, SecretKey Key, string? SetupCommand = null);

public enum CredentialShape { Ok, Empty, Malformed }

/// <summary>How a provider signs in: what the Providers card draws.</summary>
public interface ICredentialScheme
{
    IReadOnlyList<CredentialKind> Kinds { get; }

    /// <summary>A local check of shape only. It makes no network call.</summary>
    CredentialShape Check(CredentialKind kind, SecretText value);
}

/// <summary>The program a provider drives, fixed when the user last resolved it (R-020; feature 0002, section 2.1). Not a secret; internal class.</summary>
/// <param name="FoundPath">Where it was found on the captured PATH, for the card.</param>
/// <param name="ResolvedPath">The final target after every link; this is what is started.</param>
/// <param name="ModifiedUnixMs">The target's modification time, Unix milliseconds.</param>
/// <param name="ResolvedAt">When it was resolved, Unix milliseconds.</param>
/// <param name="ChangedUnixMs">
/// The target's status-change time (ctime), Unix milliseconds (infosec F7): a rewrite in place that resets the
/// modification time still moves it, and no user call can set it. A pin stored before it existed reads 0, which
/// no file has, so it shows Changed until the user checks again.
/// </param>
/// <param name="Sha256">
/// The target's content hash, lower-case hex, taken at resolve (feature 0003, D-14; R-024). A pin stored before it
/// existed has none and shows Changed until the user checks again, as for <paramref name="ChangedUnixMs"/>.
/// </param>
public sealed record RuntimePin(
    string FoundPath, string ResolvedPath, ulong Device, ulong Inode, long Size, long ModifiedUnixMs,
    string Version, long ResolvedAt, long ChangedUnixMs = 0, string? Sha256 = null);

public enum PreflightOutcome { NotRun, Passed, Failed }

/// <summary>
/// The value of the <c>provider.&lt;id&gt;.runtime</c> setting. The pin, the preflight result and the refusal code
/// are replaced together on every resolution, so a preflight result never outlives the binary it ran against.
/// </summary>
/// <param name="RefusedCode">Why the last resolution refused, with <paramref name="Pin"/> null; or null.</param>
/// <param name="ContractVersion">The adapter's spawn-contract version the preflight ran under; another value counts as NotRun.</param>
/// <param name="UntestedAllowed">The user chose "Use this version anyway" for this pin (O-2 b).</param>
/// <param name="WorktreeIsolationChecked">
/// The passed preflight included the worktree canary run, which needs git (feature 0004, section 7.4, D-29). A New
/// worktree thread needs it; a setting stored before slice 2c reads as false.
/// </param>
/// <param name="PreflightStray">The files a failed preflight named with its unexpected-file code (feature 0017); null otherwise, and for a setting stored before it.</param>
/// <param name="AllowedStray">
/// The fingerprint of the set of files the user was shown when they chose "Use this version anyway" on Unexpected file
/// for this pin (ADR 0060, D-11): a preflight whose only failure is the adapter's unexpected-file code, with exactly that
/// set, counts as passed. Separate from <paramref name="UntestedAllowed"/>; cleared by any resolution and by any recorded
/// preflight that is not that set (D-12).
/// </param>
public sealed record RuntimeSetting(
    RuntimePin? Pin, string? RefusedCode, PreflightOutcome Preflight, string? PreflightCode,
    int ContractVersion, long? PreflightAt, bool UntestedAllowed, bool WorktreeIsolationChecked = false,
    PreflightStrayFiles? PreflightStray = null, string? AllowedStray = null);

/// <summary>What a resolution found (feature 0002, section 2.2).</summary>
/// <param name="Pin">The pin when every check passed; null when refused or missing.</param>
/// <param name="RefusedCode">Null when pinned. <c>runtime_missing</c> when nothing was found on PATH; otherwise a <c>refused_…</c> code.</param>
/// <param name="FoundPath">Where something was found on PATH, even when refused, for the card.</param>
/// <param name="ResolvedPath">The final target, when it could be read, for the card.</param>
/// <param name="Version">The version it printed, when it got that far.</param>
public sealed record RuntimeResolution(RuntimePin? Pin, string? RefusedCode, string? FoundPath, string? ResolvedPath, string? Version);

/// <summary>
/// The refusal codes of <see cref="RuntimeResolution.RefusedCode"/> the Providers card words on its own, as git's
/// <see cref="Git.GitRefusalCodes"/> are (slice 3's code review, 2026-12-07 design answers, M-2); every other
/// <c>refused_…</c> code says Not safe to run because another account can change the file.
/// </summary>
public static class RuntimeRefusalCodes
{
    /// <summary>The file the program resolves to is not a native executable.</summary>
    public const string Script = "refused_script";

    /// <summary>The program did not answer when asked its version.</summary>
    public const string NoVersion = "refused_no_version";
}

/// <param name="Code">Null when it passed; otherwise a short machine code such as <c>preflight_timeout</c> or <c>init_tools</c>.</param>
/// <param name="WorktreeIsolationChecked">
/// The isolation canary's worktree run, which needs git, ran and showed no sign of a project's files loading (feature 0004,
/// section 7.4, D-29). With a code the adapter calls an unexpected file (<see cref="IProvider.PreflightLeftUnexpectedFile"/>)
/// it may still be true: that signal is the last, so every other check of both runs held (feature 0017).
/// </param>
/// <param name="Stray">The files the run added, for a code the adapter calls an unexpected file; otherwise null (feature 0017).</param>
public sealed record PreflightResult(bool Passed, string? Code, bool WorktreeIsolationChecked = false, PreflightStrayFiles? Stray = null);

/// <summary>
/// The files a preflight's test run added and Saffron doesn't expect (feature 0017, ADR 0060): paths relative to the
/// adapter's own test folder, '/' between parts, as found (not yet made safe to draw); never their contents. The first
/// <see cref="MostKept"/> in ordinal order are kept, with the count of all and a fingerprint of all, which an allowance is
/// tied to (D-11).
/// </summary>
public sealed record PreflightStrayFiles(IReadOnlyList<string> Paths, int Total, string Fingerprint)
{
    /// <summary>How many paths are kept to show and store.</summary>
    public const int MostKept = 20;

    /// <summary>
    /// The set of <paramref name="paths"/>: distinct, in ordinal order, the first <see cref="MostKept"/> kept, and the
    /// lower-case hex SHA-256 of the count and every path, each ended by a NUL (no path holds one).
    /// </summary>
    public static PreflightStrayFiles Of(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        List<string> all = [.. paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        System.Text.StringBuilder text = new();
        text.Append(all.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\0');
        foreach (string path in all)
        {
            text.Append(path).Append('\0');
        }

        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString()));
        return new PreflightStrayFiles([.. all.Take(MostKept)], all.Count, Convert.ToHexStringLower(hash));
    }

    public bool Equals(PreflightStrayFiles? other) =>
        other is not null && Total == other.Total && Fingerprint == other.Fingerprint && Paths.SequenceEqual(other.Paths, StringComparer.Ordinal);

    public override int GetHashCode() => HashCode.Combine(Total, Fingerprint);
}

public readonly record struct RunId(string Value);

public abstract record SessionRef;

/// <summary>The adapter must start a session with exactly this id, so Core knows it before the first event.</summary>
public sealed record NewSession(Guid Id) : SessionRef;

public sealed record ResumeSession(string Handle) : SessionRef;

/// <param name="Connect">From spawn to a verified session.</param>
/// <param name="Idle">Longest silence allowed while a turn is open and no tool call is. Suspended while a call is open (S3: the stream is silent then; feature 0002, section 5.1).</param>
/// <param name="ToolCeiling">Longest a tool call may stay open, from the oldest open call (D-9).</param>
public sealed record TurnTimeouts(TimeSpan Connect, TimeSpan Idle, TimeSpan ToolCeiling)
{
    public TurnTimeouts(TimeSpan connect, TimeSpan idle)
        : this(connect, idle, TimeSpan.FromMinutes(30))
    {
    }

    public static TurnTimeouts Default { get; } = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(180), TimeSpan.FromMinutes(30));
}

/// <summary>
/// A connection's tool as the model is told of it. <paramref name="Description"/> and <paramref name="InputSchema"/> are text from the
/// connection's server: they go to the model as this tool's definition and nowhere else, not into a log, an event or words of Saffron's.
/// </summary>
/// <param name="Name">Core's name for it (<c>&lt;connection&gt;__&lt;tool&gt;</c>), at most 107 of <c>A-Z a-z 0-9 _ -</c>. An adapter may put its runtime's prefix before it.</param>
public sealed record OfferedTool(string Name, string Description, JsonElement InputSchema)
{
    /// <summary>Without what the server wrote.</summary>
    public override string ToString() => $"OfferedTool ({Name.Length} characters)";
}

public sealed record TurnRequest
{
    public required RunId RunId { get; init; }

    public required SessionRef Session { get; init; }

    public required string UserMessage { get; init; }

    public required string ModelAlias { get; init; }

    /// <summary>The thread's own folder. The same folder on every turn: the runtime finds a session by it (S3 part f).</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>A folder Saffron owns where the adapter's runtime keeps its files for this thread.</summary>
    public required string ProviderStateDirectory { get; init; }

    public required CredentialKind Credential { get; init; }

    /// <summary>
    /// The built-in tools the turn may use: a subset of <c>ScratchpadPolicy.Tools</c>, each once (feature 0007, section 4:
    /// an agent's <c>tools:</c>); empty is a text-only turn. An adapter given any other set throws NotSupportedException
    /// before starting anything.
    /// </summary>
    public IReadOnlyList<string> GrantedTools { get; init; } = [];

    /// <summary>
    /// The tools of the user's connections the turn may use, beside <see cref="GrantedTools"/> (feature 0039, AC-3). Core's hub carries
    /// each out: the adapter makes its runtime offer them and passes every call to <see cref="ITurnHost.CallConnectionToolAsync"/>.
    /// Empty: no connection, and the turn is as it is without any.
    /// </summary>
    public IReadOnlyList<OfferedTool> ConnectionTools { get; init; } = [];

    /// <summary>The pinned program to start (R-020). An adapter that drives a program ends the turn RuntimeNotTrusted (<c>runtime_not_pinned</c>) when it is null.</summary>
    public RuntimePin? Runtime { get; init; }

    /// <summary>
    /// True only when <see cref="Runtime"/> is a version outside the adapter's tested list that the user allowed and
    /// whose preflight passed (O-2 b). An adapter refuses an untested version without it (infosec F9).
    /// </summary>
    public bool RuntimeUntestedAllowed { get; init; }

    public TurnTimeouts Timeouts { get; init; } = TurnTimeouts.Default;

    /// <summary>Which folder policy applies (feature 0004, section 5.1): the Scratchpad's, a worktree's or a checkout's.</summary>
    public FolderKind Folder { get; init; } = FolderKind.Scratchpad;

    /// <summary>
    /// Absolute folders no tool may touch and commands may not write (feature 0004, sections 5.1 and 5.3): the git dir,
    /// the common dir and a hooks folder in the tree. Empty for a Scratchpad thread and a folder that is not a repository.
    /// </summary>
    public IReadOnlyList<string> WriteProtectedDirectories { get; init; } = [];

    /// <summary>
    /// The thread's own git folder (a worktree's administrative folder, or a checkout's git dir) and its work tree's root,
    /// absolute: the agent's git is pinned to them whatever folder a command runs in (review round 3). Null for the
    /// Scratchpad and a folder that is not a repository.
    /// </summary>
    public string? GitDirectory { get; init; }

    /// <summary>See <see cref="GitDirectory"/>.</summary>
    public string? GitWorkTree { get; init; }

    /// <summary>
    /// The agent's instructions, a file in the thread's run folder, added to the runtime's own system prompt (feature
    /// 0007, section 4; V3a-1). Null: the built-in assistant, no instructions of its own.
    /// </summary>
    public string? InstructionsFile { get; init; }

    /// <summary>
    /// The run folder's <c>skills/</c>, absolute: the agent's skills, which its file tools may read and nothing may
    /// write (V3a-3). Null when the agent carries no skill.
    /// </summary>
    public string? SkillsDirectory { get; init; }

    /// <summary>
    /// The JSON Schema the turn's reply must return (feature 0008, section 1), built by Core from the agent's declaration.
    /// The adapter asks the runtime for it and reports what came back as <see cref="OutputReturned"/>; it never judges
    /// the reply itself. Null: no schema, a plain turn (the built-in assistant).
    /// </summary>
    public string? OutputSchema { get; init; }

    // Later slices, each an optional init property: McpEndpoint, PermissionMode, PermissionRules, Limits.
}

/// <summary>The kind of folder a turn runs in (feature 0004, section 5.1).</summary>
public enum FolderKind { Scratchpad, Worktree, Checkout }

/// <summary>
/// What the send check approved (infosec F9): the block, and when nothing blocks, the pin the turn must run (null
/// when it is not Trusted) and whether that pin is an untested version the user allowed (O-2 b).
/// </summary>
/// <param name="Credential">
/// The stored credential's generation when the turn was approved. A turn's accepted or rejected result is about that
/// credential only, so it changes nothing once another has been saved or the credential removed.
/// </param>
public sealed record RuntimeApproval(SendBlock Block, RuntimePin? Pin, bool UntestedAllowed, long Credential);

/// <summary>What Core does for a running turn. A later slice adds ExecuteToolAsync.</summary>
public interface ITurnHost
{
    /// <summary>The credential, read from the keychain now and not cached. Never prompts.</summary>
    ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// Decides a call before it runs (feature 0003, section 4): the fixed rules, then the thread's rules, then the
    /// user, who may take any length of time. The call's <c>tool_call</c> and the decision are durable before this
    /// returns (section 5.1). Cancelled when the runtime stops waiting or the turn stops.
    /// </summary>
    ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken);

    /// <summary>Opens the turn's run on the hub (section 2.4). The adapter disposes it at the turn's end.</summary>
    BridgeRun OpenBridge(RunId run, IBridgeHandler handler);

    /// <summary>Records the runtime's process tree, flushed, before anything else is sent to it (section 7.4).</summary>
    ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken);

    /// <summary>Forgets the tree of <paramref name="run"/> once it is confirmed gone (section 7.4).</summary>
    ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken);

    /// <summary>
    /// Decides a command and, when it is allowed, runs it in Saffron's sandbox (feature 0006, section 3.3; ADR 0038): the
    /// same decision as <see cref="RequestPermissionAsync"/>, with one more fixed rule (no command where the sandbox cannot
    /// run), then the command, in the thread's folder, with the folder the last one ended in. Returns what the agent is
    /// told. Cancelled when the runtime stops waiting or the turn stops; the command is killed then.
    /// A host with no command runner refuses every command.
    /// </summary>
    /// <param name="timeout">The agent's timeout, in milliseconds, as given; the runner clamps it.</param>
    ValueTask<CommandReply> RunCommandAsync(PermissionRequest request, double? timeout, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new CommandReply(Commands.SandboxMessages.For(Commands.SandboxReasons.UnsupportedPlatform), IsError: true, Allowed: false));

    /// <summary>
    /// Decides a check of one of Saffron's own files (feature 0038, ADR 0082) as <see cref="RequestPermissionAsync"/> decides a read, and,
    /// when it is allowed, answers whether Saffron would load the file at <paramref name="path"/>, in the words for the agent.
    /// Cancelled when the runtime stops waiting or the turn stops. A host with no check refuses it.
    /// </summary>
    /// <param name="path">As the agent gave it; which paths are taken is Core's to say.</param>
    ValueTask<CommandReply> CheckFileAsync(PermissionRequest request, string path, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new CommandReply(Permissions.PermissionMessages.NotGranted, IsError: true, Allowed: false));

    /// <summary>
    /// Decides a call of one of <see cref="TurnRequest.ConnectionTools"/> and, when it is allowed, makes it (feature 0039). Returns what
    /// the agent is told. A name that is not one of this turn's is refused and nothing is sent; so is every call where a host has no
    /// connections.
    /// </summary>
    /// <param name="request">Its tool by <see cref="OfferedTool.Name"/>, and the input exactly as the agent gave it.</param>
    ValueTask<CommandReply> CallConnectionToolAsync(PermissionRequest request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new CommandReply(Permissions.PermissionMessages.NotGranted, IsError: true, Allowed: false));

    /// <summary>The runtime did not take these of <see cref="TurnRequest.ConnectionTools"/> (AC-5): a call of one is refused from here on, and the thread says so. Before anything the agent does.</summary>
    ValueTask DropConnectionToolsAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <summary>
    /// Issue #2: the absolute paths of the empty stubs the runtime makes in the working folder as it starts, each absent
    /// before this turn. While one is still an empty regular file, the turn's commands' git does not list it. Called once,
    /// before the runtime starts; a later call replaces the list. A host with no command runner ignores it.
    /// </summary>
    void NoteRuntimeStubs(IReadOnlyList<string> paths)
    {
    }
}

/// <summary>
/// What a command call, or a file check (feature 0038), answers the agent (feature 0006, section 3.3). <paramref name="IsError"/>: the call failed (refused,
/// non-zero exit, timed out, the sandbox could not start). <paramref name="Allowed"/>: Saffron decided to run it, which the
/// adapter's tripwire holds a successful result against.
/// </summary>
public sealed record CommandReply(string Text, bool IsError, bool Allowed);

public enum LimitState { Allowed, Warning, Rejected }

/// <summary>Counts the provider reported for one turn. No cost figure: on a subscription it is notional (S3).</summary>
public sealed record TurnUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, TimeSpan Duration, TimeSpan ProviderDuration);

/// <summary>A closed set. Exactly one TurnCompleted or TurnFailed ends every stream that is not cancelled.</summary>
public abstract record ProviderEvent;

/// <summary>The session exists and passed the adapter's start-up checks. Nothing before this is shown to the user.</summary>
public sealed record SessionStarted(string SessionHandle, string RuntimeVersion) : ProviderEvent;

/// <summary>
/// The session the turn was asked to resume is not there any more (its files are gone). The turn then fails;
/// Core forgets the handle, so the next message starts a new session instead of failing the same way for ever.
/// </summary>
public sealed record SessionLost : ProviderEvent;

public sealed record MessageStarted : ProviderEvent;

public sealed record TextDelta(string Text) : ProviderEvent;

/// <summary>The whole text of the message that just ended. It is the durable text; if it differs from the deltas, it wins.</summary>
public sealed record MessageCompleted(string Text) : ProviderEvent;

public sealed record LimitStatus(LimitState State, DateTimeOffset? ResetsAt) : ProviderEvent;

public sealed record UsageReported(TurnUsage Usage) : ProviderEvent;

public sealed record TurnCompleted : ProviderEvent;

/// <param name="Code">A short machine code for the log and the event row, for example "api_status_429" or "init_mcp_servers". Never provider prose.</param>
public sealed record TurnFailed(RunErrorKind Kind, bool Retryable, DateTimeOffset? RetryAfter, string Code) : ProviderEvent;

/// <summary>What a tool does, as the adapter knows it; Core maps it to the row's colour (D-15).</summary>
public enum ToolEffect { Reads, Writes, Runs, Network, Other }

/// <summary>
/// The adapter's own check of a call against the policy, made when the call arrives (feature 0002, section 3.4).
/// <see cref="Protected"/>: a write to a file or folder the runtime itself keeps in the working folder and may read
/// on start (infosec F1); refused by the policy, so a success is a breach.
/// <see cref="Repository"/>: a path or pattern in a git folder, reads included (feature 0004, section 5.1, Z-4).
/// <see cref="SearchUnproven"/>: a search that names no git folder, on a version of the runtime not seen to leave them out of it (ADR 0081).
/// </summary>
public enum ToolVerdict { Allowed, NotGranted, OutsideFolder, Protected, Repository, SearchUnproven }

public enum ToolOutcome { Succeeded, Failed, Denied }

/// <summary>A tool call, whole, as the runtime is about to run it (or has started).</summary>
/// <param name="CallId">The runtime's own id for the call; opaque to Core.</param>
/// <param name="Target">What the row shows: a path relative to the working directory, a pattern, or the input's first line; at most 200 characters.</param>
/// <param name="InputJson">The call's whole input as the runtime gave it.</param>
public sealed record ToolCallStarted(string CallId, string Name, ToolEffect Effect, string Target, string InputJson, ToolVerdict Verdict) : ProviderEvent
{
    /// <summary>For a search, where its filter is in <paramref name="Target"/>, or its end without one; null for any other call, whose target is a path or words.</summary>
    public SearchFilter? Filter { get; init; }
}

/// <summary>Where in a search's target its filter is (feature 0047, DQ-276).</summary>
/// <param name="At">Where " in " before it begins; the target's length without a filter.</param>
/// <param name="Added">How many characters at the target's end the adapter put there itself, to leave git folders out (ADR 0081); 0 for none.</param>
public sealed record SearchFilter(int At, int Added);

/// <param name="Text">The result's text blocks joined. Non-text blocks are counted in OmittedBlocks and not kept (D-8).</param>
/// <param name="ExitCode">Always null from an adapter whose ReportsExitCodes is false.</param>
public sealed record ToolResult(string CallId, ToolOutcome Outcome, string Text, int OmittedBlocks, int? ExitCode = null) : ProviderEvent;

/// <summary>
/// The structured result a turn asked for with <see cref="TurnRequest.OutputSchema"/>: the runtime's raw JSON, at most
/// once, before <see cref="TurnCompleted"/> (feature 0008, section 1). Core checks it; a turn without it is a miss.
/// </summary>
public sealed record OutputReturned(string Json) : ProviderEvent;

// A later slice adds ThinkingProgress(estimatedTokens). There is deliberately no
// tool-output-chunk event: S3(g) found none, and StreamsToolOutput says so.

/// <param name="WorkingDirectoryShared">
/// True for a My checkout thread: the runtime's temp and cache folders are named after a folder other threads share,
/// so the adapter leaves them (feature 0004, R-041, Z-5).
/// </param>
public sealed record SessionDataRef(string? SessionHandle, string WorkingDirectory, string ProviderStateDirectory, string ThreadKey, bool WorkingDirectoryShared = false);

/// <summary>
/// A cancelled turn that, while it stopped, saw a call run outside the policy (feature 0002, section 3.4; the second
/// review of slice 2a). The stream ends with it in place of <see cref="OperationCanceledException"/>, which it
/// extends, so a caller that knows only cancellation still stops. Core records the failure and forgets the session.
/// </summary>
public sealed class TurnBreachedException : OperationCanceledException
{
    public TurnBreachedException()
        : this(string.Empty)
    {
    }

    /// <param name="code">The failure's short machine code, as <see cref="TurnFailed.Code"/>.</param>
    public TurnBreachedException(string code)
        : base("A tool call ran outside the policy while the turn was stopping.")
    {
        Code = code;
    }

    public TurnBreachedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = string.Empty;
    }

    /// <summary>The failure's short machine code, for the log and the error row. Never provider prose.</summary>
    public string Code { get; }
}

public interface IProvider
{
    ProviderId Id { get; }

    /// <summary>The provider's name as the user sees it. The only place it is written is the adapter.</summary>
    string DisplayName { get; }

    ProviderCapabilities Capabilities { get; }

    ICredentialScheme Credentials { get; }

    Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken);

    /// <summary>The name of the program the adapter drives, as the Providers card shows it. Defaults to the provider's own name.</summary>
    string RuntimeName => DisplayName;

    /// <summary>What a reply's model line names the models by (DQ-17). Defaults to the provider's own name.</summary>
    string ModelFamilyName => DisplayName;

    /// <summary>
    /// What the user has an account with, as a sentence names it ("Connect … to start", DQ-15). Defaults to the
    /// provider's own name. The only place it is written is the adapter.
    /// </summary>
    string AccountName => DisplayName;

    /// <summary>
    /// The tool names the adapter knows, which it and Core log as they are; any other name is runtime data and is
    /// logged as <c>other</c> with its length (infosec F6; one list for both since the second review). The names
    /// are the adapter's, so this is where they come from.
    /// </summary>
    IReadOnlyCollection<string> KnownToolNames { get; }

    /// <summary>The version of the spawn contract (arguments, environment, init check). A stored preflight result with another value counts as not run.</summary>
    int RuntimeContractVersion { get; }

    /// <summary>Whether the parser and the checks were written against this version of the program (R-002, R-021).</summary>
    bool IsTestedVersion(string version);

    /// <summary>The version the card names as the one Saffron was tested with (DQ-29); null when the adapter names none.</summary>
    string? TestedVersion => null;

    /// <summary>The adapter's words for the project files a Blocked version would load (DQ-56), for the card's sentence; null for none.</summary>
    string? RuntimeProjectFiles => null;

    /// <summary>
    /// True when a failed preflight's <paramref name="code"/> shows the program would load a project's own files: no
    /// check again can pass it, so the card says Blocked rather than Check failed (DQ-56). The code is the adapter's.
    /// </summary>
    bool PreflightBlocks(string code) => false;

    /// <summary>
    /// True when a failed preflight's <paramref name="code"/> means only that the program's test run left a file the
    /// adapter doesn't expect, every other check having held (feature 0017, ADR 0060): the card says Unexpected file and
    /// the user may allow it for the pin. The code is the adapter's.
    /// </summary>
    bool PreflightLeftUnexpectedFile(string code) => false;

    /// <summary>The one PATH search (feature 0002, section 2.2): finds the program, follows every link, applies every refusal, asks its version. Starts no process but the version run.</summary>
    Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken);

    /// <summary>Re-reads the identity of every file and folder in the pin's chain and compares the target with the pin. Starts no process. Null when it may be started; otherwise a refusal code (<c>runtime_changed</c>, <c>refused_owner</c>, …).</summary>
    string? CheckRuntime(RuntimePin pin);

    /// <summary>
    /// <see cref="CheckRuntime"/> and the content hash of the pinned file (feature 0003, D-14; R-024): at every app start.
    /// Reads the whole file. An adapter with no hash to compare does what <see cref="CheckRuntime"/> does.
    /// </summary>
    string? VerifyRuntime(RuntimePin pin) => CheckRuntime(pin);

    /// <summary>R-021: the turn contract with no token, fresh folders and a fixed text; passes only when the program could not authenticate and every init check held (section 2.5).</summary>
    Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken);

    /// <summary>
    /// Runs one turn. A provider failure is a TurnFailed event, never an exception. Cancelling stops the turn:
    /// every process the adapter started is dead before the enumerator completes with OperationCanceledException,
    /// or with <see cref="TurnBreachedException"/> when a call ran outside the policy while it stopped.
    /// </summary>
    IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken);

    /// <summary>Removes every file the adapter's runtime wrote for a thread, inside and outside the state directory.</summary>
    /// <remarks>
    /// <see cref="SessionDataRef.SessionHandle"/> names one session at most, but a workflow thread has a session per step
    /// (feature 0013, section 4.1). An adapter deletes by <see cref="SessionDataRef.ThreadKey"/> and the thread's own
    /// folders, never by the handle alone, so no step's session is left behind.
    /// </remarks>
    Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken);

    /// <summary>
    /// Runs now whatever tidy-up a cut-short turn of this thread left for "before its next turn" (feature 0004, X2c-B4), so
    /// the runtime's leftovers are gone before a catch-up snapshot records the folder (feature 0005, section 6.2, D-12).
    /// Does nothing when nothing is pending, which is all an adapter with no leftovers needs.
    /// </summary>
    Task TidyAsync(SessionDataRef data, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// The provider's small model, for a call that only writes a little text, such as the commit message draft (feature 0020, AC-4;
    /// ADR 0063, point 6). Null: the provider names none, and such a call uses the thread's model. The name is the adapter's.
    /// </summary>
    string? SmallModelAlias => null;

    /// <summary>
    /// Asks the provider's small model for a thread's title (feature 0029, ADR 0070), once, after the thread has started. The call has
    /// no tools, no MCP server, no session kept or resumed and no project: it runs in <see cref="TitleRequest.WorkingDirectory"/>, an
    /// empty folder of Saffron's own, which the adapter makes if it uses it and Core removes afterwards with the state folder. The
    /// model and the flags are the adapter's. A failure is a reply with a code, never an exception; cancelling stops the call, and
    /// every process the adapter started is dead before the task ends. Null: the provider has no such operation, and the thread keeps
    /// its first-line title.
    /// </summary>
    Task<TitleReply?> TitleAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken) => Task.FromResult<TitleReply?>(null);

    /// <summary>What the adapter's <see cref="CheckAsync"/> is, and which models passed Saffron's test with it (ADR 0086, point 11); null for a provider that can't answer approvals.</summary>
    CheckerSupport? Checker => null;

    /// <summary>
    /// Asks a model of <see cref="CheckRequest.Size"/> whether one command may run, for the user (feature 0046, AC-9; ADR 0086, point 4): a call held as
    /// <see cref="TitleAsync"/>'s is, with <see cref="CheckRequest.Instructions"/> as the whole of its system prompt. It knows nothing of
    /// an earlier one. A failure, a tool call, a second message and an answer that is too long are each a reply with a code, never an
    /// exception; Core sets the time it may take by cancelling. Null: the provider has no such operation, and the user is asked.
    /// </summary>
    /// <remarks>Never made unless <see cref="Checker"/> is there.</remarks>
    Task<CheckReply?> CheckAsync(CheckRequest request, ITurnHost host, CancellationToken cancellationToken) => Task.FromResult<CheckReply?>(null);
}

/// <summary>A call, of the small model unless it says otherwise, that keeps nothing (features 0029 and 0046): one message, with what a turn needs to start.</summary>
public abstract record SmallCallRequest
{
    /// <summary>The whole message, with what others wrote cut and fenced as data by Core. Never logged.</summary>
    public required string Message { get; init; }

    /// <summary>A folder of Saffron's own for this call alone, not yet made: never a project's. Core removes it afterwards.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>A folder Saffron owns where the runtime keeps its files for this call alone. Core removes it afterwards.</summary>
    public required string ProviderStateDirectory { get; init; }

    /// <summary>The credential turns use, read through the host when the call starts.</summary>
    public required CredentialKind Credential { get; init; }

    /// <summary>The pinned program turns run (R-020); an adapter that drives a program does not call without it.</summary>
    public RuntimePin? Runtime { get; init; }

    /// <summary>As <see cref="TurnRequest.RuntimeUntestedAllowed"/>.</summary>
    public bool RuntimeUntestedAllowed { get; init; }

    public TurnTimeouts Timeouts { get; init; } = TurnTimeouts.Default;

    /// <summary>Its name alone: a log must never hold the message.</summary>
    public sealed override string ToString() => GetType().Name;
}

/// <summary>A title call (feature 0029, ADR 0070): the message is Saffron's fixed instructions and the task, fenced.</summary>
public sealed record TitleRequest : SmallCallRequest;

/// <summary>How large a model a call asks for, in no provider's words; the adapter maps it to one of its own. A larger one may take longer, and more of the allowance.</summary>
public enum ModelSize
{
    /// <summary>The smallest and fastest.</summary>
    Small,

    Medium,

    Large,
}

/// <summary>One question to the checker (feature 0046, AC-7): the message is Core's question.</summary>
public sealed record CheckRequest : SmallCallRequest
{
    /// <summary>How large a model answers. Only the adapter knows its name (AC-9).</summary>
    public ModelSize Size { get; init; }

    /// <summary>One of <see cref="IProvider.ModelsAsync"/>'s aliases, which then counts and not <see cref="Size"/>: the model the user set for approvals; null for none.</summary>
    public string? ModelAlias { get; init; }

    /// <summary>The call's system prompt: Saffron's own fixed words, and nothing of the user's or an agent's, since a process's arguments can be read by the user's other programs.</summary>
    public required string Instructions { get; init; }

    /// <summary>
    /// Told the whole of the model's text so far, whenever more of it comes, and an empty one when its message ended without any; null for nobody. It is
    /// told of words that no reply will hold, since a call that fails, breaks the rules or is stopped has no answer: never act on them. Never logged.
    /// </summary>
    public Action<string>? TextCame { get; init; }
}

/// <summary>What the checker's call came back with (feature 0046): the one message, raw, which Core reads strictly; or a short machine code saying why there is none.</summary>
/// <param name="Text">The answer as the model gave it; null when there is none.</param>
/// <param name="FailureCode">Null when the call completed; otherwise a code. Never provider prose.</param>
public sealed record CheckReply(string? Text, string? FailureCode = null)
{
    /// <summary>For a call the provider ended, the kind of its failure: <see cref="RunErrorKind.UsageLimit"/> for a used-up allowance.</summary>
    public RunErrorKind? FailureKind { get; init; }

    /// <summary>For a used-up allowance, when the provider says it is there again; null when it didn't say, and then it may be a short limit on requests.</summary>
    public DateTimeOffset? AllowanceReturnsAt { get; init; }

    /// <summary>What stands between the names in <see cref="Model"/>.</summary>
    public const string BetweenModels = ", ";

    /// <summary>The provider declined to give this answer, by its own safety. The user is asked, and it isn't tried again.</summary>
    public bool WasDeclined { get; init; }

    /// <summary>The model the runtime says it used, not the alias it was asked for; every one of them, with <see cref="BetweenModels"/> between, if it names several; null when it didn't say.</summary>
    public string? Model { get; init; }

    /// <summary>What the call used; null when it ended before the runtime said.</summary>
    public TurnUsage? Usage { get; init; }

    /// <summary>Its code alone: a log must never hold the answer.</summary>
    public override string ToString() => $"{nameof(CheckReply)} {FailureCode ?? "answered"}";
}

/// <summary>What a title call came back with: the model's answer, raw, which Core cleans as data; or, with no answer, a short machine code saying why.</summary>
/// <param name="Text">The answer as the model gave it; null when there is none.</param>
/// <param name="FailureCode">Null when the call completed; otherwise a code such as <c>credential_missing</c>. Never provider prose.</param>
public sealed record TitleReply(string? Text, string? FailureCode = null);
