using System.Diagnostics;
using Saffron.Core.Commands;

namespace Saffron.Engine.Testing;

/// <summary>
/// A command sandbox for the engine's tests (feature 0006): it runs the program as an ordinary child process, with the
/// policy's environment and standard input empty, and no isolation at all. What it isolates is tested against the real
/// one in <c>Saffron.Sandbox.Tests</c>; here the engine's part is: the decision, the folder, the record, the stop.
/// </summary>
public sealed class FakeCommandSandbox : ICommandSandbox
{
    private readonly Lock _gate = new();
    private readonly List<SandboxPolicy> _started = [];

    /// <summary>The real sandbox's values for the platform the tests run on (feature 0054).</summary>
    public static CommandPlatform HostPlatform { get; } = OperatingSystem.IsMacOS() ? Saffron.Sandbox.CommandPlatforms.Mac : Saffron.Sandbox.CommandPlatforms.Linux;

    public CommandPlatform Platform { get; set; } = HostPlatform;

    /// <summary>What a network run is told of abstract sockets (ADR 0068, point 10): scoped, unless a test says the kernel cannot.</summary>
    public bool NetworkRunsScopeAbstractSockets { get; set; } = true;

    /// <summary>Whether it says that it can show files empty (feature 0056, AC-20a); it doesn't, and says it did <see cref="SecretFilesHidden"/> of them.</summary>
    public bool HidesSecretFiles { get; set; } = true;

    /// <summary>What each program's process says of the files shown empty.</summary>
    public int SecretFilesHidden { get; set; }

    /// <summary>What each program's process says of the other worktrees shown empty.</summary>
    public int WorktreesHidden { get; set; }

    /// <summary>What <see cref="ICommandSandbox.WorktreesAround"/> answers, by the repository's git folder, the working folder and the folder the command starts in.</summary>
    public Func<string, string, string, IReadOnlyList<LinkedWorktree>> Worktrees { get; set; } = (_, _, _) => [];

    public IReadOnlyList<LinkedWorktree> WorktreesAround(string commonDirectory, string workingDirectory, string folder) => Worktrees(commonDirectory, workingDirectory, folder);

    /// <summary>What <see cref="Unavailable"/> answers: null, commands can run.</summary>
    public string? Missing { get; set; }

    /// <summary>When set, the self-test prints this in place of passing.</summary>
    public string? SelfTestOutput { get; set; }

    /// <summary>
    /// When set, the self-test's script dies after its first line and its process is reported to have exited 0 (issue #58): as .NET
    /// once did for a shell that failed.
    /// </summary>
    public bool SelfTestDiesReportedAsZero { get; set; }

    public int SelfTests { get; private set; }

    /// <summary>
    /// When set, completed with the next program the engine starts, the self-test aside, as soon as it runs; then cleared
    /// (feature 0014). Its value is the program's exit code, completed once it has ended and been reaped: a definite moment
    /// for a test that waits for a command to start, or to be gone.
    /// </summary>
    public TaskCompletionSource<Task<int>>? NextProgram { get; set; }

    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when the next program is started, a self-test's too: a step of a wait for a run of many programs (<see cref="ThreadView.WaitForAsync"/>).</summary>
    public Task NextStart()
    {
        lock (_gate)
        {
            return _next.Task;
        }
    }

    /// <summary>Every policy a program was started with, the self-test's included.</summary>
    public IReadOnlyList<SandboxPolicy> Started
    {
        get
        {
            lock (_gate)
            {
                return [.. _started];
            }
        }
    }

    /// <summary>What each program the engine starts, the self-test aside, was started with, in order.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Arguments
    {
        get
        {
            lock (_gate)
            {
                return [.. _arguments];
            }
        }
    }

    private readonly List<IReadOnlyList<string>> _arguments = [];

    /// <summary>
    /// When set, every program the engine starts, the self-test aside, is reported to have exited with this code whatever its own status:
    /// 0 as .NET's <c>Process.ExitCode</c> once did for a shell that exited 1 (feature 0028, round 5).
    /// </summary>
    public int? ReportsExit { get; set; }

    /// <summary>
    /// When set, what stands between each program's control stream and the engine, the self-test aside (issue #58): a stream
    /// with nothing in it is a status that never came, a <see cref="HeldStream"/> one that comes late.
    /// </summary>
    public Func<Stream, Stream>? Control { get; set; }

    /// <summary>
    /// When set, one of GNU <c>env</c>'s signal options with its signals, <c>--default-signal=HUP,INT</c>, each program is started with (issue #58; <see cref="WithSignals"/>). A signal ignored when bash starts
    /// can be neither trapped nor its death, and a program inherits what its parent ignores: a test run under <c>nohup</c>
    /// ignores HUP. A test whose command signals itself says here what the command inherits.
    /// </summary>
    public string? SignalOption { get; set; }

    /// <summary>When set, a folder of stand-in programs that comes first in each program's PATH, the self-test aside: a test's own <c>npm</c>.</summary>
    public string? Programs { get; set; }

    /// <summary>When set, the next program the engine starts, the self-test aside, does not start: the sandbox throws with this reason; then it is cleared.</summary>
    public string? FailNextStart { get; set; }

    /// <summary>With <see cref="FailNextStart"/>: the program the refusal says holds the host socket.</summary>
    public string? FailNextStartHeldBy { get; set; }

    /// <summary>With <see cref="FailNextStart"/>: the host socket the refusal is for (issue #31).</summary>
    public HostSocketAtFault? FailNextStartSocket { get; set; }

    /// <summary>When set, the next self-test does not start: the sandbox throws with this reason; then it is cleared.</summary>
    public string? FailNextSelfTest { get; set; }

    /// <summary>With <see cref="FailNextSelfTest"/>: the program the refusal says holds the host socket.</summary>
    public string? FailNextSelfTestHeldBy { get; set; }

    /// <summary>With <see cref="FailNextSelfTest"/>: the host socket the refusal is for (issue #31).</summary>
    public HostSocketAtFault? FailNextSelfTestSocket { get; set; }

    public string SelfTestScript =>
        SelfTestDiesReportedAsZero ? "echo saffron-sandbox-ok; kill -KILL $$; echo saffron-sandbox-checked"
        : SelfTestOutput is string output ? "echo " + output
        : "echo saffron-sandbox-ok; echo saffron-sandbox-checked";

    /// <summary>When set, a self-test with registry access (its first argument <c>--registry</c>) prints this in place of passing (feature 0025).</summary>
    public string? SelfTestOutputWithRegistry { get; set; }

    public string? Unavailable() => Missing;

    public ThreadRepositories NewRepositories() => new FakeRepositories(this);

    /// <summary>Each command's start and how it ended, in order, for the threads given a memory of their repositories (ADR 0081).</summary>
    public IReadOnlyList<string> RepositoryEvents
    {
        get
        {
            lock (_gate)
            {
                return [.. _repositoryEvents];
            }
        }
    }

    private readonly List<string> _repositoryEvents = [];

    /// <summary>When set, each thread's agents share a <c>/tmp</c> (feature 0055), as the real sandbox's do; here nothing is kept in it.</summary>
    public bool KeepsTemporary { get; set; }

    public ThreadTemporary? NewTemporary(string folder) => KeepsTemporary ? new FakeTemporary(folder) : null;

    /// <summary>Each folder that holds the threads' own, as the engine had it swept, with how many programs had started by then.</summary>
    public List<(string Root, int Started)> SweptTemporaries { get; } = [];

    public Task SweepTemporaries(string root)
    {
        SweptTemporaries.Add((root, Started.Count));
        return Task.CompletedTask;
    }

    /// <summary>Each folder a deleted thread's was asked to be deleted from.</summary>
    public List<string> DeletedTemporaries { get; } = [];

    /// <summary>What <see cref="DeleteTemporaryAsync"/> answers.</summary>
    public bool DeletesTemporaries { get; set; } = true;

    public Task<bool> DeleteTemporaryAsync(string folder)
    {
        DeletedTemporaries.Add(folder);
        return Task.FromResult(DeletesTemporaries);
    }

    private void Note(string happened)
    {
        lock (_gate)
        {
            _repositoryEvents.Add(happened);
        }
    }

    /// <summary>A thread's shared <c>/tmp</c>: a test says what became of it.</summary>
    public sealed class FakeTemporary(string folder) : ThreadTemporary
    {
        public string Folder { get; } = folder;

        /// <summary>What <see cref="Without"/> answers.</summary>
        public TemporaryNote? HasNone { get; set; }

        /// <summary>Why it is replaced once the next command has ended; then cleared.</summary>
        public TemporaryNote? ReplaceNext { get; set; }

        /// <summary>For each command given it, whether it may have run.</summary>
        public List<bool> Commands { get; } = [];

        private TemporaryNote? _replaced;

        public override TemporaryNote? Without => HasNone;

        public override void Ended(bool mayHaveRun)
        {
            Commands.Add(mayHaveRun);
            _replaced = ReplaceNext ?? _replaced;
            ReplaceNext = null;
        }

        public override TemporaryNote? TakeReplaced()
        {
            TemporaryNote? replaced = _replaced;
            _replaced = null;
            return replaced;
        }
    }

    private sealed class FakeRepositories(FakeCommandSandbox sandbox) : ThreadRepositories
    {
        public override void Ended(bool byItself) => sandbox.Note(byItself ? "ended by itself" : "ended otherwise");
    }

    public ISandboxProcess Start(SandboxPolicy policy, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        bool selfTest = arguments.Count > 2 && arguments[2] == "saffron-check";
        if (policy.Repositories is not null)
        {
            Note(selfTest ? "self-test" : "started");
        }

        if (!selfTest && FailNextStart is string reason)
        {
            FailNextStart = null;
            string? heldBy = FailNextStartHeldBy;
            FailNextStartHeldBy = null;
            HostSocketAtFault? socket = FailNextStartSocket;
            FailNextStartSocket = null;
            throw new SandboxStartException(reason) { HeldBy = heldBy, Socket = socket };
        }

        if (selfTest && FailNextSelfTest is string selfTestReason)
        {
            FailNextSelfTest = null;
            string? heldBy = FailNextSelfTestHeldBy;
            FailNextSelfTestHeldBy = null;
            HostSocketAtFault? socket = FailNextSelfTestSocket;
            FailNextSelfTestSocket = null;
            throw new SandboxStartException(selfTestReason) { HeldBy = heldBy, Socket = socket };
        }

        if (selfTest && arguments.Count > 3 && arguments[3] == "--registry" && FailRegistrySelfTest is string registryReason)
        {
            throw new SandboxStartException(registryReason);
        }

        if (selfTest && arguments.Count > 3 && arguments[3] == "--registry" && SelfTestOutputWithRegistry is string registryOutput)
        {
            arguments = [arguments[0], "echo " + registryOutput, .. arguments.Skip(2)];
        }

        lock (_gate)
        {
            _started.Add(policy);
            _next.SetResult();
            _next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (selfTest)
            {
                SelfTests++;
                SelfTestHiddenPaths = [.. arguments.Skip(3)];
            }
            else
            {
                _arguments.Add([.. arguments]);
            }
        }

        if (!selfTest && SignalOption is string signals)
        {
            (program, arguments) = WithSignals(signals, program, arguments);
        }

        ProcessStartInfo info = new(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = policy.WorkingDirectory,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach ((string name, string value) in CommandPolicy.ForRun(policy, Platform, "/tmp", "/run/saffron-git-excludes").Environment)
        {
            info.Environment[name] = value;
        }

        if (!selfTest && Programs is string programs)
        {
            info.Environment["PATH"] = programs + ":" + info.Environment["PATH"];
        }

        OnStart?.Invoke(policy);
        Process process = Process.Start(info)!;
        process.StandardInput.Close();
        Running running = new(process, selfTest ? (SelfTestDiesReportedAsZero ? 0 : null) : ReportsExit, selfTest ? null : Control, StoppedAtCover) { SecretFilesHidden = SecretFilesHidden, WorktreesHidden = WorktreesHidden };
        if (!selfTest && NextProgram is { } next)
        {
            NextProgram = null;
            next.TrySetResult(running.Exited);
        }

        return running;
    }

    /// <summary>What starts <paramref name="program"/> with <paramref name="option"/>, one of GNU <c>env</c>'s: a Mac's has none, so its <c>perl</c> does the same there.</summary>
    public static (string Program, IReadOnlyList<string> Arguments) WithSignals(string option, string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(arguments);
        if (!OperatingSystem.IsMacOS())
        {
            return ("/usr/bin/env", [option, program, .. arguments]);
        }

        string[] parts = option.Split('=');
        string handler = parts[0] switch
        {
            "--default-signal" => "DEFAULT",
            "--ignore-signal" => "IGNORE",
            _ => throw new ArgumentException("Not a signal option.", nameof(option)),
        };
        const string script = "my ($to, $names) = splice(@ARGV, 0, 2); $SIG{$_} = $to for split(/,/, $names); exec { $ARGV[0] } @ARGV; exit 127";
        return ("/usr/bin/perl", ["-e", script, "--", handler, parts[1], program, .. arguments]);
    }

    public string? ReasonFor(string controlText)
    {
        ReasonAskedOf = controlText;
        return ControlReason;
    }

    /// <summary>What each program's <see cref="ISandboxProcess.StoppedAtCover"/> answers for its control text (issue #63): nothing, unless a test plays the real sandbox's reading.</summary>
    public Func<string, string?>? StoppedAtCover { get; set; }

    /// <summary>The control text <see cref="ReasonFor"/> was last given.</summary>
    public string? ReasonAskedOf { get; private set; }

    /// <summary>What <see cref="ReasonFor"/> reads from a run's control stream: none, unless a test plays the real sandbox's reading.</summary>
    public string? ControlReason { get; set; }

    /// <summary>When set, every self-test with registry access (first argument <c>--registry</c>) does not start: it throws with this reason.</summary>
    public string? FailRegistrySelfTest { get; set; }

    /// <summary>What <see cref="RegistryRefusal"/> answers: null, the stand-in forwards (feature 0025).</summary>
    public string? RegistryRefusalAnswer { get; set; }

    public string? RegistryRefusal(SandboxPolicy policy) => RegistryRefusalAnswer;

    /// <summary>Called with each program's policy as it starts, before the program runs (feature 0025: a test plays the command's tool).</summary>
    public Action<SandboxPolicy>? OnStart { get; set; }

    /// <summary>What <see cref="SelfTestMasked"/> answers: none.</summary>
    public IReadOnlyList<string> SelfTestMasked(SandboxPolicy policy) => [];

    /// <summary>What <see cref="NeverShownAround"/> answers: none unless a test sets some.</summary>
    public IReadOnlyList<string> NeverShown { get; set; } = [];

    public IReadOnlyList<string> NeverShownAround(string homeDirectory, IReadOnlyList<string> runtimeFolders) => NeverShown;

    /// <summary>What <see cref="NotInsideAround"/> answers: none unless a test sets some.</summary>
    public IReadOnlyList<string> NotInside { get; set; } = [];

    public IReadOnlyList<string> NotInsideAround(string homeDirectory) => NotInside;

    /// <summary>What <see cref="CheckToolchain"/> answers for a folder, by its path; a folder not here is allowed.</summary>
    public Dictionary<string, ToolchainRefusal> ToolchainRefusals { get; } = new(StringComparer.Ordinal);

    /// <summary>Every folder <see cref="CheckToolchain"/> was asked about, with what it was checked against.</summary>
    public List<(string Folder, ToolchainRequest Around)> ToolchainChecks { get; } = [];

    /// <summary>The paths the last self-test was told must stay hidden.</summary>
    public IReadOnlyList<string> SelfTestHiddenPaths { get; private set; } = [];

    public ToolchainRefusal? CheckToolchain(string folder, ToolchainRequest around)
    {
        lock (_gate)
        {
            ToolchainChecks.Add((folder, around));
        }

        return ToolchainRefusals.TryGetValue(folder, out ToolchainRefusal? refusal) ? refusal : null;
    }

    private sealed class Running(Process process, int? reportsExit, Func<Stream, Stream>? control, Func<string, string?>? stoppedAtCover) : ISandboxProcess
    {
        public int SecretFilesHidden { get; init; }

        public int WorktreesHidden { get; init; }

        public string? StoppedAtCover(string controlText) => stoppedAtCover?.Invoke(controlText);

        /// <summary>The exit code once the process has ended and been reaped.</summary>
        public Task<int> Exited { get; } = ExitOf(process, reportsExit);

        private static async Task<int> ExitOf(Process process, int? reportsExit)
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return reportsExit ?? process.ExitCode;
        }

        public Stream Output => process.StandardOutput.BaseStream;

        public Stream Control { get; } = control?.Invoke(process.StandardError.BaseStream) ?? process.StandardError.BaseStream;

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return reportsExit ?? process.ExitCode;
        }

        public void Kill()
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Gone.
            }
        }

        public async ValueTask DisposeAsync()
        {
            Kill();

            // As a sandbox that is gone is gone: the process is reaped before it is let go of, so nothing of it outlives the call.
            await Exited.ConfigureAwait(false);
            process.Dispose();
        }
    }
}
