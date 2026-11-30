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

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// Drives the user's installed Claude Code CLI, one process per turn, resumed by session (ADR 0006; feature
/// brief 0001, section 4). This project is the only place a CLI flag, a CLI environment variable or a model
/// alias appears. A failure is a <see cref="TurnFailed"/> event; cancelling stops the process tree before the
/// stream ends.
/// </summary>
public sealed partial class ClaudeCodeProvider : IProvider
{
    public const string RuntimeName = "Claude Code";

    /// <summary>The CLI versions the parser and the init check were written against (risk R-002). Outside it the Providers card says so.</summary>
    public static IReadOnlyList<string> TestedVersions { get; } = ["2.1.332"];

    private const string ErrorTagPrefix = "[claude-code:";

    private readonly ClaudeCodeOptions _options;
    private readonly IProcessLauncher _launcher;
    private readonly TimeProvider _time;
    private readonly ILogger<ClaudeCodeProvider> _logger;
    private readonly IReadOnlyList<string> _tempRoots;

    public ClaudeCodeProvider(ClaudeCodeOptions options, IProcessLauncher launcher, TimeProvider time, ILogger<ClaudeCodeProvider> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _launcher = launcher;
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

    public async Task<RuntimeProbe> ProbeRuntimeAsync(CancellationToken cancellationToken)
    {
        string? executable = FindExecutable();
        if (executable is null)
        {
            return new RuntimeProbe(RuntimeName, RuntimeState.Missing, Version: null, IsTestedVersion: false);
        }

        IChildProcess process;
        try
        {
            PrivateFiles.CreateDirectory(_options.ProbeStateDirectory);
            process = _launcher.Start(new ProcessStart(
                executable, ["--version"], SpawnContract.Environment(_options.PassThroughEnvironment, _options.ProbeStateDirectory, token: null), _options.ProbeStateDirectory));
        }
        catch (Win32Exception)
        {
            return new RuntimeProbe(RuntimeName, RuntimeState.Missing, Version: null, IsTestedVersion: false);
        }

        await using (process.ConfigureAwait(false))
        {
            long answerBy = Deadline.In(_time, _options.ProbeTimeout);
            process.CloseInput();
            Task<string?> firstLine = process.ReadLineAsync(CancellationToken.None).AsTask();
            (bool answered, string? line) = await WithinAsync(firstLine, answerBy, cancellationToken).ConfigureAwait(false);
            string? version = answered ? VersionIn(line) : null;
            if (version is null)
            {
                process.KillTree();
                return new RuntimeProbe(RuntimeName, RuntimeState.Unusable, Version: null, IsTestedVersion: false);
            }

            (bool exited, int exitCode) = await WithinAsync(process.WaitForExitAsync(CancellationToken.None), Deadline.In(_time, _options.ExitWait), cancellationToken).ConfigureAwait(false);
            return exited && exitCode == 0
                ? new RuntimeProbe(RuntimeName, RuntimeState.Found, version, TestedVersions.Contains(version))
                : new RuntimeProbe(RuntimeName, RuntimeState.Unusable, version, IsTestedVersion: false);
        }
    }

    public int RuntimeContractVersion => 2;

    public bool IsTestedVersion(string version) => TestedVersions.Contains(version);

    public Task<RuntimeResolution> ResolveRuntimeAsync(CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream A.");

    public string? CheckRuntime(RuntimePin pin) => throw new NotSupportedException("Step 0 stub: built in workstream A.");

    public Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken) => throw new NotSupportedException("Step 0 stub: built in workstream A.");

    public IAsyncEnumerable<ProviderEvent> StreamAsync(TurnRequest request, ITurnHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(host);
        if (request.GrantedTools.Count > 0)
        {
            // Slice 1 runs with no tools: no bridge, no permission engine. Refused before anything is started.
            throw new NotSupportedException("This adapter runs with no tools in this slice.");
        }

        return RunTurnAsync(request, host, cancellationToken);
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

    private async IAsyncEnumerable<ProviderEvent> RunTurnAsync(TurnRequest request, ITurnHost host, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        long spawnedAt = Stopwatch.GetTimestamp();
        string expectedSession = request.Session is ResumeSession resumed ? resumed.Handle : SpawnContract.SessionId((NewSession)request.Session);
        TurnStarting(_logger, request.Session is ResumeSession, request.ModelAlias, _options.PassThroughEnvironment.Count);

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

        IChildProcess? process = Launch(request, found);
        if (process is null)
        {
            TurnFailedWith(_logger, RunErrorKind.RuntimeMissing, "runtime_missing", apiErrorStatus: 0, exitCode: -1);
            yield return new TurnFailed(RunErrorKind.RuntimeMissing, Retryable: false, RetryAfter: null, "runtime_missing");
            yield break;
        }

        ProcessStarted(_logger);
        Task errors = DrainErrorsAsync(process);
        Task<string?>? read = null;
        bool resultSeen = false;
        string killReason = "failure";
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
                    failure = new TurnFailed(RunErrorKind.TimedOut, Retryable: true, RetryAfter: null, verified ? "idle_timeout" : "connect_timeout");
                    break;
                }

                read = null;
                if (line is null)
                {
                    // The stream ended with no result: the process has gone, or is going.
                    failure = new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited");
                    break;
                }

                if (verified)
                {
                    deadline = Deadline.In(_time, request.Timeouts.Idle);
                }

                switch (StreamLineParser.Parse(line))
                {
                    case InitLine init:
                        string? mismatch = InitVerifier.FirstMismatch(init, request.WorkingDirectory, expectedSession);
                        string plugins = init.Plugins is null ? "unreadable" : string.Join(',', init.Plugins);
                        InitChecked(
                            _logger, mismatch ?? "ok", init.Version ?? string.Empty, init.McpServers ?? -1, init.Tools ?? -1, init.Skills ?? -1, init.SlashCommands ?? -1,
                            plugins, init.SandboxEnabled ?? false);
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
                    case MessageStartLine or TextDeltaLine or MessageStopLine or AssistantLine or ResultLine when !verified:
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
                    case AssistantLine { Error: null } assistant when messageOpen:
                        whole.Append(assistant.Text);
                        break;
                    case AssistantLine { Error: string error }:
                        cliError = error;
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
            if (cancellationToken.IsCancellationRequested && !resultSeen)
            {
                killReason = "stopped";
            }

            await StopAsync(process, read, resultSeen, interrupt: cancellationToken.IsCancellationRequested && !resultSeen, killReason, spawnedAt).ConfigureAwait(false);

            // SLICE 2: this waits for standard error to end, which it does when every process holding the pipe
            // has gone. With tools off the CLI has no children. Once it has, a descendant that was re-parented
            // and survived the tree kill would keep the pipe open and hang the turn here: bound this wait, or
            // close our end, when the process group and job object of section 4.5 arrive.
            await errors.ConfigureAwait(false);
            await process.DisposeAsync().ConfigureAwait(false);
        }
    }

    private IChildProcess? Launch(TurnRequest request, SecretFound credential)
    {
        string? executable = FindExecutable();
        if (executable is null)
        {
            return null;
        }

        try
        {
            PrivateFiles.CreateDirectory(request.ProviderStateDirectory);
            return _launcher.Start(SpawnContract.Turn(executable, request, _options.PassThroughEnvironment, credential.Value.Reveal()));
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Every way a turn ends, ends here (section 4.5). After a result: close standard input and give the CLI
    /// five seconds to exit. When the turn is being stopped: ask it to interrupt, wait two seconds for its
    /// result, then the same. A process that broke the contract or stopped answering is not asked anything.
    /// Whatever is still alive at the end is killed with its tree.
    /// </summary>
    private async Task StopAsync(IChildProcess process, Task<string?>? read, bool resultSeen, bool interrupt, string killReason, long spawnedAt)
    {
        // Each wait's end is fixed before the act it follows, so the wait is measured from the act.
        bool graceful = resultSeen;
        if (interrupt && !process.HasExited)
        {
            long interruptEnds = Deadline.In(_time, _options.InterruptWait);
            try
            {
                await process.WriteLineAsync(SpawnContract.InterruptLine("saffron-stop"), CancellationToken.None).ConfigureAwait(false);
                graceful = await ResultWithinAsync(process, read, interruptEnds).ConfigureAwait(false);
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
    }

    /// <summary>Reads on until the CLI's result for the interrupted turn, the end of its output, or the deadline.</summary>
    private async Task<bool> ResultWithinAsync(IChildProcess process, Task<string?>? read, long deadline)
    {
        while (true)
        {
            read ??= process.ReadLineAsync(CancellationToken.None).AsTask();
            (bool arrived, string? line) = await WithinAsync(read, deadline, CancellationToken.None).ConfigureAwait(false);
            if (!arrived)
            {
                return false;
            }

            if (line is null || StreamLineParser.Parse(line) is ResultLine)
            {
                return true;
            }

            read = null;
        }
    }

    /// <summary>Standard error is counted, never kept: only a leading tag such as <c>[claude-code:unrecognized_model]</c> is logged (section 4.6).</summary>
    private async Task DrainErrorsAsync(IChildProcess process)
    {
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
                StandardError(_logger, bytes, tag);
            }
        }
        catch (Exception failure) when (failure is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The pipe went with the process.
        }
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

    [LoggerMessage(EventId = 4003, Level = LogLevel.Information, Message = "CLI init check: {Outcome}; version {CliVersion}; mcp_servers {McpServers}, tools {Tools}, skills {Skills}, slash_commands {SlashCommands}; plugins {Plugins}; sandbox_enabled {SandboxEnabled}")]
    private static partial void InitChecked(ILogger logger, string outcome, string cliVersion, int mcpServers, int tools, int skills, int slashCommands, string plugins, bool sandboxEnabled);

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
}
