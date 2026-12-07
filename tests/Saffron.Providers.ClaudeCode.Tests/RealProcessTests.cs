using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The three things only a real child process shows (feature brief 0001, section 7.4): the tree is killed, an
/// exit with no result is seen, and closing standard input lets the child end by itself. The child is a shell
/// script standing in for the CLI, found through a PATH the test builds. Linux only: it reads /proc, and waits for a
/// process to end on its pidfd (issue #19).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class RealProcessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-process-").FullName;
    private readonly string _bin;
    private readonly string _scratch;
    private readonly string _state;
    private readonly CapturingLogger<ClaudeCodeProvider> _log = new();
    private readonly FakeFileIdentityReader _files = new();
    private readonly RuntimePin? _pin;

    // Linux only, where Unix was before: macOS has no pidfd, and its CI job is off (owner, 2026-12-03).
    private const string LinuxOnly = "The stand-in CLI is a shell script, and the test reads /proc and pidfds: Linux only.";

    /// <summary>Only turns a process that never ends into a failure; nothing waits it out.</summary>
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(30);

    public RealProcessTests()
    {
        _bin = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        _scratch = Directory.CreateDirectory(Path.Combine(_root, "scratch", AdapterFixture.ThreadKey)).FullName;
        _state = Path.Combine(_root, "provider", "claude", "threads", AdapterFixture.ThreadKey);
        if (!OperatingSystem.IsWindows())
        {
            string script = Path.Combine(_bin, SpawnContract.ExecutableName);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "stand-in-cli.sh"), script);
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            // The stand-in is pinned as it is; its identity is set by hand, because a script is never pinned for real.
            _files.Folder(_bin);
            _files.Ancestors(_bin);
            Saffron.Core.Diagnostics.FileIdentity identity = _files.File(script);
            _pin = new RuntimePin(script, script, identity.Device, identity.Inode, identity.Size, identity.ModifiedUnixMs, "2.1.332", 0, identity.ChangedUnixMs, FileDigest.Sha256(script));
        }
    }

    public void Dispose()
    {
        foreach (string file in (string[])["child-pid", "own-pid", "grandchild-pid", "stray-pid"])
        {
            if (ReadPid(file) is int pid && IsAlive(pid))
            {
                Process.GetProcessById(pid).Kill();
            }
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Cancelling_kills_the_whole_tree()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);

        SetMode("deaf");
        using CancellationTokenSource stop = new();
        List<ProviderEvent> events = [];
        ProcessExitHandle? child = null;

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (ProviderEvent providerEvent in Provider().StreamAsync(Request(), new StubTurnHost(), stop.Token))
            {
                events.Add(providerEvent);

                // The stand-in writes its init (this SessionStarted) only once its child runs and both pids are written.
                child = ProcessExit.Watch(ReadPid("child-pid").ShouldNotBeNull());
                await stop.CancelAsync();
            }
        });

        // No time is asserted here. How long each step waits (two seconds for the interrupt, five for the exit,
        // then the kill) is asserted to the millisecond on a clock moved by hand, in StoppingTests; this test
        // uses short waits and asserts what only a real process can show: when the stream has ended, the
        // child that ignored everything and the child it started are both dead.
        events.ShouldHaveSingleItem().ShouldBeOfType<SessionStarted>();
        int own = ReadPid("own-pid").ShouldNotBeNull();

        // The stream ends only after the adapter has waited for the process it killed, so the script is gone
        // by now. Its child was killed in the same call; its end is the kernel's signal on its pidfd.
        IsAlive(own).ShouldBeFalse();
        using (child)
        {
            await EndedAsync(child);
        }

        string[] ending = [.. _log.Lines.Where(line => line.Contains("tree killed", StringComparison.Ordinal) || line.Contains("CLI process exited", StringComparison.Ordinal))];
        ending.Length.ShouldBe(2);
        ending[0].ShouldContain("CLI process tree killed: stopped");
        ending[1].ShouldContain("CLI process exited with code 137");
    }

    /// <summary>AC-18 (D-12, V-11): the CLI's own children have children; the tree kill reaches the grandchild holding standard error.</summary>
    [Fact]
    public async Task Cancelling_kills_a_tree_whose_grandchild_holds_stderr()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);

        SetMode("grandchild");

        List<ProcessExitHandle?> watched = await CancelOnceStartedAsync("child-pid", "grandchild-pid");

        IsAlive(ReadPid("own-pid").ShouldNotBeNull()).ShouldBeFalse();
        foreach (ProcessExitHandle? descendant in watched)
        {
            using (descendant)
            {
                await EndedAsync(descendant);
            }
        }

        _log.Lines.ShouldContain(line => line.Contains("CLI process tree killed: stopped", StringComparison.Ordinal));
        _log.Lines.ShouldNotContain(line => line.Contains("still held open", StringComparison.Ordinal));
    }

    /// <summary>
    /// D-12, what the bound is for: a descendant that escaped the tree (re-parented) keeps standard error open.
    /// The turn still ends, after the bounded wait. The stray itself is not found: the process group that would
    /// find it is owed by 2b, and this test kills it by its pid afterwards.
    /// </summary>
    [Fact]
    public async Task A_stray_that_escaped_the_tree_and_holds_stderr_does_not_hang_the_turn()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);

        SetMode("stray");

        await CancelOnceStartedAsync().WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        IsAlive(ReadPid("own-pid").ShouldNotBeNull()).ShouldBeFalse();
        IsAlive(ReadPid("stray-pid").ShouldNotBeNull()).ShouldBeTrue();
        _log.Lines.ShouldContain(line => line.Contains("4017 Warning CLI standard error still held open after the process ended", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_child_that_exits_with_no_result_is_seen_as_exited_with_its_code()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);

        SetMode("crash");

        List<ProviderEvent> events = await RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited"));
        _log.Lines.ShouldContain(line => line.Contains("exit code 3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_child_ends_by_itself_when_its_standard_input_is_closed_and_gets_only_the_built_environment()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), LinuxOnly);

        SetMode("polite");

        List<ProviderEvent> events = await RunAsync();

        events[^1].ShouldBe(new TurnCompleted());
        _log.Lines.ShouldContain(line => line.Contains("CLI process exited with code 0", StringComparison.Ordinal));
        _log.Lines.ShouldNotContain(line => line.Contains("tree killed", StringComparison.Ordinal));

        // What the child really saw: the names the adapter set, plus the two a shell adds for itself.
        File.ReadAllLines(Path.Combine(_bin, "environment-names")).Except(["PWD", "SHLVL", "_", "OLDPWD"]).ShouldBe(
        [
            "CLAUDE_CODE_DISABLE_AUTO_MEMORY", "CLAUDE_CODE_DISABLE_CLAUDE_MDS", "CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC", "CLAUDE_CODE_OAUTH_TOKEN",
            "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB", "CLAUDE_CONFIG_DIR", "DISABLE_ERROR_REPORTING", "DISABLE_TELEMETRY", "GIT_CEILING_DIRECTORIES", "GIT_CONFIG_COUNT", "GIT_CONFIG_KEY_0", "GIT_CONFIG_KEY_1", "GIT_CONFIG_KEY_2", "GIT_CONFIG_KEY_3", "GIT_CONFIG_KEY_4", "GIT_CONFIG_KEY_5", "GIT_CONFIG_KEY_6", "GIT_CONFIG_VALUE_0", "GIT_CONFIG_VALUE_1", "GIT_CONFIG_VALUE_2", "GIT_CONFIG_VALUE_3", "GIT_CONFIG_VALUE_4", "GIT_CONFIG_VALUE_5", "GIT_CONFIG_VALUE_6", "GIT_DIR", "GIT_OPTIONAL_LOCKS", "GIT_TERMINAL_PROMPT", "GIT_WORK_TREE", "PATH",
        ]);
    }

    private ClaudeCodeProvider Provider() => new(
        new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _bin + ":/usr/bin:/bin" },
            ProbeStateDirectory = Path.Combine(_root, "provider", "claude", "probe"),
            PreflightDirectory = Path.Combine(_root, "provider", "preflight"),
            TempRoots = [Path.Combine(_root, "tmp")],
            DataDirectory = Path.Combine(_root, "data"),

            // Short, so the test does not sit through the product's two and five seconds; their lengths are not what it is about.
            InterruptWait = TimeSpan.FromMilliseconds(200),
            ExitWait = TimeSpan.FromMilliseconds(300),

            // Long, and never sat through: this wait ends when the killed process is gone, however busy the machine.
            KillWait = TimeSpan.FromSeconds(60),

            // Short, so the stray test does not sit through the product's two seconds.
            ErrorDrainWait = TimeSpan.FromMilliseconds(300),
        },
        new SystemProcessLauncher(), _files, TimeProvider.System, _log);

    private TurnRequest Request() => new()
    {
        RunId = new RunId("run-1"),
        Session = new NewSession(Guid.Parse(Recorded.Session)),
        UserMessage = "Hello",
        ModelAlias = "sonnet",
        WorkingDirectory = _scratch,
        ProviderStateDirectory = _state,
        Credential = ClaudeCredentialScheme.Token,
        Runtime = _pin,
    };

    private async Task<List<ProviderEvent>> RunAsync()
    {
        List<ProviderEvent> events = [];
        await foreach (ProviderEvent providerEvent in Provider().StreamAsync(Request(), new StubTurnHost(), TestContext.Current.CancellationToken))
        {
            events.Add(providerEvent);
        }

        return events;
    }

    private void SetMode(string mode) => File.WriteAllText(Path.Combine(_bin, "mode"), mode);

    /// <summary>
    /// Streams a turn and stops it at its SessionStarted, which the stand-in writes only once its children run and their pid
    /// files are written; returns, when the stream has ended, a watch on each process named in <paramref name="pidFiles"/>
    /// (null for one already gone), opened while it still ran.
    /// </summary>
    private async Task<List<ProcessExitHandle?>> CancelOnceStartedAsync(params string[] pidFiles)
    {
        using CancellationTokenSource stop = new();
        List<ProcessExitHandle?> watched = [];
        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (ProviderEvent providerEvent in Provider().StreamAsync(Request(), new StubTurnHost(), stop.Token))
            {
                providerEvent.ShouldBeOfType<SessionStarted>();
                ReadPid("own-pid").ShouldNotBeNull();
                watched.AddRange(pidFiles.Select(file => ProcessExit.Watch(ReadPid(file).ShouldNotBeNull())));
                await stop.CancelAsync();
            }
        });

        return watched;
    }

    /// <summary>Completes when the watched process has ended; a null watch is a process that had ended before it was opened.</summary>
    private static Task EndedAsync(ProcessExitHandle? watched) => watched?.EndedAsync(HangGuard) ?? Task.CompletedTask;

    private int? ReadPid(string file)
    {
        string path = Path.Combine(_bin, file);
        return File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out int pid) ? pid : null;
    }

    /// <summary>A process that has ended and not been reaped yet (state Z) counts as gone.</summary>
    private static bool IsAlive(int pid)
    {
        string stat = $"/proc/{pid}/stat";
        if (!File.Exists(stat))
        {
            return false;
        }

        try
        {
            string text = File.ReadAllText(stat);
            return text[(text.LastIndexOf(')') + 2)..].Split(' ')[0] != "Z";
        }
        catch (IOException)
        {
            return false;
        }
    }
}
