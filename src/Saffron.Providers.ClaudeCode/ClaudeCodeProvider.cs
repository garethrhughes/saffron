using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Timing;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Providers.ClaudeCode.Tools;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// Drives the user's installed Claude Code CLI, one process per turn, resumed by session (ADR 0006; feature
/// brief 0001, section 4). This project is the only place a CLI flag, a CLI environment variable or a model
/// alias appears. A failure is a <see cref="TurnFailed"/> event; cancelling stops the process tree before the
/// stream ends. Slice 2a (feature 0002): a turn starts only the pinned program, after re-checking it, with the
/// five file tools and the fixed policy; every tool call is checked again by <see cref="ScratchpadToolPolicy"/>.
/// </summary>
public sealed partial class ClaudeCodeProvider : IProvider
{
    public const string RuntimeName = "Claude Code";

    /// <summary>The name the Providers card gives the program (workstream B added the member with the provider's name as its default).</summary>
    string IProvider.RuntimeName => RuntimeName;

    /// <summary>The CLI versions the parser and the init check were written against (risk R-002). Outside it the Providers card says so.</summary>
    public static IReadOnlyList<string> TestedVersions { get; } = ["2.1.332"];

    private const string ErrorTagPrefix = "[claude-code:";
    private const string FolderPlaceholderUnsafe = "folder_placeholder_unsafe";
    private const string PolicyBreachReason = "policy_breach";
    private const string ManagedSettings = "managed_settings";

    private readonly ClaudeCodeOptions _options;
    private readonly IProcessLauncher _launcher;
    private readonly IFileIdentityReader _files;
    private readonly TimeProvider _time;
    private readonly ILogger<ClaudeCodeProvider> _logger;
    private readonly IReadOnlyList<string> _tempRoots;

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
    }

    public ProviderId Id { get; } = new("claude");

    public string DisplayName => "Anthropic";

    public ProviderCapabilities Capabilities { get; } = new(
        ExecutesTools: true, StructuredOutput: true, Resume: true, StreamsToolOutput: false, ReportsExitCodes: false, StreamsThinkingText: false);

    public ICredentialScheme Credentials { get; } = new ClaudeCredentialScheme();

    public Task<IReadOnlyList<ModelInfo>> ModelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ModelInfo>>([new ModelInfo("sonnet", IsDefault: true), new ModelInfo("opus", IsDefault: false), new ModelInfo("haiku", IsDefault: false)]);

    public IReadOnlyCollection<string> KnownToolNames => SpawnContract.KnownTools;

    public int RuntimeContractVersion => SpawnContract.Version;

    public bool IsTestedVersion(string version) => TestedVersions.Contains(version);

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (!SpawnContract.IsSupportedToolSet(request.GrantedTools))
        {
            // Slice 2a: no tools, or exactly the five file tools (feature 0002, section 3.2; AC-9). Refused before
            // anything is started.
            throw new NotSupportedException("This adapter runs with no tools or with the five file tools in this slice.");
        }

        StopOutcome stop = new();
        return ReportingBreachAsync(RunTurnAsync(request, host, stop, cancellationToken), stop, cancellationToken);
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
                int removed = SessionFiles.Delete(data, _tempRoots);
                SessionDataDeleted(_logger, removed);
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

    private async IAsyncEnumerable<ProviderEvent> RunTurnAsync(TurnRequest request, ITurnHost host, StopOutcome stop, [EnumeratorCancellation] CancellationToken cancellationToken)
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

        (IChildProcess? process, TurnFailed? refused) = Launch(request, pin, found);
        if (process is null)
        {
            TurnFailedWith(_logger, refused!.Kind, refused.Code, apiErrorStatus: 0, exitCode: -1);
            yield return refused;
            yield break;
        }

        ProcessStarted(_logger);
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
        try
        {
            // The connect time runs from the spawn, not from when the message was written.
            long deadline = Deadline.In(_time, request.Timeouts.Connect);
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
                (bool arrived, string? line) = await WithinAsync(read, deadline, cancellationToken).ConfigureAwait(false);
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

                switch (StreamLineParser.Parse(line))
                {
                    case InitLine init:
                        string? mismatch = InitVerifier.FirstMismatch(init, request.WorkingDirectory, expectedSession, request.GrantedTools);
                        LogInit(init, mismatch);
                        if (mismatch is not null)
                        {
                            failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, InitVerifier.CodePrefix + mismatch);
                        }
                        else if (!verified)
                        {
                            verified = true;
                            deadline = Deadline.In(_time, request.Timeouts.Idle);
                            yield return new SessionStarted(init.SessionId!, init.Version ?? string.Empty);
                        }

                        break;
                    case UnparseableLine:
                        failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, "stream_unparseable");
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
                            ToolVerdict verdict = ScratchpadToolPolicy.Verdict(use.Name, use.InputJson, request.WorkingDirectory, request.GrantedTools);
                            ToolEffect effect = ScratchpadToolPolicy.Effect(use.Name);
                            string loggedName = ToolNames.ForLog(use.Name, KnownToolNames);
                            open.Add(new OpenCall(use.Id, loggedName, verdict, ScratchpadToolPolicy.ListsPaths(use.Name, use.InputJson), _time.GetTimestamp()));
                            ToolCallSeen(_logger, loggedName, effect, verdict, use.InputJson.Length);
                            yield return new ToolCallStarted(use.Id, use.Name, effect, ScratchpadToolPolicy.Target(use.InputJson, request.WorkingDirectory), use.InputJson, verdict);
                        }

                        break;
                    case ToolResultLine results:
                        foreach (ToolResultBlock block in results.Results)
                        {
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
                            // Infosec F4: a listing that names a path outside the folder shows the search left it.
                            bool listedOutside = call.ListsPaths && !block.IsError && ScratchpadToolPolicy.ListsPathOutside(block.Text, request.WorkingDirectory);
                            if (ScratchpadToolPolicy.IsBreach(call.Verdict, block.IsError) || listedOutside)
                            {
                                // The call ran outside the policy (section 3.4). Killed at once, not asked to stop.
                                process.KillTree();
                                breached = true;
                                killReason = PolicyBreachReason;
                                TreeKilled(_logger, killReason);
                                PolicyBreach(_logger, call.LoggedName, listedOutside ? ToolVerdict.OutsideFolder : call.Verdict);
                                ToolResultSeen(_logger, call.LoggedName, ToolOutcome.Failed, 0, 0, openMilliseconds);

                                // Its output is not passed on: it is what the policy should have kept out.
                                yield return new ToolResult(call.Id, ToolOutcome.Failed, string.Empty, 0);

                                // Infosec F2: the CLI's transcript now holds it too. Core forgets the handle, so nothing
                                // resumes that transcript; the folders are deleted once the process has gone (finally).
                                yield return new SessionLost();
                                failure = new TurnFailed(RunErrorKind.RuntimeIncompatible, Retryable: false, RetryAfter: null, PolicyBreachReason);
                                break;
                            }

                            ToolOutcome outcome = ScratchpadToolPolicy.Outcome(call.Verdict, block.IsError, block.Decision);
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
                        yield return new UsageReported(result.Usage);
                        ProviderEvent end = ResultMapping.Map(result, cliError, limitResetsAt);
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

            if (await StopAsync(process, read, resultSeen, interrupt, killReason, spawnedAt, new OpenCalls(open, request.WorkingDirectory)).ConfigureAwait(false))
            {
                breached = true;
                stop.Breached = true;
            }

            await AfterStopAsync(process, errors).ConfigureAwait(false);
            if (breached)
            {
                ForgetBreachedSession(request);
            }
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
            int removed = SessionFiles.Delete(new SessionDataRef(null, request.WorkingDirectory, state, Path.GetFileName(state)), _tempRoots);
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
    private (IChildProcess? Process, TurnFailed? Refused) Launch(TurnRequest request, RuntimePin pin, SecretFound credential)
    {
        PrivateFiles.CreateDirectory(request.ProviderStateDirectory);
        if (CheckRuntime(pin) is string refusal)
        {
            return (null, new TurnFailed(RunErrorKind.RuntimeNotTrusted, Retryable: false, RetryAfter: null, refusal));
        }

        // Infosec F11: managed settings can add hooks init does not report, and can appear after the preflight.
        if (ManagedSettingsPresent())
        {
            return (null, new TurnFailed(RunErrorKind.RuntimeManaged, Retryable: false, RetryAfter: null, ManagedSettings));
        }

        // Infosec F1: a placeholder that is not as the CLI makes it may be read by the runtime on start.
        if (!FolderPlaceholders.AreAsTheCliMakesThem(request.WorkingDirectory, _files))
        {
            return (null, new TurnFailed(RunErrorKind.FolderUnsafe, Retryable: false, RetryAfter: null, FolderPlaceholderUnsafe));
        }

        try
        {
            return (_launcher.Start(SpawnContract.Turn(pin, request, _options.PassThroughEnvironment, credential.Value.Reveal())), null);
        }
        catch (Win32Exception)
        {
            return (null, new TurnFailed(RunErrorKind.RuntimeMissing, Retryable: false, RetryAfter: null, RuntimeMissing));
        }
    }

    private void LogInit(InitLine init, string? mismatch)
    {
        string plugins = init.Plugins is null ? "unreadable" : string.Join(',', init.Plugins);
        InitChecked(
            _logger, mismatch ?? "ok", init.Version ?? string.Empty, init.McpServers ?? -1, init.Tools?.Count ?? -1, init.Skills ?? -1, init.SlashCommands ?? -1,
            plugins, init.SandboxEnabled ?? false, init.PermissionMode ?? "missing");
    }

    /// <summary>
    /// Every way a turn ends, ends here (section 4.5). After a result: close standard input and give the CLI
    /// five seconds to exit. When the turn is being stopped: ask it to interrupt, wait two seconds for its
    /// result, then the same. A process that broke the contract or stopped answering is not asked anything.
    /// Whatever is still alive at the end is killed with its tree.
    /// </summary>
    /// <returns>True when a line read while the CLI answered the interrupt showed a call that ran outside the policy.</returns>
    private async Task<bool> StopAsync(IChildProcess process, Task<string?>? read, bool resultSeen, bool interrupt, string killReason, long spawnedAt, OpenCalls? calls = null)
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
                (graceful, breach) = await ResultWithinAsync(process, read, interruptEnds, calls).ConfigureAwait(false);
                if (breach)
                {
                    // A call ran outside the policy: killed at once, not left to exit.
                    graceful = false;
                    killReason = PolicyBreachReason;
                    process.KillTree();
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
            process.KillTree();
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
    private async Task<(bool Graceful, bool Breach)> ResultWithinAsync(IChildProcess process, Task<string?>? read, long deadline, OpenCalls? calls)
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

            switch (StreamLineParser.Parse(line))
            {
                case ResultLine:
                    return (true, false);
                case ToolResultLine results when calls is not null && BreachIn(results, calls):
                    return (false, true);
                default:
                    break;
            }

            read = null;
        }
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

            bool listedOutside = call.ListsPaths && !block.IsError && ScratchpadToolPolicy.ListsPathOutside(block.Text, calls.WorkingDirectory);
            if (ScratchpadToolPolicy.IsBreach(call.Verdict, block.IsError) || listedOutside)
            {
                PolicyBreach(_logger, call.LoggedName, listedOutside ? ToolVerdict.OutsideFolder : call.Verdict);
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

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "CLI init check: {Outcome}; version {CliVersion}; mcp_servers {McpServers}, tools {Tools}, skills {Skills}, slash_commands {SlashCommands}; plugins {Plugins}; sandbox_enabled {SandboxEnabled}; permission mode {PermissionMode}")]
    private static partial void InitChecked(ILogger logger, string outcome, string cliVersion, int mcpServers, int tools, int skills, int slashCommands, string plugins, bool sandboxEnabled, string permissionMode);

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
    private static partial void PolicyBreach(ILogger logger, string tool, ToolVerdict verdict);

    [LoggerMessage(EventId = 4016, Level = LogLevel.Warning, Message = "Tool ceiling reached with {OpenCalls} calls open")]
    private static partial void ToolCeilingReached(ILogger logger, int openCalls);

    [LoggerMessage(EventId = 4017, Level = LogLevel.Warning, Message = "CLI standard error still held open after the process ended; not waited for")]
    private static partial void StandardErrorHeldOpen(ILogger logger);

    /// <summary>A tool call the CLI started and has not answered. <paramref name="OpenedAt"/> is a timestamp on the adapter's clock.</summary>
    /// <param name="ListsPaths">Its result is a list of paths, checked against the folder (infosec F4).</param>
    /// <summary>The calls still open when a turn is being stopped, and the folder they were checked against.</summary>
    private sealed record OpenCalls(List<OpenCall> Open, string WorkingDirectory);

    /// <param name="LoggedName">The tool's name as the log may carry it (infosec F6).</param>
    private sealed record OpenCall(string Id, string LoggedName, ToolVerdict Verdict, bool ListsPaths, long OpenedAt);
}
