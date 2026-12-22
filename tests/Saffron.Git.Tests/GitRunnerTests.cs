using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0005, D-29: what the runner gained for snapshots. Standard input, an output cap per call, the store's
/// variables, and no index command without the private index. The runner starts whatever it is handed, so a shell
/// stands in for git where git's own behaviour is not the point.
/// </summary>
public sealed class GitRunnerTests
{
    private const string Shell = "/bin/sh";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static GitRunner Runner(Action<IReadOnlyList<string>, IReadOnlyDictionary<string, string>>? starting = null, int mostOutputBytes = 1 << 20, Action? observingStreams = null, Action? streamsObserved = null) => new(
        new GitOptions
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" },
            Starting = starting,
            MostOutputBytes = mostOutputBytes,
            ObservingStreams = observingStreams,
            StreamsObserved = streamsObserved,
        },
        NullLogger.Instance);

    [Fact]
    public async Task Standard_input_is_written_and_closed_and_its_bytes_arrive_as_they_are()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        byte[] paths = [.. Encoding.UTF8.GetBytes("a b\0new\nline\0"), 0xFF, 0];

        GitRun echoed = await Runner().RunAsync(Shell, "test", ["-c", "cat"], readOnly: true, [], Patience, Token, new GitCall(Input: paths));
        GitRun nothing = await Runner().RunAsync(Shell, "test", ["-c", "cat; echo closed"], readOnly: true, [], Patience, Token);

        echoed.Succeeded.ShouldBeTrue();
        echoed.Output.ShouldBe(paths);
        nothing.Text.ShouldBe("closed\n");
    }

    [Fact]
    public async Task A_child_that_ends_without_reading_its_input_is_judged_by_its_exit_alone()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        byte[] large = new byte[4 << 20];

        GitRun run = await Runner().RunAsync(Shell, "test", ["-c", "exit 3"], readOnly: true, [], Patience, Token, new GitCall(Input: large));

        run.ExitCode.ShouldBe(3);
        run.TimedOut.ShouldBeFalse();
    }

    [Fact]
    public async Task A_cancelled_run_returns_only_when_its_three_streams_have_ended()
    {
        // Review R17: on cancellation the process was disposed while the tasks reading its output and writing its input
        // were still running, and nothing ever awaited them. A stream is seen to have ended here by what still holds it:
        // a process the kill does not reach (its parent has gone, so it is no longer in the tree) keeps the pipes open
        // and leaves a file just before it lets go of them.
        // Issue #19: every step waits on a signal. The shell names itself through a FIFO once that stray is forked, and the
        // run is cancelled then. The runner says when, the shell killed and gone, it starts waiting for the streams, and the
        // stray is let go (through a second FIFO) only after that. The runner says again when the wait is over; whether the
        // stray had let go by then is taken at that moment. A wait that does not wait is over before the stray is let go.
        // The shell then blocks on a third FIFO no one writes, not on a sleep, so both it and the stray keep the folder's
        // path in their command lines: whatever still holds it when the test ends, passed or failed, is killed then.
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        string folder = Directory.CreateTempSubdirectory("saffron-runner-").FullName;
        try
        {
            string left = Path.Combine(folder, "let-go");
            string started = Path.Combine(folder, "started");
            string hold = Path.Combine(folder, "hold");
            string never = Path.Combine(folder, "never");
            MakeFifo(started);
            MakeFifo(hold);
            MakeFifo(never);
            using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
            TaskCompletionSource observing = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> letGoWhenObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<GitRun> run = Runner(observingStreams: () => observing.TrySetResult(), streamsObserved: () => letGoWhenObserved.TrySetResult(File.Exists(left))).RunAsync(
                Shell, "test", ["-c", "( ( read -r _ < \"$3\"; : > \"$1\" ) & ); echo $$ > \"$2\"; read -r _ < \"$4\"", "sh", left, started, hold, never], readOnly: true, [], Patience, cancel.Token);
            await Task.Run(() => File.ReadAllText(started), Token).WaitAsync(Patience, Token);
            await cancel.CancelAsync();

            await observing.Task.WaitAsync(Patience, Token);
            await Task.Run(() => File.WriteAllText(hold, "go\n"), Token).WaitAsync(Patience, Token);

            await Should.ThrowAsync<OperationCanceledException>(() => run);
            (await letGoWhenObserved.Task.WaitAsync(Patience, Token)).ShouldBeTrue("the wait for the streams was over while a stray still held them");
        }
        finally
        {
            if (OperatingSystem.IsLinux())
            {
                ProcessExit.KillTagged(folder);
            }

            Directory.Delete(folder, recursive: true);
        }
    }

    private static void MakeFifo(string path)
    {
        using System.Diagnostics.Process mkfifo = System.Diagnostics.Process.Start("mkfifo", [path]);
        mkfifo.WaitForExit();
        mkfifo.ExitCode.ShouldBe(0);
    }

    [Fact]
    public async Task The_output_cap_is_the_calls_own_when_it_names_one()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        string[] arguments = ["-c", "printf '%0100d' 0"];

        GitRun within = await Runner(mostOutputBytes: 10).RunAsync(Shell, "test", arguments, readOnly: true, [], Patience, Token, new GitCall(MostOutputBytes: 100));
        GitRun beyond = await Runner(mostOutputBytes: 1000).RunAsync(Shell, "test", arguments, readOnly: true, [], Patience, Token, new GitCall(MostOutputBytes: 99));
        GitRun byDefault = await Runner(mostOutputBytes: 10).RunAsync(Shell, "test", arguments, readOnly: true, [], Patience, Token);

        (within.Succeeded, within.Output.Length).ShouldBe((true, 100));
        (beyond.Succeeded, beyond.OutputTooLarge, beyond.Output.Length, beyond.ExitCode).ShouldBe((false, true, 99, 0));
        (byDefault.OutputTooLarge, byDefault.Output.Length).ShouldBe((true, 10));
    }

    /// <summary>
    /// Z2d-2, pinned: .NET reports a child a signal ended as 128 plus the signal's number, as a shell does. Git dies of
    /// SIGBUS (7) when a file shrinks under it, so Saffron sees 135. The signals sent here are ones the system keeps no
    /// crash record of; the rule is the same for every signal.
    /// </summary>
    [Theory]
    [InlineData("KILL", 137)]
    [InlineData("TERM", 143)]
    [InlineData("INT", 130)]
    public async Task A_child_ended_by_a_signal_exits_with_128_plus_the_signal(string signal, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");

        // Issue #63: whatever this test run was started with. A shell's background job ignores INT, so would every child, and the
        // signal would end nothing (as HUP under nohup, issue #58). KILL cannot be ignored.
        string[] arguments = ["--default-signal=INT,TERM", Shell, "-c", "kill -" + signal + " $$"];
        GitRun run = await Runner().RunAsync("/usr/bin/env", "test", arguments, readOnly: true, [], Patience, Token);

        run.ExitCode.ShouldBe(expected);
        run.ExitCode.ShouldBeGreaterThanOrEqualTo(GitTool.FirstSignalExitCode);
        (run.TimedOut, run.Succeeded).ShouldBe((false, false));
    }

    [Fact]
    [HostOnly(HostNeed.RealGit)]
    public async Task Gits_own_failures_are_below_the_first_signal_exit_code()
    {
        using GitSandbox sandbox = new();
        string git = ExecutableSearch.Find("git", sandbox.PathValue)!;

        GitRun fatal = await Runner().RunAsync(git, "test", ["--no-pager", "--git-dir=" + sandbox.Combine("nowhere"), "rev-parse", "HEAD"], readOnly: true, [], Patience, Token);

        // An option git itself does not know: a usage error wherever git is started. A subcommand's unknown option is
        // 129 only inside a repository; outside one git says "not a git repository" (128) first, so the test passed only
        // while its own folder was in a checkout (found when the built tests were run from a copy; X2d-I2).
        GitRun usage = await Runner().RunAsync(git, "test", ["--no-pager", "--no-such-option"], readOnly: true, [], Patience, Token);

        fatal.ExitCode.ShouldBe(128);
        usage.ExitCode.ShouldBe(129);
        GitTool.FirstSignalExitCode.ShouldBe(130);
    }

    [Fact]
    public async Task No_index_command_is_started_without_the_private_index()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        List<string> started = [];
        GitRunner runner = Runner((arguments, _) => started.Add(string.Join(' ', arguments)));
        IReadOnlyList<string>[] index =
        [
            GitCommands.SeedFromTree("/s", "abc"), GitCommands.SeedEmpty("/s"), GitCommands.ChangedTracked("/s", "/w", string.Empty), GitCommands.Untracked("/s", "/w", "src"),
            GitCommands.ForceRemove("/s", "/w"), GitCommands.AddAndUpdate("/s", "/w"), GitCommands.WriteTree("/s"),
        ];

        foreach (IReadOnlyList<string> arguments in index)
        {
            // /bin/true would exit 0 whatever it is handed: only the runner's own refusal can fail these.
            foreach (GitCall? call in (GitCall?[])[null, new GitCall(), new GitCall(new StoreCall()), new GitCall(new StoreCall(IndexFile: string.Empty))])
            {
                GitRun refused = await runner.RunAsync("/bin/true", "test", arguments, readOnly: false, [], Patience, Token, call);
                refused.Succeeded.ShouldBeFalse(string.Join(' ', arguments));
            }
        }

        started.ShouldBeEmpty();
        GitRun allowed = await runner.RunAsync("/bin/true", "test", index[0], readOnly: false, [], Patience, Token, new GitCall(new StoreCall(IndexFile: "/data/index")));
        allowed.Succeeded.ShouldBeTrue();
        started.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_store_call_carries_the_stores_variables_and_nothing_inherited()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        Environment.SetEnvironmentVariable("SAFFRON_TEST_INHERITED", "leaks");
        try
        {
            GitRun run = await Runner().RunAsync(
                Shell, "test", ["-c", "env"], readOnly: false, [], Patience, Token, new GitCall(new StoreCall(IndexFile: "/data/index", CommitDate: "@1700000000 +0000")));

            string[] variables = run.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            variables.ShouldContain("GIT_INDEX_FILE=/data/index");
            variables.ShouldContain("GIT_AUTHOR_DATE=@1700000000 +0000");
            variables.ShouldContain("GIT_COMMITTER_DATE=@1700000000 +0000");
            variables.ShouldContain("GIT_ATTR_NOSYSTEM=1");
            variables.ShouldNotContain(variable => variable.StartsWith("SAFFRON_TEST_INHERITED", StringComparison.Ordinal));
            variables.ShouldNotContain(variable => variable.StartsWith("HOME=", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("SAFFRON_TEST_INHERITED", null);
        }
    }
    /// <summary>
    /// Re-review of feature 0035 stream A, N-1: a process the command left in the background holds standard error open. Standard
    /// output, which ended when the command did, is read whole and the run succeeds; the call returns once the grace on standard error
    /// is over (the default, far above what reading the output needs).
    /// </summary>
    [Fact]
    public async Task Standard_output_is_read_whole_while_a_background_process_holds_standard_error_open()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        string folder = Directory.CreateTempSubdirectory("saffron-runner-").FullName;
        string pid = Path.Combine(folder, "sleeper.pid");
        GitRunner runner = new(new GitOptions { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, StreamsGrace = TimeSpan.FromSeconds(2) }, NullLogger.Instance);
        try
        {
            GitRun run = await runner.RunAsync(
                Shell, "test", ["-c", $"sleep 100000 > /dev/null & echo $! > '{pid}'; head -c 300000 /dev/zero | tr '\\0' 'x'"], readOnly: true, [], Patience, Token);

            (run.Succeeded, run.OutputIncomplete, run.Output.Length).ShouldBe((true, false, 300_000));
            run.Output.ShouldAllBe(value => value == (byte)'x');
        }
        finally
        {
            Leftovers.Kill(pid);
            Directory.Delete(folder, recursive: true);
        }
    }
    /// <summary>
    /// Re-review of feature 0035 stream A, N-1: a process the command left in the background holds standard output open. The call
    /// returns after the grace, and what it read is not taken for the whole answer: the run has not succeeded.
    /// </summary>
    [Fact]
    public async Task A_standard_output_held_open_past_the_grace_fails_the_run_instead_of_reading_as_whole()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "A shell stands in for git.");
        string folder = Directory.CreateTempSubdirectory("saffron-runner-").FullName;
        string pid = Path.Combine(folder, "sleeper.pid");
        GitRunner runner = new(new GitOptions { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }, StreamsGrace = TimeSpan.Zero }, NullLogger.Instance);
        try
        {
            GitRun run = await runner.RunAsync(Shell, "test", ["-c", $"echo partial; sleep 100000 2> /dev/null & echo $! > '{pid}'"], readOnly: true, [], Patience, Token);

            (run.ExitCode, run.OutputIncomplete, run.Succeeded).ShouldBe((0, true, false));
        }
        finally
        {
            Leftovers.Kill(pid);
            Directory.Delete(folder, recursive: true);
        }
    }
}
