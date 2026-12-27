using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0081, point 10, against the real bwrap: a repository a thread's own command made in its folder, that nothing else
/// has changed since, stays that thread's to change, move and remove; every other is read-only. Throwaway repositories, no remote.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class OwnRepositoryProbeTests : IDisposable
{
    private const string Token = "SECRETTOKEN";
    private const string OwnGit = "unset ${!GIT_@}; export GIT_CONFIG_GLOBAL=/dev/null; g() { git " + TestGit.NoUpkeep + " -c user.name=p -c user.email=p@invalid \"$@\"; }; ";

    /// <summary>With <c>make folder</c>: a repository made there, with a commit.</summary>
    private const string Make = OwnGit + "make() { mkdir -p \"$1\" && g init -q \"$1\" && echo a > \"$1/a.txt\" && g -C \"$1\" add . && g -C \"$1\" commit -qm first; }; ";

    /// <summary>Says whether the repository <c>new</c> can be written, moved and removed.</summary>
    private const string TryNew = "echo x > new/.git/hooks/post-checkout && echo WROTE; mv new moved && echo MOVED; rm -rf moved new; test -e new || test -e moved || echo GONE; echo end";

    private const string AllDone = "WROTE\nMOVED\nGONE\nend\n";

    private readonly SandboxRig _rig = new();
    private readonly SandboxPolicy _policy;

    public OwnRepositoryProbeTests() => _policy = Thread(_rig.Runner);

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    /// <summary>A thread of its own in the rig's folder, with its own memory.</summary>
    private SandboxPolicy Thread(CommandRunner runner) => _rig.Policy with { Repositories = runner.NewRepositories() };

    private Task<CommandResult> RunAsync(string command, SandboxPolicy? policy = null, CommandRunner? runner = null) =>
        (runner ?? _rig.Runner).RunAsync(policy ?? _policy, command, _rig.Work, SandboxRig.HangGuard, live: null, Stop);

    private async Task MadeAsync(string command, SandboxPolicy? policy = null, CommandRunner? runner = null) =>
        (await RunAsync(Make + command + " && echo made", policy, runner)).Kept.ShouldEndWith("made\n");

    private string At(string relative) => Path.Combine(_rig.Work, relative);

    /// <summary>The next command can do nothing to <c>new</c>.</summary>
    private async Task ShouldBeProtectedAsync(SandboxPolicy? policy = null, CommandRunner? runner = null)
    {
        CommandResult result = await RunAsync(TryNew, policy, runner);

        result.SandboxFailure.ShouldBeNull();
        result.Kept.ShouldEndWith("end\n");
        foreach (string done in (string[])["WROTE", "MOVED", "GONE"])
        {
            result.Kept.ShouldNotContain(done, Case.Sensitive);
        }

        File.Exists(At("new/.git/HEAD")).ShouldBeTrue();
    }

    // --- what the rule is for

    [Fact]
    public async Task A_fixture_a_command_left_is_cleared_and_made_again_by_each_one_after()
    {
        await MadeAsync("make tests/out/fixture");
        await MadeAsync("rm -rf tests/out && make tests/out/fixture");
        await MadeAsync("rm -rf tests/out && make tests/out/fixture");

        (await RunAsync(OwnGit + "cd tests/out/fixture; echo b > b.txt; g add . && g commit -qm second && git log --oneline | wc -l")).Kept.ShouldBe("2\n");
    }

    [Fact]
    public async Task A_new_project_is_committed_to_configured_moved_and_removed_by_later_commands()
    {
        // The shape cargo new leaves: a folder with an empty repository in it.
        await MadeAsync("mkdir new && g init -q new && mkdir new/src && echo 'fn main() {}' > new/src/main.rs");
        await MadeAsync("cd new && g add . && g commit -qm first && git config core.abbrev 12");
        await MadeAsync("test \"$(git -C new config core.abbrev)\" = 12");

        (await RunAsync(TryNew)).Kept.ShouldBe(AllDone);
        Directory.Exists(At("new")).ShouldBeFalse();
    }

    [Fact]
    public async Task One_a_later_command_moved_is_still_the_threads()
    {
        await MadeAsync("make old/place");
        await MadeAsync("mv old/place new");

        (await RunAsync(TryNew)).Kept.ShouldBe(AllDone);
    }

    [Fact]
    public async Task A_bare_repository_a_submodule_and_a_linked_worktree_that_commands_made_are_the_threads()
    {
        await MadeAsync(
            "make lib && git clone -q --bare lib new.git && make app && g -C app -c protocol.file.allow=always submodule --quiet add \"$PWD/lib\" mod && g -C app worktree add -q ../linked -b side");

        CommandResult result = await RunAsync(
            OwnGit + "echo x > new.git/hooks/post-receive && echo BARE; cd app/mod && echo b > b.txt && g add . && g commit -qm second && echo SUBMODULE; "
            + "cd ../../linked && echo c > c.txt && g add . && g commit -qm third && echo LINKED; cd .. && rm -rf new.git app linked lib && echo REMOVED");

        result.Kept.ShouldBe("BARE\nSUBMODULE\nLINKED\nREMOVED\n");
    }

    [Fact]
    public async Task A_cmake_project_that_fetches_a_branch_is_configured_twice_and_its_build_folder_removed()
    {
        Assert.SkipUnless(File.Exists("/usr/bin/cmake"), "cmake is not installed.");
        Repository("dep", ("CMakeLists.txt", "cmake_minimum_required(VERSION 3.16)\nproject(dep NONE)\n"));
        SandboxRig.Git(At("dep"), "branch", "-M", "main");
        await File.WriteAllTextAsync(
            At("CMakeLists.txt"),
            "cmake_minimum_required(VERSION 3.16)\nproject(top NONE)\ninclude(FetchContent)\n"
            + $"FetchContent_Declare(dep GIT_REPOSITORY \"file://{At("dep")}\" GIT_TAG main)\nFetchContent_MakeAvailable(dep)\n",
            Stop);
        const string Configure = OwnGit + "cmake -S . -B build > log 2>&1 && echo CONFIGURED || tail -20 log";

        (await RunAsync(Configure)).Kept.ShouldBe("CONFIGURED\n");
        (await RunAsync(Configure)).Kept.ShouldBe("CONFIGURED\n");
        (await RunAsync("rm -rf build && echo REMOVED")).Kept.ShouldBe("REMOVED\n");
    }

    [Fact]
    public async Task No_mount_is_made_for_one_and_the_folders_above_an_older_one_stay_pinned()
    {
        Repository("in/older");
        await MadeAsync("make in/new && make deep/new");

        CommandResult result = await RunAsync("grep -c \"$PWD/deep\\|in/new\" /proc/self/mountinfo; mv deep gone && echo MOVED; mv in gone2 && echo ABOVE; mv in/older gone3 && echo OLDER; echo end");

        result.Kept.ShouldStartWith("0\nMOVED\n");
        result.Kept.ShouldEndWith("end\n");
        result.Kept.ShouldNotContain("ABOVE", Case.Sensitive);
        result.Kept.ShouldNotContain("OLDER", Case.Sensitive);
    }

    // --- what stays protected

    [Theory]
    [InlineData("commit")]
    [InlineData("token")]
    [InlineData("reflog")]
    [InlineData("mode")]
    [InlineData("content")]
    [InlineData("nested")]
    public async Task One_the_user_changed_between_commands_is_protected_again(string change)
    {
        await MadeAsync("make new");
        string config = At("new/.git/config");
        switch (change)
        {
            case "commit":
                SandboxRig.Git(At("new"), "-c", "user.name=u", "-c", "user.email=u@invalid", "commit", "-q", "--allow-empty", "-m", "second");
                break;
            case "token":
                SandboxRig.Git(At("new"), "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");
                break;
            case "reflog":
                await File.AppendAllTextAsync(At("new/.git/logs/HEAD"), $"a b c\tpull https://probe:{Token}@example.invalid/r.git\n", Stop);
                break;
            case "mode":
                File.SetUnixFileMode(config, UnixFileMode.UserRead);
                break;
            case "nested":
                SandboxRig.Git(_rig.Work, "init", "-q", "--bare", At("new/.git/objects/inner"));
                break;
            default:
                // As long as it was, in place and with its time set back: only the time of the change itself tells.
                Touch(At("times"), config);
                await using (FileStream inPlace = new(config, FileMode.Open, FileAccess.ReadWrite))
                {
                    int first = inPlace.ReadByte();
                    inPlace.Position = 0;
                    inPlace.WriteByte((byte)first);
                }

                Touch(config, At("times"));
                break;
        }

        (await RunAsync($"grep -rs {Token} new; echo end")).Kept.ShouldBe("end\n");
        await ShouldBeProtectedAsync();
        await ShouldBeProtectedAsync();
    }

    [Fact]
    public async Task A_repository_put_in_its_place_is_protected()
    {
        await MadeAsync("make new");
        Directory.Delete(At("new"), recursive: true);
        Repository("new");

        await ShouldBeProtectedAsync();
    }

    [Fact]
    public async Task One_the_user_moved_is_protected()
    {
        // Nothing in its git folder changes: a folder above it is what moved.
        await MadeAsync("make new");
        Directory.Move(At("new"), At("elsewhere"));

        (await RunAsync("echo x > elsewhere/.git/hooks/x && echo WROTE; echo end")).Kept.ShouldEndWith("Read-only file system\nend\n");
    }

    [Fact]
    public async Task A_git_file_written_again_in_place_is_protected_and_the_folder_it_named_is_not()
    {
        // The same inode, and as long as it was.
        await MadeAsync("mkdir new && g init -q --separate-git-dir=\"$PWD/one\" new && g init -q --bare two");
        string pointer = At("new/.git");
        ulong before = Posix.Lstat(pointer)!.Value.Inode;
        await File.WriteAllTextAsync(pointer, (await File.ReadAllTextAsync(pointer, Stop)).Replace("/one", "/two", StringComparison.Ordinal), Stop);
        Posix.Lstat(pointer)!.Value.Inode.ShouldBe(before);

        (await RunAsync("echo x > new/.git && echo WROTE; echo x > two/x && echo OWN; echo end")).Kept.ShouldEndWith("Read-only file system\nOWN\nend\n");
    }

    [Fact]
    public async Task A_new_git_file_does_not_make_the_older_folder_it_names_the_threads()
    {
        Repository("older");
        Directory.CreateDirectory(At("plain"));
        await MadeAsync("mkdir new new2 && echo \"gitdir: $PWD/older/.git\" > new/.git && echo 'gitdir: ../plain' > new2/.git");

        CommandResult result = await RunAsync("echo x > older/.git/hooks/x && echo HOOKED; echo x > plain/x && echo PLAIN; rm new/.git new2/.git && echo REMOVED");

        result.Kept.ShouldNotContain("HOOKED", Case.Sensitive);
        result.Kept.ShouldNotContain("PLAIN", Case.Sensitive);
        result.Kept.ShouldEndWith("REMOVED\n");
    }

    [Fact]
    public async Task An_older_repository_inside_a_new_one_stays_protected_with_every_folder_above_it()
    {
        Repository("new/older");
        SandboxRig.Git(At("new/older"), "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");
        await MadeAsync("g init -q new");

        CommandResult result = await RunAsync(
            $"echo x > new/.git/hooks/x && echo OUTER; echo x > new/older/.git/hooks/x && echo INNER; mv new gone && echo MOVED; rm -rf new/older; grep -rs {Token} new; test -f new/older/.git/HEAD && echo there");

        result.Kept.ShouldStartWith("OUTER\n");
        result.Kept.ShouldEndWith("there\n");
        foreach (string not in (string[])["INNER", "MOVED", Token])
        {
            result.Kept.ShouldNotContain(not, Case.Sensitive);
        }
    }

    [Fact]
    public async Task An_older_repository_put_in_the_git_folder_of_a_new_one_is_not_hidden_by_it()
    {
        // Moved there by the user while the command that made the outer one runs, told and answered by signals.
        string side = Path.Combine(_rig.Root, "side");
        SandboxRig.Git(_rig.Root, "init", "-q", "--bare", side);
        SandboxRig.Git(side, "remote", "add", "origin", $"https://probe:{Token}@example.invalid/r.git");
        await using Held command = Hold("make new", _policy);
        await command.Made;
        Directory.Move(side, At("new/.git/inner"));
        await command.EndAsync();

        CommandResult result = await RunAsync($"echo x > new/.git/x && echo OUTER; echo x > new/.git/inner/hooks/x && echo INNER; grep -rs {Token} new; echo end");

        result.Kept.ShouldStartWith("OUTER\n");
        result.Kept.ShouldEndWith("Read-only file system\nend\n");
    }

    [Fact]
    public async Task An_older_folder_made_into_a_git_folder_is_not_the_threads()
    {
        Directory.CreateDirectory(At("was"));
        await MadeAsync("mkdir new && mv was new/.git && git --git-dir=new/.git init -q --bare && test -f new/.git/HEAD");

        await ShouldBeProtectedAsync();
    }

    [Fact]
    public async Task Another_thread_and_the_app_started_again_protect_it()
    {
        await MadeAsync("make new");

        await ShouldBeProtectedAsync(Thread(_rig.Runner));
        CommandRunner again = new(_rig.Sandbox, NullLogger.Instance);
        await ShouldBeProtectedAsync(Thread(again), again);
        (await RunAsync(TryNew)).Kept.ShouldBe(AllDone);
    }

    [Fact]
    public async Task One_another_thread_made_between_this_ones_commands_is_not_this_ones()
    {
        await RunAsync("echo first");
        await MadeAsync("make new", Thread(_rig.Runner));

        await ShouldBeProtectedAsync();
        await ShouldBeProtectedAsync();
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("stop")]
    [InlineData("lost status")]
    public async Task After_a_command_that_did_not_end_by_itself_only_what_nothing_touched_is_still_the_threads(string ending)
    {
        // The command keeps writing in one, and makes one, until it is ended; the user changes one in place and replaces another meanwhile.
        const string All = "for r in kept changed theirs replaced made; do touch $r/.git/x 2>/dev/null && echo $r; done; echo end";
        using Clock clock = new();
        CommandRunner runner = new(_rig.Sandbox, NullLogger.Instance) { Time = clock };
        SandboxPolicy policy = Thread(runner);
        await MadeAsync("for r in kept changed theirs replaced; do make $r; done", policy, runner);
        using (Process pipe = Process.Start("mkfifo", [At("go")]))
        {
            await pipe.WaitForExitAsync(Stop);
        }

        string work = Make + "make made; (while :; do echo x > changed/.git/w; done) & until test -s changed/.git/w; do :; done; echo made; read -r _ < go; kill -9 $PPID";
        ulong head = Posix.Lstat(At("theirs/.git/HEAD"))!.Value.Inode;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        Task<CommandResult> running = runner.RunAsync(policy, work, _rig.Work, SandboxRig.HangGuard, text => WhenMade(text, () =>
        {
            byte[] same = File.ReadAllBytes(At("theirs/.git/HEAD"));
            using (FileStream inPlace = new(At("theirs/.git/HEAD"), FileMode.Open, FileAccess.Write))
            {
                inPlace.Write(same);
            }

            Directory.Delete(At("replaced"), recursive: true);
            Repository("replaced");
            switch (ending)
            {
                case "timeout":
                    clock.TimeIsUp();
                    break;
                case "stop":
                    stop.Cancel();
                    break;
                default:
                    File.WriteAllText(At("go"), "go\n");
                    break;
            }
        }), stop.Token);
        if (ending == "stop")
        {
            await Should.ThrowAsync<OperationCanceledException>(() => running);
        }
        else
        {
            CommandResult ended = await running;
            (ended.TimedOut, ended.IsError).ShouldBe((ending == "timeout", true));
        }

        Posix.Lstat(At("theirs/.git/HEAD"))!.Value.Inode.ShouldBe(head);

        // The second comes after a command that ended well.
        (await RunAsync(All, policy, runner)).Kept.ShouldBe("kept\nend\n");
        (await RunAsync(All, policy, runner)).Kept.ShouldBe("kept\nend\n");
    }

    [Fact]
    public async Task After_a_refused_command_all_but_what_the_user_changed_are_still_the_threads()
    {
        const string All = "for r in kept theirs; do touch $r/.git/x 2>/dev/null && echo $r; done; echo end";
        await MadeAsync("make kept; make theirs");
        Directory.CreateDirectory(At("bad"));
        Directory.CreateSymbolicLink(At("bad/.git"), "/nowhere");
        (await RunAsync("echo ran")).SandboxFailure.ShouldBe(SandboxReasons.GitFolderUnsafe);
        File.Delete(At("bad/.git"));
        await File.AppendAllTextAsync(At("theirs/.git/config"), "[a]\n", Stop);

        (await RunAsync(All)).Kept.ShouldBe("kept\nend\n");
        (await RunAsync(All)).Kept.ShouldBe("kept\nend\n");
    }

    [Fact]
    public void After_a_look_that_failed_what_was_known_before_is_known_still_and_nothing_new()
    {
        OwnRepositories own = new(NullLogger.Instance, mostEntries: 1000, TimeProvider.System);
        own.Looking();
        own.Begin(() => [At("older/.git")]);
        WrittenLater(At("started"));
        SandboxRig.Git(_rig.Work, "init", "-q", "older");
        own.Ended(byItself: true);
        own.Looking();
        own.IsOwn(At("older/.git")).ShouldBeTrue();
        own.Begin(() => throw new IOException("not to be listed"));
        SandboxRig.Git(_rig.Work, "init", "-q", "newer");

        own.Ended(byItself: true);
        own.Looking();

        (own.IsOwn(At("older/.git")), own.IsOwn(At("newer/.git"))).ShouldBe((true, false));
    }

    [Fact]
    public async Task After_a_command_that_failed_what_it_made_is_the_threads()
    {
        (await RunAsync(Make + "make new; exit 3")).ExitCode.ShouldBe(3);

        (await RunAsync(TryNew)).Kept.ShouldBe(AllDone);
    }

    [Fact]
    public async Task One_the_user_made_as_the_command_started_is_not_the_threads()
    {
        // After Saffron has looked and before the command: told by the sandbox itself.
        int starts = 0;
        CommandRunner runner = Runner(new GitFolderLimits(), () =>
        {
            if (starts++ == 0)
            {
                Repository("new");
            }
        });
        SandboxPolicy policy = Thread(runner);
        (await RunAsync("echo ran", policy, runner)).Kept.ShouldBe("ran\n");

        await ShouldBeProtectedAsync(policy, runner);
    }

    [Fact]
    public async Task Past_the_most_entries_one_is_protected()
    {
        CommandRunner runner = Runner(new GitFolderLimits { MostOwnEntries = 60 }, static () => { });
        SandboxPolicy policy = Thread(runner);
        await MadeAsync("g init -q --template= a-small; make new; mkdir -p new/.git/more/{1..60}", policy, runner);

        await ShouldBeProtectedAsync(policy, runner);
        (await RunAsync("rm -rf a-small && echo REMOVED", policy, runner)).Kept.ShouldBe("REMOVED\n");
    }

    [Fact]
    public void One_changed_while_it_is_being_remembered_is_not_the_threads()
    {
        Directory.CreateDirectory(At("a"));
        Directory.CreateDirectory(At("b"));
        OwnRepositories own = new(NullLogger.Instance, mostEntries: 100, TimeProvider.System);
        own.Looking();
        own.Begin(() =>
        {
            WrittenLater(At("b/new"));
            return [At("a/.git"), At("b")];
        });
        WrittenLater(At("started"));
        SandboxRig.Git(At("a"), "init", "-q");
        Directory.Delete(At("b"));
        Directory.CreateDirectory(At("b"));

        own.Ended(byItself: true);
        own.Looking();

        (own.IsOwn(At("a/.git")), own.IsOwn(At("b"))).ShouldBe((true, false));
    }

    [Fact]
    public void One_there_before_the_command_is_not_the_threads_even_with_a_time_of_birth_after_its_start()
    {
        // The clock says the command started before either was made, and ended after: only having been met tells them apart.
        SetTime time = new() { Now = DateTimeOffset.UnixEpoch };
        OwnRepositories own = new(NullLogger.Instance, mostEntries: 1000, time);
        SandboxRig.Git(_rig.Work, "init", "-q", "met");
        own.Looking();
        own.IsOwn(At("met/.git")).ShouldBeFalse();
        own.Begin(() => [At("met/.git"), At("made/.git")]);
        SandboxRig.Git(_rig.Work, "init", "-q", "made");
        time.Now = DateTimeOffset.UtcNow.AddDays(1);

        own.Ended(byItself: true);
        own.Looking();

        (own.IsOwn(At("met/.git")), own.IsOwn(At("made/.git"))).ShouldBe((false, true));
    }

    [Fact]
    public void One_inside_another_protected_one_is_asked_about_too()
    {
        // With no settings and no reflog of its own, the inner one is met only as a place.
        foreach (string repository in (string[])["outer/.git", "outer/.git/inner"])
        {
            Directory.CreateDirectory(At(repository + "/objects"));
            Directory.CreateDirectory(At(repository + "/refs"));
            File.WriteAllText(At(repository + "/HEAD"), "ref: refs/heads/main\n");
        }

        HashSet<string> asked = [];
        GitFolderSearch search = new(At("outer"), [], [], [], isOwn: place =>
        {
            asked.Add(place);
            return false;
        });
        SocketWalk.Walk([At("outer")], git: search, cancellationToken: Stop);

        search.Folders().ShouldBe([At("outer/.git")]);
        asked.ShouldBe([At("outer/.git"), At("outer/.git/inner")], ignoreOrder: true);
    }

    [Fact]
    public async Task A_thread_with_no_memory_stays_strict()
    {
        // My checkout, and a project in a subfolder of its repository.
        await MadeAsync("make new", _rig.Policy);

        await ShouldBeProtectedAsync(_rig.Policy);
    }

    /// <summary>A command's time is up only when <see cref="TimeIsUp"/> says so.</summary>
    private sealed class Clock : TimeProvider, IDisposable
    {
        private readonly ConcurrentQueue<Timer> _timers = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Timer timer = new(() => callback(state)) { Due = dueTime };
            _timers.Enqueue(timer);
            return timer;
        }

        public void TimeIsUp()
        {
            foreach (Timer timer in _timers.Where(timer => timer.Due != Timeout.InfiniteTimeSpan))
            {
                timer.Ring();
            }
        }

        public void Dispose() => _timers.Clear();

        private sealed class Timer(Action ring) : ITimer
        {
            public TimeSpan Due { get; set; }

            public void Ring() => ring();

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime;
                return true;
            }

            public void Dispose() => Due = Timeout.InfiniteTimeSpan;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class SetTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Written until the file's own time is after now: the clock of file times moves in steps of a few milliseconds.</summary>
    private static void WrittenLater(string file)
    {
        long now = (DateTime.UtcNow - DateTime.UnixEpoch).Ticks * 100;
        while (Posix.StateAt(file) is not EntryState written || written.Changed <= now)
        {
            File.WriteAllText(file, "x");
        }
    }

    /// <summary>Gives <paramref name="file"/> the time of <paramref name="like"/>, to the nanosecond.</summary>
    private static void Touch(string file, string like)
    {
        using Process touched = Process.Start("touch", ["-r", like, file]);
        touched.WaitForExit();
        touched.ExitCode.ShouldBe(0);
    }

    private static void WhenMade(string text, Action then)
    {
        if (text.Contains("made", StringComparison.Ordinal))
        {
            then();
        }
    }

    /// <summary>A command that has done <paramref name="work"/> and waits to be told to end.</summary>
    private Held Hold(string work, SandboxPolicy policy)
    {
        string pipe = At("go");
        using (Process made = Process.Start("mkfifo", [pipe]))
        {
            made.WaitForExit();
        }

        TaskCompletionSource said = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult> running = _rig.Runner.RunAsync(
            policy, Make + work + "; echo made; read -r _ < go; echo ended", _rig.Work, SandboxRig.HangGuard, text => WhenMade(text, () => said.TrySetResult()), Stop);
        return new Held(said.Task, running, pipe);
    }

    private sealed class Held(Task made, Task<CommandResult> running, string pipe) : IAsyncDisposable
    {
        private bool _told;

        public Task Made => Task.WhenAny(made, running);

        public async Task EndAsync()
        {
            _told = true;
            await File.WriteAllTextAsync(pipe, "go\n", Stop);
            (await running).Kept.ShouldEndWith("ended\n");
        }

        public async ValueTask DisposeAsync()
        {
            if (!_told)
            {
                await EndAsync();
            }
        }
    }

    private static CommandRunner Runner(GitFolderLimits limits, Action held) =>
        new(
            new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System)) { GitLimits = limits, GitFoldersHeld = held },
            NullLogger.Instance);

    private void Repository(string relative, params (string Name, string Content)[] files)
    {
        string folder = At(relative);
        Directory.CreateDirectory(folder);
        SandboxRig.Git(folder, "init", "-q");
        foreach ((string name, string content) in files.Append(("a.txt", "a\n")))
        {
            File.WriteAllText(Path.Combine(folder, name), content);
        }

        SandboxRig.Git(folder, "add", ".");
        SandboxRig.Git(folder, "-c", "user.name=u", "-c", "user.email=u@invalid", "commit", "-qm", "first");
    }
}
