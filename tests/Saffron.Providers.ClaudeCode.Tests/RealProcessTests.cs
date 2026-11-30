using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The three things only a real child process shows (feature brief 0001, section 7.4): the tree is killed, an
/// exit with no result is seen, and closing standard input lets the child end by itself. The child is a shell
/// script standing in for the CLI, found through a PATH the test builds. Unix only.
/// </summary>
public sealed class RealProcessTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-process-").FullName;
    private readonly string _bin;
    private readonly string _scratch;
    private readonly string _state;
    private readonly CapturingLogger<ClaudeCodeProvider> _log = new();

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
        }
    }

    public void Dispose()
    {
        foreach (string file in (string[])["child-pid", "own-pid"])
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
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        SetMode("deaf");
        using CancellationTokenSource stop = new();
        List<ProviderEvent> events = [];

        await Should.ThrowAsync<OperationCanceledException>(async () =>
        {
            await foreach (ProviderEvent providerEvent in Provider().StreamAsync(Request(), new StubTurnHost(), stop.Token))
            {
                events.Add(providerEvent);

                // Stopped only once the stand-in has started its own child and said so: on a busy machine the
                // session can be reported before the script has got that far.
                using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
                while (ReadPid("own-pid") is null)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(10), limit.Token);
                }

                await stop.CancelAsync();
            }
        });

        // No time is asserted here. How long each step waits (two seconds for the interrupt, five for the exit,
        // then the kill) is asserted to the millisecond on a clock moved by hand, in StoppingTests; this test
        // uses short waits and asserts what only a real process can show: when the stream has ended, the
        // child that ignored everything and the child it started are both dead.
        events.ShouldHaveSingleItem().ShouldBeOfType<SessionStarted>();
        int own = ReadPid("own-pid").ShouldNotBeNull();
        int child = ReadPid("child-pid").ShouldNotBeNull();

        // The stream ends only after the adapter has waited for the process it killed, so the script is gone
        // by now. Its child was killed in the same call; the kernel may take a moment more to remove it.
        IsAlive(own).ShouldBeFalse();
        using CancellationTokenSource reaped = new(TimeSpan.FromSeconds(30));
        while (IsAlive(child))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), reaped.Token);
        }
        string[] ending = [.. _log.Lines.Where(line => line.Contains("tree killed", StringComparison.Ordinal) || line.Contains("CLI process exited", StringComparison.Ordinal))];
        ending.Length.ShouldBe(2);
        ending[0].ShouldContain("CLI process tree killed: stopped");
        ending[1].ShouldContain("CLI process exited with code 137");
    }

    [Fact]
    public async Task A_child_that_exits_with_no_result_is_seen_as_exited_with_its_code()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        SetMode("crash");

        List<ProviderEvent> events = await RunAsync();

        events[^1].ShouldBe(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "process_exited"));
        _log.Lines.ShouldContain(line => line.Contains("exit code 3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_child_ends_by_itself_when_its_standard_input_is_closed_and_gets_only_the_built_environment()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        SetMode("polite");

        List<ProviderEvent> events = await RunAsync();

        events[^1].ShouldBe(new TurnCompleted());
        _log.Lines.ShouldContain(line => line.Contains("CLI process exited with code 0", StringComparison.Ordinal));
        _log.Lines.ShouldNotContain(line => line.Contains("tree killed", StringComparison.Ordinal));

        // What the child really saw: the names the adapter set, plus the two a shell adds for itself.
        File.ReadAllLines(Path.Combine(_bin, "environment-names")).Except(["PWD", "SHLVL", "_", "OLDPWD"]).ShouldBe(
        [
            "CLAUDE_CODE_DISABLE_AUTO_MEMORY", "CLAUDE_CODE_DISABLE_CLAUDE_MDS", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC", "CLAUDE_CODE_OAUTH_TOKEN",
            "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB", "CLAUDE_CONFIG_DIR", "DISABLE_ERROR_REPORTING", "DISABLE_TELEMETRY", "PATH",
        ]);
    }

    private ClaudeCodeProvider Provider() => new(
        new ClaudeCodeOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _bin + ":/usr/bin:/bin" },
            ProbeStateDirectory = Path.Combine(_root, "provider", "claude", "probe"),
            TempRoots = [Path.Combine(_root, "tmp")],

            // Short, so the test does not sit through the product's two and five seconds; their lengths are not what it is about.
            InterruptWait = TimeSpan.FromMilliseconds(200),
            ExitWait = TimeSpan.FromMilliseconds(300),

            // Long, and never sat through: this wait ends when the killed process is gone, however busy the machine.
            KillWait = TimeSpan.FromSeconds(60),
        },
        new SystemProcessLauncher(), TimeProvider.System, _log);

    private TurnRequest Request() => new()
    {
        RunId = new RunId("run-1"),
        Session = new NewSession(Guid.Parse(Recorded.Session)),
        UserMessage = "Hello",
        ModelAlias = "sonnet",
        WorkingDirectory = _scratch,
        ProviderStateDirectory = _state,
        Credential = ClaudeCredentialScheme.Token,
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
