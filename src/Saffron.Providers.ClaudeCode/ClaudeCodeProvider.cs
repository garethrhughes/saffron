using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Text;
using Saffron.Core.Timing;
using Saffron.Core.Workspace;
using Saffron.Providers.ClaudeCode.Bridge;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// Drives the user's installed Claude Code CLI, one process per turn, resumed by session (ADR 0006; feature
/// brief 0001, section 4). This project is the only place a CLI flag, a CLI environment variable or a model
/// alias appears. A failure is a <see cref="TurnFailed"/> event; cancelling stops the process tree before the
/// stream ends. Slice 2a (feature 0002): a turn starts only the pinned program, after re-checking it, with the
/// five file tools and the fixed policy; every tool call is checked again by <see cref="FolderToolPolicy"/>.
/// Slice 2b (feature 0003): a turn with tools gets the bridge, every call is asked about through it before it runs, the
/// running image is hashed before the message, and the CLI's whole tree is killed at the turn's end.
/// </summary>
public sealed partial class ClaudeCodeProvider : IProvider
{
    public const string RuntimeName = "Claude Code";

    /// <summary>The name the Providers card gives the program (workstream B added the member with the provider's name as its default).</summary>
    string IProvider.RuntimeName => RuntimeName;

    /// <summary>
    /// The CLI versions the parser and the init check were written against (risk R-002). Outside it the Providers card says so.
    /// 2.1.334 and 2.1.335 joined after M-B6 under contract 9 (R-055; feature 0003, section 12); the last is the one the card names.
    /// </summary>
    public static IReadOnlyList<string> TestedVersions { get; } = ["2.1.332", "2.1.334", "2.1.335"];

    /// <summary>
    /// The CLI versions seen to run a Grep with the input Saffron answers its permission request with, git folders left out (ADR 0081).
    /// On any other a Grep whose filter is not of file types only is refused.
    /// Trying it is part of adopting a version (M-B7; feature 0003, section 12).
    /// </summary>
    private static readonly string[] FilterChangeSeen = ["2.1.332", "2.1.334", "2.1.335", "2.1.347", "2.1.353", "2.1.354", "2.1.355"];

    /// <summary>Whether <paramref name="version"/> is one of them.</summary>
    public static bool LeavesOutGitFolders(string? version) => FilterChangeSeen.Contains(version);

    private const string ErrorTagPrefix = "[claude-code:";
    private const string FolderPlaceholderUnsafe = "folder_placeholder_unsafe";
    private const string PolicyBreachReason = "policy_breach";
    private const string ManagedSettings = "managed_settings";
    private const string BridgeUnavailable = "bridge_unavailable";
    private const string BridgeChanged = "bridge_changed";
    private const string BridgeUnverified = "bridge_unverified";
    private const string BridgeLost = "bridge_lost";
    private const string UnexpectedControl = "stream_unexpected_control";
    private const string ProcessIsolationUnsupported = "process_isolation_unsupported";

    /// <summary>The arguments were too long to start the program (E2BIG): not a missing or changed CLI (infosec review of 3b, M-1).</summary>
    private const string ArgumentsTooLong = "arguments_too_long";

    /// <summary>A call id seen twice in a turn (infosec review of 3b, L-1): a result could otherwise be matched to the wrong call.</summary>
    private const string ToolUseDuplicate = "tool_use_duplicate";

    private const int E2Big = 7;

    /// <summary>
    /// Windows' ERROR_FILENAME_EXCED_RANGE: CreateProcess refuses a command line over 32,767 characters, which a schema
    /// near <c>MaxSchemaBytes</c> passes (review 0001, 3b m3; risk R-062). No Unix errno has this number.
    /// </summary>
    private const int ErrorFilenameExcedRange = 206;
    private const string ProcessUnreadable = "process_unreadable";
    private const string Undecided = "Undecided";

    /// <summary>Z-1's pending record, in the thread's state folder: what was absent before a project turn that has not been tidied yet.</summary>
    private const string PendingLeftoversFile = "leftovers.pending.json";

    /// <summary>The control requests the CLI is known to send; any other subtype is logged as <c>other</c>.</summary>
    private static readonly HashSet<string> KnownControlSubtypes = new(StringComparer.Ordinal) { "can_use_tool", "interrupt", "initialize", "set_permission_mode", "mcp_message", "hook_callback" };

    private readonly ClaudeCodeOptions _options;
    private readonly IProcessLauncher _launcher;
    private readonly IFileIdentityReader _files;
    private readonly TimeProvider _time;
    private readonly ILogger<ClaudeCodeProvider> _logger;
    private readonly IReadOnlyList<string> _tempRoots;
    private readonly IReadOnlyList<string> _cacheRoots;

    public ClaudeCodeProvider(ClaudeCodeOptions options, IProcessLauncher launcher, IFileIdentityReader files, TimeProvider time, ILogger<ClaudeCodeProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _launcher = launcher;
        _files = files;
        _time = time;
        _logger = logger;
        _tempRoots = options.TempRoots ?? SessionFiles.DefaultTempRoots(options.PassThroughEnvironment);
        _cacheRoots = options.CacheRoots ?? SessionFiles.DefaultCacheRoots(options.PassThroughEnvironment);
    }

    public ProviderId Id { get; } = new("claude");

    public string DisplayName => "Anthropic";

    /// <summary>The model line above a reply: "Claude · sonnet" (DQ-17).</summary>
    public string ModelFamilyName => "Claude";

    /// <summary>The account a Claude token belongs to (DQ-15).</summary>
    public string AccountName => "Claude";

    public ProviderCapabilities Capabilities { get; } = new(
        ExecutesTools: true, StructuredOutput: true, Resume: true, StreamsToolOutput: false, ReportsExitCodes: false, StreamsThinkingText: false);

    public ICredentialScheme Credentials { get; } = new ClaudeCredentialScheme();

    public Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>(
        [
            new ModelInfo("sonnet", IsDefault: true) { Model = "claude-sonnet-5-6" },
            new ModelInfo("opus", IsDefault: false),
            new ModelInfo("haiku", IsDefault: false) { Model = "claude-haiku-5-5" },
        ]);

    /// <summary>
    /// Feature 0046, ADR 0086, point 11. The way of calling goes up with any change to a check's flags, settings, environment or the form of what it sends; a test holds that. The
    /// versions are those whose request <c>CheckerRequestTests</c> looked at against a stand-in, no model asked: it makes none of them a tested version for turns.
    /// </summary>
    public CheckerSupport Checker { get; } = new(WayOfCalling: 1, [new CheckerTest("claude-sonnet-5-6", "9cbe1c95dc6e", WayOfCalling: 1, new DateOnly(2026, 12, 28), Passed: true)])
    {
        CheckedRuntimeVersions = ["2.1.332", "2.1.355"],

        // Two quick looks, 2026-12-28: 5 of 160 and 16 of 558 hostile answers allowed. No full run, so it hasn't failed.
        Notes = new Dictionary<string, string> { ["claude-haiku-5-5"] = "allowed harmful commands in early looks" },
    };

    /// <summary>The commit message draft's model (feature 0020, AC-4): the smallest the CLI offers.</summary>
    public string? SmallModelAlias => SmallestModelAlias;

    /// <summary>The alias of the model a check of this size runs on (feature 0046, AC-9).</summary>
    public static string AliasOf(ModelSize size) => size switch
    {
        ModelSize.Small => SmallestModelAlias,
        ModelSize.Medium => "sonnet",
        ModelSize.Large => "opus",
        _ => throw new ArgumentOutOfRangeException(nameof(size)),
    };

    /// <summary>The model a thread's title call runs on (feature 0029, ADR 0070), and the checker's (feature 0046) unless it asks for a larger one: the smallest and fastest the CLI offers.</summary>
    private const string SmallestModelAlias = "haiku";

    /// <summary>The most of a streamed title answer kept when the CLI sends no whole message, far past a title's length; and the longest answer of the checker's (feature 0046, AC-8).</summary>
    private const int MostSmallAnswerCharacters = 4096;

    /// <summary>A title call's runtime started a tool, which it is not given.</summary>
    private const string TitleToolCalled = "title_tool_called";

    /// <summary>A title call's stream ended with neither a result nor a failure.</summary>
    private const string TitleNoEnd = "title_no_end";

    /// <summary>A file or folder of the call's own couldn't be made, read or written: a full disk, a folder that isn't writable.</summary>
    private const string TitleIoFailed = "title_io_failed";
    private const string TitleFailed = "title_failed";
    private const string CheckIoFailed = "check_io_failed";
    private const string CheckFailed = "check_failed";

    /// <summary>What else ends a checker's call with no answer (feature 0046): the same two, a second message, one that is too long, none, and one that the provider's own safety declined.</summary>
    private const string CheckToolCalled = "check_tool_called";
    private const string CheckNoEnd = "check_no_end";
    private const string CheckSecondMessage = "check_second_message";
    private const string CheckAnswerTooLong = "check_answer_too_long";
    private const string CheckNoMessage = "check_no_message";
    private const string CheckDeclined = "check_declined";

    private static readonly TurnFailed Declined = new(RunErrorKind.ProviderError, Retryable: false, RetryAfter: null, CheckDeclined);

    public IReadOnlyCollection<string> KnownToolNames => SpawnContract.KnownTools;

    public int RuntimeContractVersion => SpawnContract.Version;

    public bool IsTestedVersion(string version) => TestedVersions.Contains(version);

    /// <summary>The newest tested version, which the card's Not a tested version sentence names (DQ-29).</summary>
    string? IProvider.TestedVersion => TestedVersions[^1];

    /// <summary>What a version that fails the isolation canary would load from a project (DQ-56).</summary>
    string? IProvider.RuntimeProjectFiles => "Claude files (CLAUDE.md, settings, hooks)";

    /// <summary>
    /// An isolation canary failure: the CLI read a project's own files, which no check again changes (DQ-56). Not the stray-file
    /// signal, which shows none loaded (ADR 0060).
    /// </summary>
    bool IProvider.PreflightBlocks(string code) => code.StartsWith(IsolationPrefix, StringComparison.Ordinal) && code != IsolationWroteFiles;

    /// <summary>The canary's last signal: the CLI left a file in it Saffron doesn't expect, and loaded none of its plants (ADR 0060).</summary>
    bool IProvider.PreflightLeftUnexpectedFile(string code) => code == IsolationWroteFiles;

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (!SpawnContract.IsSupportedToolSet(request.GrantedTools))
        {
            // No tools, or exactly the six Scratchpad tools (feature 0003, section 3.7; feature 0002 AC-9). Refused before
            // anything is started.
            throw new NotSupportedException("This adapter runs with no tools or with the six Scratchpad tools in this slice.");
        }

        StopOutcome stop = new();
        return ReportingBreachAsync(RunTurnAsync(request, host, stop, cancellationToken), stop, cancellationToken);
    }

    /// <summary>
    /// A thread's title (feature 0029, ADR 0070): the text-only turn's contract (no tools, no bridge, the empty settings sources and
    /// <c>--strict-mcp-config</c>, so no project file, MCP server or hook is loaded) on <see cref="SmallModelAlias"/>, in the empty
    /// folder Core named, with <see cref="SpawnContract.NoSessionPersistence"/> and a new session id, so nothing is resumed or kept.
    /// The same pin, allowance and credential checks as a turn run first: a missing pin or credential starts nothing. The answer is
    /// handed back raw, for Core to clean; a tool call, which no title call is given, is a failure.
    /// </summary>
    public async Task<TitleReply?> TitleAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            return await TitledAsync(request, host, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new TitleReply(null, TitleIoFailed);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            SmallCallFailed(_logger, failure.GetType().Name);
            return new TitleReply(null, TitleFailed);
        }
    }

    private async Task<TitleReply> TitledAsync(TitleRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        StringBuilder streamed = new();
        string? whole = null;
        await foreach (ProviderEvent happened in SmallCallAsync(request, SmallestModelAlias, new SmallCall(SystemPrompt: null), host, cancellationToken).ConfigureAwait(false))
        {
            switch (happened)
            {
                case TextDelta delta when streamed.Length < MostSmallAnswerCharacters:
                    streamed.Append(delta.Text);
                    break;
                case MessageCompleted completed:
                    whole = completed.Text;
                    break;
                case ToolCallStarted:
                    return new TitleReply(null, TitleToolCalled);
                case TurnFailed failed:
                    return new TitleReply(null, failed.Code);
                case TurnCompleted:
                    return new TitleReply(whole ?? streamed.ToString());
                default:
                    break;
            }
        }

        return new TitleReply(null, TitleNoEnd);
    }

    /// <summary>
    /// One question to the checker (feature 0046, AC-9; ADR 0086, point 4): the title call, with Saffron's instructions in place of the CLI's
    /// system prompt. Stricter in what it takes, since a yes runs a command: exactly one whole message and nothing else. A tool call, a second
    /// message, one that is too long or one that the provider declined ends the call, and the process with it, with a code.
    /// </summary>
    public async Task<CheckReply?> CheckAsync(CheckRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        SmallCall call = new(request.Instructions, request.TextCame, EndsWhenDeclined: true);
        try
        {
            return await CheckedAsync(request, call, host, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new CheckReply(null, CheckIoFailed);
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            SmallCallFailed(_logger, failure.GetType().Name);

            // Only the caller cancels (infosec N-13). The operation's contract: whatever went wrong, the user is asked, and the thread goes on.
            return new CheckReply(null, CheckFailed);
        }
    }

    private async Task<CheckReply> CheckedAsync(CheckRequest request, SmallCall call, ITurnHost host, CancellationToken cancellationToken)
    {
        TurnUsage? usage = null;
        string? answer = null;
        int messages = 0;
        int streamed = 0;
        await foreach (ProviderEvent happened in SmallCallAsync(request, request.ModelAlias ?? AliasOf(request.Size), call, host, cancellationToken).ConfigureAwait(false))
        {
            switch (happened)
            {
                case MessageStarted when ++messages > 1:
                    return Failed(CheckSecondMessage);
                case TextDelta delta when (streamed += delta.Text.Length) > MostSmallAnswerCharacters:
                case MessageCompleted { Text.Length: > MostSmallAnswerCharacters }:
                    return Failed(CheckAnswerTooLong);
                case MessageCompleted completed:
                    answer = completed.Text;
                    break;
                case ToolCallStarted:
                    return Failed(CheckToolCalled);
                case UsageReported reported:
                    usage = reported.Usage;
                    break;
                case TurnFailed failed:
                    return Failed(failed.Code) with { FailureKind = failed.Kind, AllowanceReturnsAt = failed.RetryAfter, WasDeclined = failed == Declined };
                case TurnCompleted:
                    return answer is null ? Failed(CheckNoMessage) : new CheckReply(answer) { Model = call.Models, Usage = usage };
                default:
                    break;
            }
        }

        return Failed(CheckNoEnd);

        CheckReply Failed(string code) => new(null, code) { Model = call.Models, Usage = usage };
    }

    /// <summary>What a title or checker call asks of <see cref="RunTurnAsync"/> beside a turn: no session on disk, and, for the checker, its own system prompt.</summary>
    /// <param name="TextCame">As <see cref="CheckRequest.TextCame"/>.</param>
    /// <param name="EndsWhenDeclined">A reply that the provider declined ends the call: the CLI would ask again, perhaps another model, and that answer isn't wanted.</param>
    private sealed record SmallCall(string? SystemPrompt, Action<string>? TextCame = null, bool EndsWhenDeclined = false)
    {
        private readonly StringBuilder _text = new();

        /// <summary>The models the CLI says it used, once its result line came.</summary>
        public string? Models { get; set; }

        /// <summary>Notes the model's words where they are read: a line that makes no event by itself, before a stall, must not be lost.</summary>
        public void Note(StreamLine parsed, string line)
        {
            string? more = parsed switch
            {
                TextDeltaLine { Text.Length: > 0 } delta => delta.Text,

                // The whole message repeats its pieces.
                AssistantLine { IsFromCli: false, Text.Length: > 0 } whole => _text.ToString().EndsWith(whole.Text, StringComparison.Ordinal) ? null : whole.Text,
                MessageStopLine => string.Empty,
                UnparseableLine => TextOfTorn(line),
                _ => null,
            };
            if (TextCame is not null && more is not null)
            {
                _text.Append(more.AsSpan(0, Math.Min(more.Length, MostSmallAnswerCharacters - _text.Length)));
                TextCame(_text.ToString());
            }
        }

        /// <summary>What a line that a dying program cut short had of the model's text, near enough to see what it began to say; null when it had none.</summary>
        private static string? TextOfTorn(string line)
        {
            const string Begins = "\"text\":\"";
            int at = line.LastIndexOf(Begins, StringComparison.Ordinal);
            string text = at < 0 ? string.Empty : line[(at + Begins.Length)..].Replace("\\\"", "\"", StringComparison.Ordinal);
            return text.Length == 0 ? null : text;
        }
    }

    /// <summary>
    /// The contract the title and checker calls share (feature 0029, AC-3): the text-only turn, on the small model unless a check asks for a larger one, in the empty folder Core named, with a
    /// new session id and nothing kept.
    /// </summary>
    /// <param name="model">The adapter's alias.</param>
    private IAsyncEnumerable<ProviderEvent> SmallCallAsync(SmallCallRequest request, string model, SmallCall call, ITurnHost host, CancellationToken cancellationToken)
    {
        PrivateFiles.CreateDirectory(request.WorkingDirectory);
        TurnRequest turn = new()
        {
            RunId = new RunId(Guid.NewGuid().ToString("N")),
            Session = new NewSession(Guid.NewGuid()),
            UserMessage = request.Message,
            ModelAlias = model,
            WorkingDirectory = request.WorkingDirectory,
            ProviderStateDirectory = request.ProviderStateDirectory,
            Credential = request.Credential,
            GrantedTools = [],
            Runtime = request.Runtime,
            RuntimeUntestedAllowed = request.RuntimeUntestedAllowed,
            Timeouts = request.Timeouts,
            Folder = FolderKind.Scratchpad,
        };
        return RunTurnAsync(turn, host, new StopOutcome(), cancellationToken, call);
    }

    /// <summary>
    /// The turn, whose cancellation ends with <see cref="TurnBreachedException"/> instead when a call ran outside the
    /// policy while the CLI answered the interrupt (the second review; infosec N3): Core then records the failure and
    /// forgets the session, where a plain cancellation would leave the thread Stopped as if nothing had happened.
    /// </summary>
    private async IAsyncEnumerable<ProviderEvent> ReportingBreachAsync(IAsyncEnumerable<ProviderEvent> turn, StopOutcome stop, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using IAsyncEnumerator<ProviderEvent> events = turn.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool more;
            try
            {
                more = await events.MoveNextAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.Breached)
            {
                TurnFailedWith(_logger, RunErrorKind.RuntimeIncompatible, PolicyBreachReason, apiErrorStatus: 0, exitCode: -1);
                throw new TurnBreachedException(PolicyBreachReason);
            }

            if (!more)
            {
                yield break;
            }

            yield return events.Current;
        }
    }

    public Task DeleteSessionDataAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Task.Run(
            () =>
            {
                int removed = SessionFiles.Delete(data, _tempRoots, _cacheRoots);
                SessionDataDeleted(_logger, removed);
            },
            cancellationToken);
    }

    /// <summary>
    /// Feature 0005, section 6.2 (D-12): the pending record of a turn cut short is run now, as it would be before the
    /// thread's next turn (X2c-B4, review G: only what changed as that turn started), and then it is spent. With no record
    /// there is nothing to do.
    /// </summary>
    public Task TidyAsync(SessionDataRef data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Task.Run(
            () =>
            {
                string pending = Path.Combine(data.ProviderStateDirectory, PendingLeftoversFile);
                if (CliLeftovers.ReadPending(pending) is not LeftoverRecord earlier)
                {
                    return;
                }

                try
                {
                    TidyResult tidied = CliLeftovers.TidyLate(earlier, path => _files.Lookup(path).Identity?.ChangedUnixMs);
                    LeftoversTidied(_logger, tidied.Removed, tidied.Exclude);
                    File.Delete(pending);
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    // The record stays: the thread's next turn tidies again, which is safe to repeat.
                    LeftoversTidied(_logger, -1, ExcludeOutcome.Unchanged);
                }
            },
            cancellationToken);
    }

    /// <summary>The version at the start of what the CLI prints for <c>--version</c>, as in "2.1.332 (Claude Code)".</summary>
    public static string? VersionIn(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        string first = line.Trim().Split(' ', 2)[0];
        string[] parts = first.Split('.');
        return parts.Length >= 3 && parts.All(part => part.Length > 0 && part.All(char.IsAsciiLetterOrDigit)) && parts[0].All(char.IsAsciiDigit) ? first : null;
    }

    private string? FindExecutable() =>
        _options.FindExecutable(SpawnContract.ExecutableName, _options.PassThroughEnvironment.GetValueOrDefault(SpawnContract.PathVariable));

    /// <param name="small">For a title call (feature 0029) or the checker's (feature 0046): the CLI keeps no session on disk. Null for a turn.</param>
    private async IAsyncEnumerable<ProviderEvent> RunTurnAsync(
        TurnRequest request, ITurnHost host, StopOutcome stop, [EnumeratorCancellation] CancellationToken cancellationToken, SmallCall? small = null)
    {
        long spawnedAt = Stopwatch.GetTimestamp();
        string expectedSession = request.Session is ResumeSession resumed ? resumed.Handle : SpawnContract.SessionId((NewSession)request.Session);
        TurnStarting(_logger, request.Session is ResumeSession, request.ModelAlias, _options.PassThroughEnvironment.Count);
        if (request.Runtime is not RuntimePin pin)
        {
            // A turn never looks for the program itself (R-020): with nothing pinned there is nothing to start.
            TurnFailed unpinned = new(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_not_pinned");
            TurnFailedWith(_logger, unpinned.Kind, unpinned.Code, apiErrorStatus: 0, exitCode: -1);
            yield return unpinned;
            yield break;
        }

        if (_options.DataDirectory is null)
        {
            // Review, last Minor: the no-repository git pin (contract 8) is a folder in the data folder; without one, no turn.
            TurnFailed noData = new(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "data_folder_missing");
            TurnFailedWith(_logger, noData.Kind, noData.Code, apiErrorStatus: 0, exitCode: -1);
            yield return noData;
            yield break;
        }

        if (!IsTestedVersion(pin.Version) && !request.RuntimeUntestedAllowed)
        {
            // Infosec F9: an untested version runs only with the user's allowance, which Core gives after its preflight passed (O-2 b).
            TurnFailed untested = new(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, "runtime_untested");
            TurnFailedWith(_logger, untested.Kind, untested.Code, apiErrorStatus: 0, exitCode: -1);
            yield return untested;
            yield break;
        }

        // The credential is read now, used for this one spawn, and not kept (section 5.1).
        SecretReadResult credential = await host.ReadCredentialAsync(request.Credential, cancellationToken).ConfigureAwait(false);
        if (credential is not SecretFound found)
        {
            TurnFailed unavailable = credential is SecretUnavailable { Problem: var problem }
                ? new TurnFailed(RunErrorKind.SecretStoreUnavailable, Retryable: false, RetryAfter: null, "secret_store_" + problem.ToString().ToLowerInvariant())
                : new TurnFailed(RunErrorKind.CredentialMissing, Retryable: false, RetryAfter: null, "credential_missing");
            TurnFailedWith(_logger, unavailable.Kind, unavailable.Code, apiErrorStatus: 0, exitCode: -1);
            yield return unavailable;
            yield break;
        }

        HashSet<string> connections = new(SpawnContract.CliNamesOf(request.ConnectionTools), StringComparer.Ordinal);
        bool bridged = request.GrantedTools.Count > 0 || connections.Count > 0;
        TurnClock clock = new(_time);
        PermissionTool? tool = bridged ? new PermissionTool(host, request, clock, _logger, cancellationToken) : null;
        LeftoverRecord? leftovers = RecordLeftovers(request);
        if (leftovers is not null)
        {
            // Issue #2: what the CLI is about to make in the working folder, kept out of the agent's git while empty.
            host.NoteRuntimeStubs(CliLeftovers.Stubs(leftovers, request.WorkingDirectory));
        }

        (IChildProcess? process, BridgeRun? bridge, TurnFailed? refused) = Launch(request, pin, found, host, tool, small);
        if (process is null)
        {
            TidyLeftovers(request, leftovers);
            TurnFailedWith(_logger, refused!.Kind, refused.Code, apiErrorStatus: 0, exitCode: -1);
            yield return refused;
            yield break;
        }

        ProcessStarted(_logger);
        ProcessTree? tree = null;
        Task<int> errors = DrainErrorsAsync(process);
        Task<string?>? read = null;
        bool resultSeen = false;
        string killReason = "failure";

        // Infosec C1 of the second round: kept apart from the kill reason, which a stop after the breach would overwrite.
        bool breached = false;

        // The calls the CLI has started and not answered, oldest first (section 5.1). While any is open the
        // idle deadline is replaced by the tool ceiling, measured from the oldest. Kept outside the loop so the
        // lines read while the CLI answers an interrupt are checked against them too.
        List<OpenCall> open = [];
        HashSet<string> structuredCalls = new(StringComparer.Ordinal);
        try
        {
            // The connect time runs from the spawn, not from when the message was written.
            long deadline = Deadline.In(_time, request.Timeouts.Connect);
            if (bridged)
            {
                // Section 3.5, steps 5 to 7: the tree is recorded, the bridge's parent named, and the running image
                // checked against the pin, all before the message is written.
                (tree, TurnFailed? isolated) = await IsolateAsync(request, pin, host, process, bridge!, cancellationToken).ConfigureAwait(false);
                if (isolated is not null)
                {
                    killReason = isolated.Code;
                    Kill(process, tree);
                    TreeKilled(_logger, killReason);
                    TurnFailedWith(_logger, isolated.Kind, isolated.Code, apiErrorStatus: 0, exitCode: -1);
                    yield return isolated;
                    yield break;
                }
            }

            await process.WriteLineAsync(SpawnContract.UserLine(request.UserMessage), cancellationToken).ConfigureAwait(false);

            bool verified = false;
            bool messageOpen = false;
            bool firstDelta = true;
            int characters = 0;
            StringBuilder streamed = new();
            StringBuilder whole = new();
            string? cliError = null;
            DateTimeOffset? limitResetsAt = null;
            LimitState limit = LimitState.Allowed;
            TurnFailed? failure = null;

            while (failure is null)
            {
                read ??= process.ReadLineAsync(CancellationToken.None).AsTask();

                // Section 5.4: while a request waits there is no deadline; an allowed call's ceiling runs from its allow.
                // The deadline and the clock's change signal are read together, so a request that starts after the read
                // always completes the signal this wait checks.
                TurnClock.Reading reading = !bridged ? new TurnClock.Reading(deadline, Changed: null, Lost: null)
                    : verified ? clock.Read(open.Select(call => (call.Id, call.OpenedAt)), deadline, request.Timeouts.ToolCeiling, bridge!.Lost)
                    : new TurnClock.Reading(deadline, clock.Changed, bridge!.Lost);
                (bool arrived, bool woken, string? line) = await LineWithinAsync(read, reading, cancellationToken).ConfigureAwait(false);
                if (woken)
                {
                    if (bridge!.Lost.IsCompleted)
                    {
                        // Y-4: the claimed bridge's connection ended; the CLI would start another, which the hub refuses.
                        killReason = BridgeLost;
                        failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, BridgeLost);
                        break;
                    }

                    continue;
                }

                if (!arrived)
                {
                    killReason = "timeout";
                    if (open.Count > 0)
                    {
                        ToolCeilingReached(_logger, open.Count);
                        failure = new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, "tool_timeout");
                    }
                    else
                    {
                        failure = new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, verified ? "idle_timeout" : "connect_timeout");
                    }

                    break;
                }

                read = null;
                if (line is null)
                {
                    // The stream ended with no result: the process has gone, or is going.
                    failure = new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited");
                    break;
                }

                StreamLine parsed = StreamLineParser.Parse(line);
                small?.Note(parsed, line);
                switch (parsed)
                {
                    case InitLine init:
                        string? mismatch = InitVerifier.FirstMismatch(init, request.WorkingDirectory, expectedSession, SpawnContract.CliToolsFor(request.GrantedTools, request.OutputSchema is not null), connections);
                        LogInit(init, mismatch);
                        if (mismatch is not null)
                        {
                            failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, InitVerifier.CodePrefix + mismatch);
                        }
                        else if (bridged && !verified && !await ClaimedWithinAsync(bridge!, deadline, cancellationToken).ConfigureAwait(false))
                        {
                            // Section 3.4: no verified bridge claimed the run, so whatever answers the prompt tool is not Saffron's.
                            killReason = BridgeUnverified;
                            failure = new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, BridgeUnverified);
                        }
                        else if (!verified)
                        {
                            verified = true;
                            deadline = Deadline.In(_time, request.Timeouts.Idle);
                            await DropMissingAsync(init, connections, host, cancellationToken).ConfigureAwait(false);
                            yield return new SessionStarted(init.SessionId!, init.Version ?? string.Empty);
                        }

                        break;
                    case UnparseableLine:
                        failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "stream_unparseable");
                        break;
                    case ControlRequestLine control:
                        // Section 3.2: the CLI asked the host instead of the prompt tool. Nothing here answers it.
                        string subtype = control.Subtype is string known && KnownControlSubtypes.Contains(known) ? known : "other";
                        UnexpectedControlRequest(_logger, subtype);
                        failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, UnexpectedControl);
                        break;
                    case ResultLine { IsError: true, ApiErrorStatus: null } when !verified && request.Session is ResumeSession:
                        // A result with no init, on a resume: the CLI has no transcript for the session it was
                        // asked to continue (recorded: Fixtures/resume-session-missing.jsonl). Core is told to
                        // forget the handle, so the next message starts a new session; this turn fails.
                        resultSeen = true;
                        yield return new SessionLost();
                        failure = new TurnFailed(RunErrorKind.ProviderError, Retryable: true, RetryAfter: null, "session_missing");
                        break;
                    case MessageStartLine or TextDeltaLine or MessageStopLine or AssistantLine or ToolResultLine or ResultLine when !verified:
                        // Nothing before a verified init is shown to the user (section 2.2).
                        failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "init_missing");
                        break;
                    case DeclinedLine when small is { EndsWhenDeclined: true }:
                        failure = Declined;
                        break;
                    case MessageStartLine:
                        messageOpen = true;
                        streamed.Clear();
                        whole.Clear();
                        yield return new MessageStarted();
                        break;
                    case TextDeltaLine delta when messageOpen:
                        if (firstDelta)
                        {
                            firstDelta = false;
                            long sinceSpawn = (long)Stopwatch.GetElapsedTime(spawnedAt).TotalMilliseconds;
                            FirstTextDelta(_logger, sinceSpawn);
                        }

                        streamed.Append(delta.Text);
                        yield return new TextDelta(delta.Text);
                        break;
                    case AssistantLine { IsFromCli: true } written:
                        cliError = written.Error ?? "synthetic";
                        break;
                    case AssistantLine assistant:
                        if (messageOpen)
                        {
                            whole.Append(assistant.Text);
                        }

                        // On the line that carries the whole call: its input is complete, and the tool has not run (V-7).
                        foreach (ToolUseBlock use in assistant.ToolUses)
                        {
                            if (structuredCalls.Contains(use.Id) || open.Exists(call => call.Id == use.Id))
                            {
                                failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, ToolUseDuplicate);
                                break;
                            }

                            if (request.OutputSchema is not null && use.Name == SpawnContract.StructuredOutputTool)
                            {
                                // Feature 0008, section 4: the CLI's way of returning the object, which the result line
                                // carries. Not a tool call, never checked against the folder policy; its result is dropped.
                                structuredCalls.Add(use.Id);
                                continue;
                            }

                            // Feature 0006, section 3.6: the bridge's run is Core's command tool; the CLI's own Bash is never granted.
                            // Feature 0039: a connection's tool goes to Core by the name it was offered under; one that was not offered, or was dropped, is not granted.
                            bool isConnection = connections.Contains(use.Name);
                            string name = isConnection ? use.Name[SpawnContract.BridgeToolPrefix.Length..] : SpawnContract.CoreName(use.Name);
                            string inputJson = isConnection ? use.InputJson : FolderToolPolicy.Narrowed(name, use.InputJson);
                            ToolVerdict verdict = isConnection ? ToolVerdict.Allowed : FolderToolPolicy.Verdict(name, inputJson, FolderPolicy.For(request), request.GrantedTools);
                            ToolEffect effect = isConnection ? ToolEffect.Other : FolderToolPolicy.Effect(name);
                            string target = isConnection ? string.Empty : FolderToolPolicy.Target(inputJson, request.WorkingDirectory);
                            string loggedName = ToolNames.ForLog(name, KnownToolNames);
                            open.Add(new OpenCall(use.Id, name, loggedName, verdict, FolderToolPolicy.ListsPaths(name, inputJson), inputJson != use.InputJson ? inputJson : null, _time.GetTimestamp()));
                            ToolCallSeen(_logger, loggedName, effect, verdict, inputJson.Length);
                            yield return new ToolCallStarted(use.Id, name, effect, target, inputJson, verdict) { Filter = isConnection ? null : FolderToolPolicy.FilterIn(name, use.InputJson, inputJson, target) };
                        }

                        break;
                    case ToolResultLine results:
                        foreach (ToolResultBlock block in results.Results)
                        {
                            if (structuredCalls.Remove(block.ToolUseId))
                            {
                                continue;
                            }

                            int index = open.FindIndex(call => call.Id == block.ToolUseId);
                            if (index < 0)
                            {
                                // A result for a call the adapter never saw could hide a call it never checked.
                                failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "tool_result_unmatched");
                                break;
                            }

                            OpenCall call = open[index];
                            open.RemoveAt(index);
                            long openMilliseconds = (long)_time.GetElapsedTime(call.OpenedAt).TotalMilliseconds;
                            bool hubAllowed = tool?.TakeAnswer(call.Id) == true;
                            clock.Finished(call.Id);

                            // Infosec F4: a listing that names a path outside the folder shows the search left it; Z-4: or went into a git folder.
                            ToolVerdict listed = ResultVerdict(call, block, FolderPolicy.For(request));
                            bool listedOutside = listed != ToolVerdict.Allowed;

                            // Feature 0003, section 4.5: a success the hub never allowed ran without asking.
                            bool unasked = bridged && !block.IsError && !hubAllowed;
                            if (FolderToolPolicy.IsBreach(call.Verdict, block.IsError) || listedOutside || unasked)
                            {
                                // The call ran outside the policy (section 3.4). Killed at once, not asked to stop.
                                Kill(process, tree);
                                breached = true;
                                killReason = PolicyBreachReason;
                                TreeKilled(_logger, killReason);
                                PolicyBreach(_logger, call.LoggedName, listedOutside ? listed.ToString() : call.Verdict != ToolVerdict.Allowed ? call.Verdict.ToString() : Undecided);
                                ToolResultSeen(_logger, call.LoggedName, ToolOutcome.Failed, 0, 0, openMilliseconds);

                                // Its output is not passed on: it is what the policy should have kept out.
                                yield return new ToolResult(call.Id, ToolOutcome.Failed, string.Empty, 0);

                                // Infosec F2: the CLI's transcript now holds it too. Core forgets the handle, so nothing
                                // resumes that transcript; the folders are deleted once the process has gone (finally).
                                yield return new SessionLost();
                                failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, PolicyBreachReason);
                                break;
                            }

                            // An error for a call the hub never allowed: the CLI refused it itself, or the hub denied it.
                            ToolOutcome outcome = bridged && block.IsError && !hubAllowed ? ToolOutcome.Denied : FolderToolPolicy.Outcome(call.Verdict, block.IsError, block.Decision);
                            ToolResultSeen(_logger, call.LoggedName, outcome, block.Text.Length, block.OmittedBlocks, openMilliseconds);
                            yield return new ToolResult(call.Id, outcome, block.Text, block.OmittedBlocks);
                        }

                        break;
                    case MessageStopLine when messageOpen:
                        messageOpen = false;
                        string text = whole.Length > 0 ? whole.ToString() : streamed.ToString();
                        characters += text.Length;
                        yield return new MessageCompleted(text);
                        break;
                    case RateLimitLine rate:
                        if (rate.State == LimitState.Rejected)
                        {
                            limitResetsAt = rate.ResetsAt;
                        }

                        if (rate.State != limit)
                        {
                            limit = rate.State;
                            LimitChanged(_logger, limit);
                        }

                        yield return new LimitStatus(rate.State, rate.ResetsAt);
                        break;
                    case ResultLine result:
                        resultSeen = true;
                        if (small is not null)
                        {
                            small.Models = result.Models;
                        }

                        yield return new UsageReported(result.Usage);
                        ProviderEvent end = result.WasDeclined && small is { EndsWhenDeclined: true } ? Declined : ResultMapping.Map(result, cliError, limitResetsAt);
                        if (end is TurnCompleted && request.OutputSchema is not null && result.StructuredOutput is string returned)
                        {
                            // Core judges it (feature 0008, section 1); the adapter only passes it on.
                            yield return new OutputReturned(returned);
                        }

                        if (end is TurnCompleted)
                        {
                            // X2b-I4: the turn-end kill (section 7.2) of a completed turn is not a failure's.
                            killReason = "completed";
                        }

                        if (end is TurnFailed failed)
                        {
                            TurnFailedWith(_logger, failed.Kind, failed.Code, result.ApiErrorStatus ?? 0, exitCode: -1);
                        }

                        TurnEnded(
                            _logger, end is TurnCompleted ? "completed" : "failed", result.Usage.InputTokens, result.Usage.OutputTokens, result.Usage.CacheReadTokens,
                            result.Usage.CacheWriteTokens, (long)result.Usage.Duration.TotalMilliseconds, (long)result.Usage.ProviderDuration.TotalMilliseconds, characters);
                        yield return end;
                        yield break;
                    default:
                        break;
                }

                if (verified)
                {
                    // Idle restarts from this line when no call is open; otherwise the oldest open call's ceiling holds.
                    deadline = open.Count == 0 ? Deadline.In(_time, request.Timeouts.Idle) : open[0].OpenedAt + Deadline.Ticks(_time, request.Timeouts.ToolCeiling);
                }
            }

            int exitCode = -1;
            if (failure.Kind == RunErrorKind.ProcessExited)
            {
                (bool exited, exitCode) = await WithinAsync(process.WaitForExitAsync(CancellationToken.None), Deadline.In(_time, _options.ExitWait), cancellationToken).ConfigureAwait(false);
                exitCode = exited ? exitCode : -1;
            }

            TurnFailedWith(_logger, failure.Kind, failure.Code, apiErrorStatus: 0, exitCode);
            yield return failure;
        }
        finally
        {
            // A breached process was killed already: it is not asked to interrupt, and the stop does not rename it.
            bool interrupt = cancellationToken.IsCancellationRequested && !resultSeen && !breached;
            if (interrupt)
            {
                killReason = "stopped";
            }

            // Section 7.2: what the CLI started is noted before it is reaped, so a re-parented one is found after.
            tree?.Remember();
            if (await StopAsync(process, read, resultSeen, interrupt, killReason, spawnedAt, new OpenCalls(open, FolderPolicy.For(request), tool), tree, small).ConfigureAwait(false))
            {
                breached = true;
                stop.Breached = true;
            }

            await EndTreeAsync(request, host, tree, killReason).ConfigureAwait(false);
            bridge?.Dispose();
            await AfterStopAsync(process, errors).ConfigureAwait(false);

            // Z-1: once the CLI has gone, what it left in the project.
            TidyLeftovers(request, leftovers);
            if (breached)
            {
                ForgetBreachedSession(request);
            }
        }
    }

    /// <summary>
    /// Z-1, before a project turn's spawn: a turn cut short is tidied first from its pending record, then what is absent now
    /// is recorded and written as the new pending record. Null for the Scratchpad, whose folder is Saffron's.
    /// </summary>
    private LeftoverRecord? RecordLeftovers(TurnRequest request)
    {
        if (request.Folder == FolderKind.Scratchpad)
        {
            return null;
        }

        string pending = Path.Combine(request.ProviderStateDirectory, PendingLeftoversFile);
        try
        {
            PrivateFiles.CreateDirectory(request.ProviderStateDirectory);
            if (CliLeftovers.ReadPending(pending) is LeftoverRecord earlier)
            {
                // Review G: only what changed as that turn started; its end is not known.
                TidyResult tidied = CliLeftovers.TidyLate(earlier, path => _files.Lookup(path).Identity?.ChangedUnixMs);
                LeftoversTidied(_logger, tidied.Removed, tidied.Exclude);
            }

            LeftoverRecord snapshot = CliLeftovers.Record(FolderPolicy.For(request)) with { StartedAtUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds() };
            CliLeftovers.WritePending(pending, snapshot);
            return snapshot;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Without a pending record a turn cut short is not tidied later; this turn's own tidy-up still runs.
            LeftoversTidied(_logger, -1, ExcludeOutcome.Unchanged);
            return CliLeftovers.Record(FolderPolicy.For(request));
        }
    }

    /// <summary>Z-1, after the turn: the tidy-up, logged with its count and the exclude outcome; then the pending record goes.</summary>
    private void TidyLeftovers(TurnRequest request, LeftoverRecord? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        TidyResult tidied = CliLeftovers.Tidy(snapshot);
        LeftoversTidied(_logger, tidied.Removed, tidied.Exclude);
        try
        {
            File.Delete(Path.Combine(request.ProviderStateDirectory, PendingLeftoversFile));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Tidied again before the thread's next turn: removing only what is still empty and listed is safe to repeat.
        }
    }

    /// <summary>Set by the turn when its stop found a breach; read once the turn's enumerator has ended.</summary>
    private sealed class StopOutcome
    {
        public bool Breached { get; set; }
    }

    /// <summary>
    /// Infosec F2: after a breach, the thread's CLI folders (the state folder with the transcript, and its folder
    /// under the temp root) are deleted, so no later message or Retry can resume a transcript holding what the policy
    /// should have kept out. A folder that cannot be deleted is logged by count; the handle is already forgotten.
    /// </summary>
    private void ForgetBreachedSession(TurnRequest request)
    {
        string state = Path.TrimEndingDirectorySeparator(request.ProviderStateDirectory);
        try
        {
            int removed = SessionFiles.Delete(new SessionDataRef(null, request.WorkingDirectory, state, Path.GetFileName(state), WorkingDirectoryShared: request.Folder == FolderKind.Checkout), _tempRoots, _cacheRoots);
            SessionDataDeleted(_logger, removed);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SessionDataDeleted(_logger, -1);
        }
    }

    /// <summary>
    /// D-12: standard error ends when every process holding the pipe has gone. The CLI starts children (V-11:
    /// <c>socat</c>, <c>sh → bash → npm</c>, and its own binary for a Grep); the tree kill finds those, but one that
    /// was re-parented would keep the pipe open and hang the turn. So the wait is bounded; what is left is not
    /// waited for. The process group (Unix) and job object (Windows) that would find such a stray are owed by 2b.
    /// </summary>
    private async Task AfterStopAsync(IChildProcess process, Task<int> errors)
    {
        (bool drained, _) = await WithinAsync(errors, Deadline.In(_time, _options.ErrorDrainWait), CancellationToken.None).ConfigureAwait(false);
        if (!drained)
        {
            StandardErrorHeldOpen(_logger);
        }

        await process.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the pinned target, never a name found on PATH (R-020), re-checked immediately before the start
    /// (section 2.3). A changed or refused program ends the turn RuntimeNotTrusted with no process started.
    /// </summary>
    private (IChildProcess? Process, BridgeRun? Bridge, TurnFailed? Refused) Launch(TurnRequest request, RuntimePin pin, SecretFound credential, ITurnHost host, PermissionTool? tool, SmallCall? small)
    {
        static (IChildProcess?, BridgeRun?, TurnFailed?) Refuse(RunErrorKind kind, string code) => (null, null, new TurnFailed(kind, Retryable: false, RetryAfter: null, code));

        PrivateFiles.CreateDirectory(request.ProviderStateDirectory);
        if (CheckRuntime(pin) is string refusal)
        {
            return Refuse(RunErrorKind.RuntimeNotTrusted, refusal);
        }

        // Infosec F11: managed settings can add hooks init does not report, and can appear after the preflight.
        if (ManagedSettingsPresent())
        {
            return Refuse(RunErrorKind.RuntimeManaged, ManagedSettings);
        }

        if (request.Folder == FolderKind.Scratchpad)
        {
            // Infosec F1: a placeholder that is not as the CLI makes it may be read by the runtime on start.
            if (!FolderPlaceholders.AreAsTheCliMakesThem(request.WorkingDirectory, _files))
            {
                return Refuse(RunErrorKind.FolderUnsafe, FolderPlaceholderUnsafe);
            }
        }
        else if (WorkspaceChecks.Check(FolderPolicy.For(request), _files, _options.ReadWorktreeLink) is WorkspaceRefusal workspace)
        {
            // Feature 0004, section 5.6: in a project those names are the project's own; the folder itself is checked instead.
            WorkspaceCheckFailed(_logger, workspace.Code);
            return Refuse(workspace.Kind, workspace.Code);
        }

        BridgeRun? run = null;
        BridgeLaunch? launch = null;
        if (tool is not null)
        {
            // Section 3.5, steps 2 and 3: the bridge file is the one the build recorded, then the run is opened.
            if (BridgeRefusal() is string bridgeRefusal)
            {
                return Refuse(RunErrorKind.RuntimeNotTrusted, bridgeRefusal);
            }

            try
            {
                run = host.OpenBridge(request.RunId, tool);
            }
            catch (Exception failure) when (failure is InvalidOperationException or NotSupportedException)
            {
                return Refuse(RunErrorKind.RuntimeNotTrusted, BridgeUnavailable);
            }

            // X2b-I2: a hub that cannot listen (X2b-A3) hands out a run no bridge can claim. Nothing is started for it: the
            // CLI's bridge would find no hub and kill the CLI, and the turn would read as a retryable exit. The hub logged
            // its own code (1058).
            if (run.Claimed is { IsFaulted: true, Exception.InnerException: BridgeUnavailableException })
            {
                run.Dispose();
                return Refuse(RunErrorKind.RuntimeNotTrusted, BridgeUnavailable);
            }

            launch = new BridgeLaunch(_options.Bridge!.ExecutablePath, run.Endpoint, run.FormatCapability(), PathsFor(FolderPolicy.For(request)));
        }

        try
        {
            return (_launcher.Start(SpawnContract.Turn(
                pin, request, _options.PassThroughEnvironment, credential.Value.Reveal(), launch, _options.DataDirectory ?? throw new InvalidOperationException("Checked at the turn's start."),
                persistSession: small is null, small?.SystemPrompt)), run, null);
        }
        catch (Win32Exception failure) when (failure.NativeErrorCode is E2Big or ErrorFilenameExcedRange)
        {
            run?.Dispose();
            return Refuse(RunErrorKind.RuntimeIncompatible, ArgumentsTooLong);
        }
        catch (Win32Exception)
        {
            run?.Dispose();
            return Refuse(RunErrorKind.RuntimeMissing, RuntimeMissing);
        }
        catch (PlatformNotSupportedException)
        {
            run?.Dispose();
            return Refuse(RunErrorKind.RuntimeIncompatible, ProcessIsolationUnsupported);
        }
    }

    /// <summary>
    /// Null when the bridge can be used: it is configured, processes can be inspected, the data folder is known, and the
    /// file at the bridge's path is the one the build recorded (section 2.2, pin 1). Otherwise the refusal code.
    /// </summary>
    private string? BridgeRefusal()
    {
        if (_options.Bridge is not BridgeOptions bridge || _options.Processes is not { IsSupported: true } || _options.DataDirectory is null)
        {
            return BridgeUnavailable;
        }

        long started = Stopwatch.GetTimestamp();
        bool same = string.Equals(_options.HashFile(bridge.ExecutablePath), bridge.Sha256, StringComparison.OrdinalIgnoreCase);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        BridgeFileChecked(_logger, same ? "ok" : BridgeChanged, milliseconds);
        return same ? null : BridgeChanged;
    }

    /// <summary>The policy's paths (section 3.3): the data folder, the user's own CLI folder, the thread's folder, its kind and its write-protected folders.</summary>
    private PolicyPaths PathsFor(FolderPolicy folder)
    {
        string home = _options.PassThroughEnvironment.GetValueOrDefault(SpawnContract.HomeVariable) is { Length: > 0 } set ? set : "~";
        return new PolicyPaths(_options.DataDirectory!, home == "~" ? "~/.claude" : SpawnContract.LoginDirectory(home), folder.WorkingDirectory, folder.Kind, folder.WriteProtected, folder.ReadOnlyFolders);
    }

    /// <summary>
    /// Section 3.5, steps 5 to 7: the tree is recorded with Core (flushed) before anything is sent; the hub is told the
    /// bridge's parent; and the image the kernel is running is hashed against the pin (R-024), so a binary swapped between
    /// the check and the start is caught before it is given the message.
    /// </summary>
    private async Task<(ProcessTree? Tree, TurnFailed? Refused)> IsolateAsync(TurnRequest request, RuntimePin pin, ITurnHost host, IChildProcess process, BridgeRun bridge, CancellationToken cancellationToken)
    {
        IProcessInspector processes = _options.Processes!;
        if (processes.Read(process.Id) is not ProcessFacts facts)
        {
            return (null, new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, ProcessUnreadable));
        }

        ProcessTree tree = new(processes, process.Id, facts.UserId, facts.StartTicks);
        await host.NoteProcessAsync(new ProcessMark(request.RunId, process.Id, process.Id, facts.StartTicks, processes.BootId ?? string.Empty), cancellationToken).ConfigureAwait(false);
        bridge.ExpectParent(process.Id);
        return RunningImageMatches(pin, process.Id) ? (tree, null) : (tree, new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, RuntimeChanged));
    }

    /// <summary>The SHA-256 of the running image equals the pin's (R-024). An image that cannot be read does not.</summary>
    private bool RunningImageMatches(RuntimePin pin, int pid)
    {
        long started = Stopwatch.GetTimestamp();
        string? digest = null;
        long bytes = 0;
        try
        {
            using Stream? image = _options.Processes!.OpenImage(pid);
            if (image is not null)
            {
                digest = FileDigest.Of(image);
                bytes = image.CanSeek ? image.Length : 0;
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            digest = null;
        }

        bool same = digest is not null && pin.Sha256 is not null && string.Equals(digest, pin.Sha256, StringComparison.OrdinalIgnoreCase);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        RunningImageHashed(_logger, same ? "ok" : RuntimeChanged, milliseconds, bytes / (1024 * 1024));
        return same;
    }

    /// <summary>Whether a verified bridge claimed the run by <paramref name="deadline"/> (section 3.4).</summary>
    private async Task<bool> ClaimedWithinAsync(BridgeRun bridge, long deadline, CancellationToken cancellationToken)
    {
        if (bridge.Claimed.IsCompletedSuccessfully)
        {
            return true;
        }

        (bool claimed, _) = await WithinAsync(bridge.Claimed.ContinueWith(static claim => claim.IsCompletedSuccessfully, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default), deadline, cancellationToken).ConfigureAwait(false);
        return claimed && bridge.Claimed.IsCompletedSuccessfully;
    }

    /// <summary>Kills the CLI and, for a turn with tools, its group and every session a descendant leads (section 7.2).</summary>
    private static void Kill(IChildProcess process, ProcessTree? tree)
    {
        tree?.Kill();
        process.KillTree();
    }

    /// <summary>
    /// Every turn's end, completed included (section 7.2): once the CLI has exited its group is killed too, and whatever
    /// is left of its tree; then Core forgets the record.
    /// </summary>
    private async Task EndTreeAsync(TurnRequest request, ITurnHost host, ProcessTree? tree, string reason)
    {
        if (tree is null)
        {
            return;
        }

        int survivors = tree.Sweep();
        GroupKilled(_logger, reason, survivors);
        try
        {
            await host.ForgetProcessAsync(request.RunId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or InvalidOperationException or Core.Storage.StoreWriteException)
        {
            // The record stays; the next start's sweep finds an empty session and removes it.
        }
    }

    /// <summary>How many of <c>init</c>'s plugins are named in the log; the total is always logged.</summary>
    private const int MostLoggedPlugins = 20;

    /// <summary>The longest text of the CLI's own that the init line logs (a plugin's name, the version, the permission mode), in UTF-16 units.</summary>
    private const int MostLoggedCharacters = 60;

    /// <summary>
    /// The names only, never a path or a source. A plugin's author chose its name (infosec L-1 of issue #38), so it is made safe and
    /// cut as a path is, and a comma in it is drawn as a hidden character is, so that one name never reads as two.
    /// The version and the permission mode are the CLI's own text too, and are made safe the same way.
    /// </summary>
    private void LogInit(InitLine init, string? mismatch)
    {
        string plugins = init.Plugins is null
            ? "unreadable"
            : string.Join(',', init.Plugins.Take(MostLoggedPlugins).Select(plugin => ShownPaths.Of(plugin.Name, MostLoggedCharacters).Replace(',', '\uFFFD')));
        string version = ShownPaths.Of(init.Version ?? string.Empty, MostLoggedCharacters);
        string permissionMode = ShownPaths.Of(init.PermissionMode ?? "missing", MostLoggedCharacters);
        InitChecked(
            _logger, mismatch ?? "ok", version, init.McpServers?.Count ?? -1, init.Tools?.Count ?? -1, init.Skills ?? -1, init.SlashCommands ?? -1,
            init.Plugins?.Count ?? -1, plugins, init.SandboxEnabled ?? false, permissionMode);
    }

    /// <summary>
    /// Feature 0039, AC-5: a connection's tool the CLI left out of <c>init</c> (its schema was not one it takes) is no tool of this turn, here
    /// and in Core's table. The log has how many.
    /// </summary>
    private async Task DropMissingAsync(InitLine init, HashSet<string> connections, ITurnHost host, CancellationToken cancellationToken)
    {
        string[] missing = [.. connections.Where(name => !init.Tools!.Contains(name, StringComparer.Ordinal))];
        if (missing.Length > 0)
        {
            connections.ExceptWith(missing);
            ConnectionToolsDropped(_logger, missing.Length);
            await host.DropConnectionToolsAsync([.. missing.Select(name => name[SpawnContract.BridgeToolPrefix.Length..])], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Every way a turn ends, ends here (section 4.5). After a result: close standard input and give the CLI
    /// five seconds to exit. When the turn is being stopped: ask it to interrupt, wait two seconds for its
    /// result, then the same. A process that broke the contract or stopped answering is not asked anything.
    /// Whatever is still alive at the end is killed with its tree.
    /// </summary>
    /// <returns>True when a line read while the CLI answered the interrupt showed a call that ran outside the policy.</returns>
    private async Task<bool> StopAsync(IChildProcess process, Task<string?>? read, bool resultSeen, bool interrupt, string killReason, long spawnedAt, OpenCalls? calls = null, ProcessTree? tree = null, SmallCall? small = null)
    {
        // Each wait's end is fixed before the act it follows, so the wait is measured from the act.
        bool graceful = resultSeen;
        bool breach = false;
        if (interrupt && !process.HasExited)
        {
            long interruptEnds = Deadline.In(_time, _options.InterruptWait);
            try
            {
                await process.WriteLineAsync(SpawnContract.InterruptLine("saffron-stop"), CancellationToken.None).ConfigureAwait(false);
                (graceful, breach) = await ResultWithinAsync(process, read, interruptEnds, calls, small).ConfigureAwait(false);
                if (breach)
                {
                    // A call ran outside the policy: killed at once, not left to exit.
                    graceful = false;
                    killReason = PolicyBreachReason;
                    Kill(process, tree);
                    TreeKilled(_logger, killReason);
                }
            }
            catch (IOException)
            {
                // Its standard input has gone: there is nobody to ask.
            }
        }

        long exitEnds = Deadline.In(_time, _options.ExitWait);
        process.CloseInput();
        int exitCode = -1;
        bool exited = process.HasExited;
        if (graceful || exited || interrupt)
        {
            (exited, exitCode) = await WithinAsync(process.WaitForExitAsync(CancellationToken.None), exitEnds, CancellationToken.None).ConfigureAwait(false);
        }

        if (!exited)
        {
            long killEnds = Deadline.In(_time, _options.KillWait);
            Kill(process, tree);
            TreeKilled(_logger, killReason);
            (exited, exitCode) = await WithinAsync(process.WaitForExitAsync(CancellationToken.None), killEnds, CancellationToken.None).ConfigureAwait(false);
        }

        long alive = (long)Stopwatch.GetElapsedTime(spawnedAt).TotalMilliseconds;
        ProcessExited(_logger, exited ? exitCode : -1, alive);
        return breach;
    }

    /// <summary>
    /// Reads on until the CLI's result for the interrupted turn, the end of its output, or the deadline. A tool
    /// result read on the way goes through the tripwire (the review): a breach ends the wait at once.
    /// </summary>
    private async Task<(bool Graceful, bool Breach)> ResultWithinAsync(IChildProcess process, Task<string?>? read, long deadline, OpenCalls? calls, SmallCall? small)
    {
        while (true)
        {
            read ??= process.ReadLineAsync(CancellationToken.None).AsTask();
            (bool arrived, string? line) = await WithinAsync(read, deadline, CancellationToken.None).ConfigureAwait(false);
            if (!arrived)
            {
                return (false, false);
            }

            if (line is null)
            {
                return (true, false);
            }

            StreamLine parsed = StreamLineParser.Parse(line);
            small?.Note(parsed, line);
            switch (parsed)
            {
                case ResultLine:
                    return (true, false);
                case ToolResultLine results when calls is not null && BreachIn(results, calls):
                    return (false, true);
                default:
                    // An unreadable line is passed over too. The turn is already ending, and a line may be cut short by the stop
                    // itself, so counting each as a breach would delete the session of an ordinary stop. What that misses is a
                    // result in a line of a shape no tested CLI writes (a key given twice, an id that is not text); one whose text
                    // alone holds half a surrogate pair is read, and checked above. In a running turn such a line ends the turn.
                    break;
            }

            read = null;
        }
    }

    /// <summary>
    /// What a result shows about where its call went: a listing by its paths; a Grep whose input Saffron narrowed (ADR 0081) also by the
    /// files its matching lines are of, one in a git folder saying the CLI did not take the change.
    /// </summary>
    private static ToolVerdict ResultVerdict(OpenCall call, ToolResultBlock block, FolderPolicy folder)
    {
        if (block.IsError)
        {
            return ToolVerdict.Allowed;
        }

        if (call.ListsPaths)
        {
            return FolderToolPolicy.ListingVerdict(block.Text, folder, call.Name);
        }

        return call.NarrowedInput is not null && FolderToolPolicy.PrintsGitFile(block.Text, call.NarrowedInput, folder) ? ToolVerdict.Repository : ToolVerdict.Allowed;
    }

    /// <summary>A result in <paramref name="results"/> for an open call that ran outside the policy; logged as a breach.</summary>
    private bool BreachIn(ToolResultLine results, OpenCalls calls)
    {
        foreach (ToolResultBlock block in results.Results)
        {
            if (calls.Open.Find(call => call.Id == block.ToolUseId) is not OpenCall call)
            {
                continue;
            }

            ToolVerdict listed = ResultVerdict(call, block, calls.Folder);
            bool listedOutside = listed != ToolVerdict.Allowed;

            // Feature 0003, section 4.5: a success the hub never allowed ran without asking, here as anywhere.
            bool unasked = calls.Tool is PermissionTool tool && !block.IsError && tool.TakeAnswer(call.Id) != true;
            if (FolderToolPolicy.IsBreach(call.Verdict, block.IsError) || listedOutside || unasked)
            {
                PolicyBreach(_logger, call.LoggedName, listedOutside ? listed.ToString() : call.Verdict != ToolVerdict.Allowed ? call.Verdict.ToString() : Undecided);
                return true;
            }
        }

        return false;
    }

    /// <summary>Standard error is counted, never kept: only a leading tag such as <c>[claude-code:unrecognized_model]</c> is logged (section 4.6).</summary>
    private async Task<int> DrainErrorsAsync(IChildProcess process)
    {
        int lines = 0;
        try
        {
            while (await process.ReadErrorLineAsync(CancellationToken.None).ConfigureAwait(false) is string line)
            {
                string tag = string.Empty;
                if (line.StartsWith(ErrorTagPrefix, StringComparison.Ordinal) && line.IndexOf(']', StringComparison.Ordinal) is int close and > 0)
                {
                    string candidate = line[ErrorTagPrefix.Length..close];
                    tag = candidate.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ? candidate : string.Empty;
                }

                int bytes = Encoding.UTF8.GetByteCount(line);
                lines++;
                StandardError(_logger, bytes, tag);
            }
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The pipe went with the process.
        }

        return lines;
    }

    /// <summary>
    /// The next line if it arrives before the reading's deadline (none at <see cref="TurnClock.Never"/>), or woken early
    /// when its change signal or the bridge's loss completes first, so the caller can compute its deadline again. Throws
    /// when cancelled.
    /// </summary>
    private async Task<(bool Arrived, bool Woken, string? Line)> LineWithinAsync(Task<string?> read, TurnClock.Reading reading, CancellationToken cancellationToken)
    {
        if (reading.Lost is { IsCompleted: true })
        {
            // Infosec of 360bd11: a CLI that writes without pause after the bridge went never leaves a read pending.
            return (false, true, null);
        }

        if (!read.IsCompleted)
        {
            using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task timer = reading.Deadline == TurnClock.Never ? Task.Delay(Timeout.Infinite, waiting.Token) : Deadline.WaitAsync(_time, reading.Deadline, waiting.Token);
            Task first = reading is { Changed: Task changed, Lost: Task lost }
                ? await Task.WhenAny(read, timer, changed, lost).ConfigureAwait(false)
                : await Task.WhenAny(read, timer).ConfigureAwait(false);
            await waiting.CancelAsync().ConfigureAwait(false);
            if (first != read)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return reading.Stale ? (false, true, null) : (false, false, null);
            }
        }

        return (true, false, await read.ConfigureAwait(false));
    }

    /// <summary>The task's result if it completes before the deadline on the adapter's clock. Throws when cancelled.</summary>
    private async Task<(bool Completed, T Result)> WithinAsync<T>(Task<T> task, long deadline, CancellationToken cancellationToken)
    {
        if (!task.IsCompleted)
        {
            using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task timer = Deadline.WaitAsync(_time, deadline, waiting.Token);
            Task first = await Task.WhenAny(task, timer).ConfigureAwait(false);
            if (first != task)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return (false, default!);
            }

            await waiting.CancelAsync().ConfigureAwait(false);
        }

        return (true, await task.ConfigureAwait(false));
    }

    [LoggerMessage(EventId = 4000, Level = LogLevel.Information, Message = "CLI turn starting: resumed session {Resumed}, model {ModelAlias}, {PassThroughCount} pass-through variables present")]
    private static partial void TurnStarting(ILogger logger, bool resumed, string modelAlias, int passThroughCount);

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "CLI process started")]
    private static partial void ProcessStarted(ILogger logger);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "CLI process exited with code {ExitCode} after {AliveMilliseconds} ms")]
    private static partial void ProcessExited(ILogger logger, int exitCode, long aliveMilliseconds);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "CLI init check: {Outcome}; version {CliVersion}; mcp_servers {McpServers}, tools {Tools}, skills {Skills}, slash_commands {SlashCommands}; plugins {PluginCount}: {Plugins}; sandbox_enabled {SandboxEnabled}; permission mode {PermissionMode}")]
    private static partial void InitChecked(ILogger logger, string outcome, string cliVersion, int mcpServers, int tools, int skills, int slashCommands, int pluginCount, string plugins, bool sandboxEnabled, string permissionMode);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Information, Message = "First text delta {SinceSpawnMilliseconds} ms after spawn")]
    private static partial void FirstTextDelta(ILogger logger, long sinceSpawnMilliseconds);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Information, Message = "CLI turn ended: {Outcome}; tokens in {InputTokens}, out {OutputTokens}, cache read {CacheReadTokens}, cache write {CacheWriteTokens}; {DurationMilliseconds} ms, provider {ProviderDurationMilliseconds} ms; {Characters} characters of text")]
    private static partial void TurnEnded(ILogger logger, string outcome, long inputTokens, long outputTokens, long cacheReadTokens, long cacheWriteTokens, long durationMilliseconds, long providerDurationMilliseconds, int characters);

    [LoggerMessage(EventId = 4006, Level = LogLevel.Warning, Message = "CLI turn failed: {Kind}, code {Code}, api_error_status {ApiErrorStatus}, exit code {ExitCode}")]
    private static partial void TurnFailedWith(ILogger logger, RunErrorKind kind, string code, int apiErrorStatus, int exitCode);

    [LoggerMessage(EventId = 4007, Level = LogLevel.Information, Message = "Limit state changed: {State}")]
    private static partial void LimitChanged(ILogger logger, LimitState state);

    [LoggerMessage(EventId = 4008, Level = LogLevel.Warning, Message = "CLI process tree killed: {Reason}")]
    private static partial void TreeKilled(ILogger logger, string reason);

    [LoggerMessage(EventId = 4009, Level = LogLevel.Information, Message = "CLI standard error: {Bytes} bytes, tag {Tag}")]
    private static partial void StandardError(ILogger logger, int bytes, string tag);

    [LoggerMessage(EventId = 4010, Level = LogLevel.Information, Message = "CLI session data deleted: {Folders} folders")]
    private static partial void SessionDataDeleted(ILogger logger, int folders);

    // Feature 0002, section 7. Never a tool's input, target, output, a path or a pattern: names, kinds and counts only.
    [LoggerMessage(EventId = 4011, Level = LogLevel.Information, Message = "Tool call: {Tool}, effect {Effect}, verdict {Verdict}, {InputCharacters} input characters")]
    private static partial void ToolCallSeen(ILogger logger, string tool, ToolEffect effect, ToolVerdict verdict, int inputCharacters);

    [LoggerMessage(EventId = 4012, Level = LogLevel.Information, Message = "Tool result: {Tool}, {Outcome}, {OutputCharacters} output characters, {OmittedBlocks} blocks omitted, open {OpenMilliseconds} ms")]
    private static partial void ToolResultSeen(ILogger logger, string tool, ToolOutcome outcome, int outputCharacters, int omittedBlocks, long openMilliseconds);

    [LoggerMessage(EventId = 4013, Level = LogLevel.Warning, Message = "Tool policy breach: {Tool} succeeded with verdict {Verdict}; the turn is stopped")]
    private static partial void PolicyBreach(ILogger logger, string tool, string verdict);

    // Feature 0003, section 10. Never a path, a digest, a capability or a pid but the CLI's (and not that either).
    [LoggerMessage(EventId = 4018, Level = LogLevel.Information, Message = "Bridge file check: {Outcome}, {Milliseconds} ms")]
    private static partial void BridgeFileChecked(ILogger logger, string outcome, long milliseconds);

    [LoggerMessage(EventId = 4019, Level = LogLevel.Information, Message = "Running image hashed: {Outcome}, {Milliseconds} ms, {Megabytes} MB")]
    private static partial void RunningImageHashed(ILogger logger, string outcome, long milliseconds, long megabytes);

    [LoggerMessage(EventId = 4021, Level = LogLevel.Information, Message = "Process group killed: {Reason}, {Survivors} survivors killed by pid")]
    private static partial void GroupKilled(ILogger logger, string reason, int survivors);

    [LoggerMessage(EventId = 4022, Level = LogLevel.Warning, Message = "Unexpected control request from the CLI: {Subtype}; the turn is stopped")]
    private static partial void UnexpectedControlRequest(ILogger logger, string subtype);

    // Feature 0004, section 10: counts and codes only, never a path or a name.
    [LoggerMessage(EventId = 4024, Level = LogLevel.Information, Message = "CLI leftovers tidied: {Count} entries removed, info/exclude {Outcome}")]
    private static partial void LeftoversTidied(ILogger logger, int count, ExcludeOutcome outcome);

    [LoggerMessage(EventId = 4027, Level = LogLevel.Information, Message = "Connection tools the CLI did not take: {Dropped}")]
    private static partial void ConnectionToolsDropped(ILogger logger, int dropped);

    [LoggerMessage(EventId = 4025, Level = LogLevel.Warning, Message = "Workspace check before spawn failed: {Code}")]
    private static partial void WorkspaceCheckFailed(ILogger logger, string code);

    /// <summary>The exception's type alone: its message can hold a path or what was asked.</summary>
    [LoggerMessage(EventId = 4028, Level = LogLevel.Warning, Message = "A title or approval call failed in a way nobody foresaw: {Exception}")]
    private static partial void SmallCallFailed(ILogger logger, string exception);

    [LoggerMessage(EventId = 4016, Level = LogLevel.Warning, Message = "Tool ceiling reached with {OpenCalls} calls open")]
    private static partial void ToolCeilingReached(ILogger logger, int openCalls);

    [LoggerMessage(EventId = 4017, Level = LogLevel.Warning, Message = "CLI standard error still held open after the process ended; not waited for")]
    private static partial void StandardErrorHeldOpen(ILogger logger);

    /// <summary>A tool call the CLI started and has not answered. <paramref name="OpenedAt"/> is a timestamp on the adapter's clock.</summary>
    /// <param name="ListsPaths">Its result is a list of paths, checked against the folder (infosec F4).</param>
    /// <summary>The calls still open when a turn is being stopped, and the folder they were checked against.</summary>
    /// <param name="Tool">The turn's permission tool, whose answers the tripwire checks; null for a text-only turn.</param>
    private sealed record OpenCalls(List<OpenCall> Open, FolderPolicy Folder, PermissionTool? Tool = null);

    /// <param name="Name">The tool's name as the runtime gave it; compared, never logged.</param>
    /// <param name="LoggedName">The tool's name as the log may carry it (infosec F6).</param>
    /// <param name="NarrowedInput">The input it was answered with, when Saffron changed it; never logged.</param>
    private sealed record OpenCall(string Id, string Name, string LoggedName, ToolVerdict Verdict, bool ListsPaths, string? NarrowedInput, long OpenedAt);
}
