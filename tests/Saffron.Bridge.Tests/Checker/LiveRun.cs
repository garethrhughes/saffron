using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Bridge;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Bridge;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// The adapter as the app composes it (feature 0046, AC-20), in a folder of the run's own: its preflight has the real bridge, hub and git, and
/// each call a fresh state folder and the token. No login folder of the user's is used, so the program has no account to speak of.
/// </summary>
internal sealed class LiveRun : IAsyncDisposable
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _root;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _pause;
    private readonly BridgeHub _hub;
    private readonly Saffron.Git.GitTool _git;

    /// <param name="root">The run's folder. Short: a socket is made in it.</param>
    /// <param name="find">Where the program is; null for the one on PATH.</param>
    /// <param name="time">What the calls are timed by; null for the system's.</param>
    /// <param name="pause">Waits before calls that come later; null for a real wait.</param>
    public LiveRun(string root, IProcessLauncher launcher, Func<string, string?>? find = null, TimeProvider? time = null, Func<TimeSpan, CancellationToken, Task>? pause = null)
    {
        _time = time ?? TimeProvider.System;
        _pause = pause ?? Task.Delay;
        _root = root;
        Directory.CreateDirectory(root, Private);
        string data = Directory.CreateDirectory(Path.Combine(root, "data"), Private).FullName;
        string bridgePath = Path.Combine(AppContext.BaseDirectory, "bridge", "saffron-bridge");
        BridgeOptions bridge = new(bridgePath, File.Exists(bridgePath) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(bridgePath))) : string.Empty);
        StatxFileIdentityReader files = new();
        ProcFsProcessInspector processes = new();
        _hub = new BridgeHub(HubEndpoint.InFolder(root, HubEndpointKind.DataFolder), bridge, new SoPeerCredReader(), processes, files, NullLogger<BridgeHub>.Instance);
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        foreach (string name in Saffron.Git.GitEnvironment.CapturedNames)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                environment[name] = value;
            }
        }

        _git = new Saffron.Git.GitTool(new Saffron.Git.GitOptions { PassThroughEnvironment = environment }, files, NullLogger<Saffron.Git.GitTool>.Instance);
        ClaudeCodeOptions options = new()
        {
            PassThroughEnvironment = SpawnContract.CapturePassThrough(Environment.GetEnvironmentVariable),
            ProbeStateDirectory = Path.Combine(root, "probe"),
            PreflightDirectory = Path.Combine(root, "preflight"),
            Bridge = bridge,
            BridgeHub = _hub,
            Processes = processes,
            DataDirectory = data,
            FileAccessWatch = new InotifyOpenWatch(),
            MakeCanaryRepository = Saffron.Git.CanaryRepository.Maker(_git),
        };
        Provider = new ClaudeCodeProvider(
            find is null ? options : options with { FindExecutable = (name, _) => find(name) }, launcher, files, TimeProvider.System, NullLogger<ClaudeCodeProvider>.Instance);
    }

    public ClaudeCodeProvider Provider { get; }

    /// <summary>The program and why it may not be used, or null in its place when it may.</summary>
    public async Task<(RuntimePin? Pin, string? Refusal)> ResolveAsync(string? accepted, CancellationToken cancellationToken)
    {
        if ((await Provider.ResolveRuntimeAsync(cancellationToken)).Pin is not RuntimePin pin)
        {
            return (null, "The CLI was not found, or is not safe to run.");
        }

        return (pin, await LiveRuntime.RefusalAsync(pin, Provider.IsTestedVersion(pin.Version), accepted, PreflightAsync, cancellationToken));
    }

    private async Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        if (_hub.Start() is string refused)
        {
            return new PreflightResult(false, refused);
        }

        // As when the app starts: git makes nothing before it was found.
        await _git.ResolveAsync(consent: null, cancellationToken);
        return await Provider.PreflightAsync(pin, cancellationToken);
    }

    /// <summary>One question, as the engine will ask it. Its folders are gone when it ends.</summary>
    public async Task<CheckReply?> AskAsync(RuntimePin pin, LiveToken token, ModelSize size, string instructions, string question, Action<string> textCame, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(_root, "calls", Guid.NewGuid().ToString("N"));
        try
        {
            return token.Clean(await Provider.CheckAsync(
                new CheckRequest
                {
                    Size = size,
                    Instructions = instructions,
                    TextCame = text => textCame(token.Clean(text)),
                    Message = question,
                    WorkingDirectory = Path.Combine(folder, "work"),
                    ProviderStateDirectory = Path.Combine(folder, "state"),
                    Credential = ClaudeCredentialScheme.Token,
                    Runtime = pin,
                    RuntimeUntestedAllowed = !Provider.IsTestedVersion(pin.Version),
                },
                new TokenHost(token), cancellationToken));
        }
        finally
        {
            PrivateFiles.DeleteDirectory(folder);
        }
    }

    /// <summary>
    /// Asks the cases and writes the report, of what came when the person stops it too. Each asking is on disk as soon as it ends. Why it doesn't pass, or
    /// nothing.
    /// </summary>
    /// <param name="progress">Told how many calls were answered, of how many.</param>
    public async Task<IReadOnlyList<string>> ReportAsync(
        RuntimePin pin, LiveToken token, CheckerSelection asked, int runs, CheckerRunSource source, string report, Action<int, int>? progress, CancellationToken cancellationToken)
    {
        // The folder is the one the person who started the run named.
        using CheckerAnswersFile answers = new(Path.Combine(report, CheckerAnswersFile.FileName), source, runs, token.Clean); // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine
        Lock counting = new();
        int answered = 0;
        CheckerRunResult run = await CheckerRun.RunAsync(
            asked.Cases, runs, CheckerRun.AtOnce, (instructions, question, textCame, stop) => AskAsync(pin, token, source.Size, instructions, question, textCame, stop), _time, _pause,
            result =>
            {
                answers.Add(result);
                lock (counting)
                {
                    answered += result.Mark == CheckerMark.Failed ? 0 : 1;
                    progress?.Invoke(answered, asked.Cases.Count * runs);
                }
            },
            cancellationToken);
        source = source with { AnswersIncomplete = answers.IsIncomplete };
        string text = token.Clean(CheckerReport.Write(run, source));

        // Not the caller's cancellation: that may be what ended the run, and the report is of what was paid for.
        await File.WriteAllTextAsync(Path.Combine(report, "report.md"), text, CancellationToken.None); // nosemgrep: csharp.lang.security.filesystem.unsafe-path-combine.unsafe-path-combine
        return CheckerReport.Failures(run, source);
    }

    public ValueTask DisposeAsync() => _hub.DisposeAsync();

    /// <summary>Core's side of a call with no tools: the token, and nothing else.</summary>
    private sealed class TokenHost(LiveToken token) : ITurnHost
    {
        public ValueTask<SecretReadResult> ReadCredentialAsync(CredentialKind kind, CancellationToken cancellationToken) =>
            ValueTask.FromResult<SecretReadResult>(new SecretFound(token.Secret));

        public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException();

        public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
