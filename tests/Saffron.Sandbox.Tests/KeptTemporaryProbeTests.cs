using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0055, AC-12 to AC-16, against the real bwrap: the <c>/tmp</c> a thread's agents share, what is made of what a command left there, and who sees nothing of it.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class KeptTemporaryProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();
    private readonly CapturingLogger<LinuxCommandSandbox> _log = new();
    private readonly string _root;
    private readonly string _folder;

    public KeptTemporaryProbeTests()
    {
        _root = Path.Combine(_rig.Data, "tmp");
        _folder = Path.Combine(_root, "t1");
    }

    public void Dispose() => _rig.Dispose();

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private LinuxCommandSandbox Sandbox(TemporaryLimits? limits = null, TimeProvider? time = null) =>
        new(_log, TestRunner.Sources(HostSocketSources.System), Landlock.Abi, SandboxRig.BuiltAppWrapper.Value) { TemporaryLimits = limits ?? new(), Time = time ?? TimeProvider.System };

    private Task<CommandResult> RunAsync(ICommandSandbox sandbox, ThreadTemporary? kept, string command, bool network = false, CancellationToken? stop = null, Action<string>? live = null) =>
        new CommandRunner(sandbox, NullLogger.Instance).RunAsync(
            _rig.Policy with { Temporary = kept, Network = network }, command, _rig.Work, TimeSpan.FromSeconds(60), live, stop ?? Stop);

    private async Task<string> KeptAsync(ICommandSandbox sandbox, ThreadTemporary? kept, string command, bool network = false) =>
        Ran(await RunAsync(sandbox, kept, command, network));

    /// <summary>What a command that ran and ended with 0 gave; else the test says why it did not: the refusal, with what the user's row says of it, or the exit and the output.</summary>
    private static string Ran(CommandResult result)
    {
        (result.SandboxFailure, result.TimedOut, result.ExitCode).ShouldBe((null, false, 0), result.ForUserOnly ?? result.ForModel);
        return result.Kept;
    }

    private const string Look = "ls -A /tmp; cat /tmp/note 2>/dev/null; echo end";

    [Fact]
    public async Task What_a_command_leaves_in_tmp_is_there_for_the_threads_next_and_for_nobody_else()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        ThreadTemporary other = sandbox.NewTemporary(Path.Combine(_root, "t2"));

        (await KeptAsync(sandbox, kept, "echo mine > /tmp/note; mkdir /tmp/deep; printf '#!/bin/sh\\necho ran\\n' > /tmp/deep/p; chmod +x /tmp/deep/p; stat -c '%a %U' /tmp")).ShouldBe("700 " + Environment.UserName + "\n");

        // A check, a run step and a self-test have none asked for: they see an empty one, and what they leave in theirs changes nothing.
        (await KeptAsync(sandbox, null, Look + "; echo check > /tmp/note")).ShouldBe("end\n");
        (await KeptAsync(sandbox, null, Look + "; echo sent > /tmp/note", network: true)).ShouldBe("end\n");
        (await KeptAsync(sandbox, other, Look)).ShouldBe("end\n");
        (await KeptAsync(sandbox, kept, Look + "; /tmp/deep/p")).ShouldBe("deep\nnote\nmine\nend\nran\n");

        // Another run of the app: a new sandbox, over the folder an earlier one left.
        LinuxCommandSandbox again = Sandbox();
        (await KeptAsync(again, again.NewTemporary(_folder), Look)).ShouldBe("end\n");
        await again.Temporaries.Deleted;
        (kept.Without, kept.TakeReplaced(), other.TakeReplaced()).ShouldBe((null, null, null));
        Directory.GetFileSystemEntries(_root).Order().ShouldBe([_folder, Path.Combine(_root, "t2")]);
        (File.GetUnixFileMode(_root), File.GetUnixFileMode(_folder)).ShouldBe((UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
    }

    /// <summary>Its own folder in Saffron's data folder is as hidden from the command given it as from every other.</summary>
    [Fact]
    public async Task No_command_sees_the_folder_at_its_own_path_and_it_is_never_the_computers_tmp()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        string marker = Path.Combine(Path.GetTempPath(), "saffron-marker-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(marker, "the computer's", Stop);
        try
        {
            string seen = await KeptAsync(sandbox, sandbox.NewTemporary(_folder), $"ls '{_folder}' '{marker}' 2>/dev/null; touch /tmp/mine; echo end");

            seen.ShouldBe("end\n");
            File.Exists(Path.Combine(Path.GetTempPath(), "mine")).ShouldBeFalse();
        }
        finally
        {
            File.Delete(marker);
        }
    }

    public static TheoryData<string, string, TemporaryNote?> Left => new()
    {
        { "python3 -c 'import socket; s = socket.socket(socket.AF_UNIX); s.bind(\"/tmp/s\"); s.listen(1)'", "", null },
        { "mkfifo /tmp/p /tmp/a b 2>/dev/null; rm -f b", "", null },
        { "mkdir /tmp/c; touch /tmp/c/x; chmod 000 /tmp/c", "", TemporaryNote.ReplacedUnreadable },
        { "mkdir /tmp/c; mkfifo /tmp/c/x; chmod 500 /tmp/c", "", TemporaryNote.ReplacedUnreadable },
        { "touch /tmp/x; chmod 000 /tmp", "x\n", null },
        { "touch /tmp/x; chmod 000 /tmp/x", "x\n", null },
        { "touch /tmp/x; chmod 6777 /tmp /tmp/x; mkdir /tmp/d; chmod 2755 /tmp/d", "d\nx\n", null },
        { "i=0; while [ $i -lt 60 ]; do : > /tmp/$i; i=$((i+1)); done", "", TemporaryNote.ReplacedTooMuch },
        { "cd /tmp; i=0; while [ $i -lt 40 ]; do mkdir d; cd d; i=$((i+1)); done", "", TemporaryNote.ReplacedTooMuch },
        { "touch \"$(printf '/tmp/n\\377')\"", "'n'$'\\377'\n", null },
        { "git init -q /tmp/r; truncate -s 2G /tmp/r/.git/config", "r\n", null },
        { "git init -q /tmp/r; ln -sf /dev/zero /tmp/r/.git/config; ln -s /tmp/r/.git /tmp/r/linked", "r\n", null },
        { "truncate -s 3G /tmp/x", "", TemporaryNote.ReplacedTooMuch },
        { "truncate -s 2G /tmp/x; echo a > /tmp/y", "", TemporaryNote.ReplacedTooMuch },
        { "truncate -s 8E /tmp/x 2>/dev/null || truncate -s 15T /tmp/x; truncate -s 15T /tmp/y", "", TemporaryNote.ReplacedTooMuch },
        { "truncate -s 1500M /tmp/x; ln /tmp/x /tmp/y", "x\ny\n", null },
        { "ln -s \"$HOME\" /tmp/h; ln -s / /tmp/r; ln -s nothing /tmp/n", "h\nn\nr\n", null },
    };

    /// <summary>Nothing left there may refuse the thread's next command, and what may not stay is gone for it.</summary>
    [Theory]
    [MemberData(nameof(Left))]
    public async Task Whatever_is_left_there_the_next_command_runs(string command, string stays, TemporaryNote? replaced)
    {
        Assert.SkipWhen(command.StartsWith("python3", StringComparison.Ordinal) && !File.Exists("/usr/bin/python3"), "python3 is not installed.");
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostEntries = 50, MostDepth = 32 });
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        await KeptAsync(sandbox, kept, "[ -z \"$(ls -A /tmp)\" ] && git --version");

        CommandResult left = await RunAsync(sandbox, kept, command + "; echo left");
        TemporaryNote? why = kept.TakeReplaced();
        string next = await KeptAsync(sandbox, kept, "ls -A --quoting-style=shell-escape /tmp; find /tmp -perm /6000; stat -c %a /tmp; echo ran > /tmp/after; cat /tmp/after");

        Ran(left).ShouldEndWith("left\n");
        (next, why, kept.TakeReplaced()).ShouldBe((stays + "700\nran\n", replaced, null));
        await sandbox.Temporaries.Deleted;
        Directory.GetFileSystemEntries(_root).ShouldBe([_folder]);
    }

    [Fact]
    public async Task What_takes_too_long_to_look_through_is_replaced()
    {
        LinuxCommandSandbox sandbox = Sandbox(time: new Slow());
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        await KeptAsync(sandbox, kept, "touch /tmp/a /tmp/b /tmp/c /tmp/d");

        kept.TakeReplaced().ShouldBe(TemporaryNote.ReplacedTooMuch);
        (await KeptAsync(sandbox, kept, Look)).ShouldBe("end\n");
    }

    [Fact]
    public async Task What_takes_too_much_room_on_disk_is_replaced()
    {
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostBytes = 1024 * 1024 });
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        await KeptAsync(sandbox, kept, "head -c 900000 /dev/zero > /tmp/a");
        kept.TakeReplaced().ShouldBeNull();
        await KeptAsync(sandbox, kept, "head -c 900000 /dev/urandom > /tmp/b");

        kept.TakeReplaced().ShouldBe(TemporaryNote.ReplacedTooMuch);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_folder_a_process_may_still_write_in_is_replaced_and_gone_after_the_next_start(bool isStopped)
    {
        Assert.SkipUnless(File.Exists("/usr/bin/nsenter"), "nsenter is not installed.");
        LinuxCommandSandbox sandbox = new(_log, TestRunner.Sources(HostSocketSources.System)) { LeftoversWait = TimeSpan.Zero };
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string tag = "held-" + Guid.NewGuid().ToString("N");
        string pipe = Path.Combine(_rig.Work, "go");
        using (Process made = Process.Start("mkfifo", [pipe]))
        {
            await made.WaitForExitAsync(Stop);
        }

        Task<CommandResult> running = RunAsync(sandbox, kept, $": {tag}; echo old > /tmp/note; echo started; read -r _ < go", stop: stop.Token, live: _ => started.TrySetResult());
        await (await Task.WhenAny(started.Task, running));
        using (HeldSandbox inside = await HeldSandbox.EnterAsync(tag, Stop))
        {
            if (isStopped)
            {
                await stop.CancelAsync();
                await Should.ThrowAsync<OperationCanceledException>(() => running);
            }
            else
            {
                await File.WriteAllTextAsync(pipe, "go\n", Stop);
                (await running).ExitCode.ShouldBe(0);
            }

            inside.IsThere.ShouldBeTrue();
            LinuxCommandSandbox next = sandbox;
            (await KeptAsync(next, kept, Look + "; echo new > /tmp/note")).ShouldBe("end\n");
            (await KeptAsync(next, null, Look)).ShouldBe("end\n");
            kept.TakeReplaced().ShouldBe(TemporaryNote.ReplacedNotEnded);
        }

        LinuxCommandSandbox again = Sandbox();
        await again.SweepTemporaries(_root);
        Directory.GetFileSystemEntries(_root).ShouldBeEmpty();
    }

    /// <summary>A stopped command whose processes are known to have ended leaves what it wrote, as one that ended by itself does.</summary>
    [Fact]
    public async Task What_a_stopped_command_wrote_is_kept_when_all_of_it_ended()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);

        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync(sandbox, kept, "echo half > /tmp/note; echo started; exec sleep infinity", stop: stop.Token, live: _ => stop.Cancel()));

        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced()).ShouldBe(("note\nhalf\nend\n", null));
    }

    [Fact]
    public async Task A_link_out_of_it_is_neither_a_way_out_nor_followed_and_no_hard_link_crosses_it()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        string precious = Path.Combine(_rig.Data, "precious");
        Directory.CreateDirectory(precious);
        await File.WriteAllTextAsync(Path.Combine(precious, "file"), "x", Stop);
        File.SetUnixFileMode(precious, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite | UnixFileMode.SetGroup);

        await KeptAsync(sandbox, kept, $"ln -s '{precious}' /tmp/out; ln -s '{_rig.Database}' /tmp/db; mkdir /tmp/d; ln -s '{precious}' /tmp/d/out");
        kept.TakeReplaced().ShouldBeNull();
        string next = await KeptAsync(
            sandbox, kept,
            "[ -L /tmp/out ] && [ -L /tmp/db ] && [ -L /tmp/d/out ] && echo links; cat /tmp/out/file /tmp/db 2>/dev/null; [ -s hello.txt ] && echo there; "
            + "ln hello.txt /tmp/hard 2>/dev/null && echo crossed; touch /tmp/t; ln /tmp/t ./hard 2>/dev/null && echo crossed; ln /tmp/t /tmp/same && echo linked; echo end");

        next.ShouldBe("links\nthere\nlinked\nend\n");
        kept.TakeReplaced().ShouldBeNull();
        File.GetUnixFileMode(precious).HasFlag(UnixFileMode.SetGroup).ShouldBeTrue();
        (await sandbox.DeleteTemporaryAsync(_folder)).ShouldBeTrue();
        (File.Exists(Path.Combine(precious, "file")), File.Exists(_rig.Database), Directory.GetFileSystemEntries(_root).Length).ShouldBe((true, true, 0));
    }

    /// <summary>Anything a command can make can be deleted: closed folders, names that are not UTF-8, a tree whose path is longer than any call takes.</summary>
    [Fact]
    public async Task Whatever_is_in_it_all_of_it_is_deleted()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        await KeptAsync(
            sandbox, kept,
            "cd /tmp; mkdir a; mkdir a/b; touch a/b/c; mkfifo a/p; chmod 000 a/b a; touch \"$(printf 'n\\377')\"; mkdir \"$(printf 'd\\377')\"; touch \"$(printf 'd\\377/x')\"; "
            + "mkdir closed; cd closed; n=$(printf '%0200d' 1); i=0; while [ $i -lt 60 ]; do mkdir $n; cd $n; i=$((i+1)); done; touch end");

        kept.TakeReplaced().ShouldNotBeNull();
        await sandbox.Temporaries.Deleted;

        Directory.GetFileSystemEntries(_root).ShouldBe([_folder]);
        _log.Entries.ShouldNotContain(entry => entry.Id.Id == 7012);
    }

    /// <summary>A sweep that cannot delete says so in a count, blocks nothing, and the next one takes what it left.</summary>
    [Fact]
    public async Task What_cannot_be_swept_is_out_of_reach_and_waits_for_the_next()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        await KeptAsync(sandbox, sandbox.NewTemporary(_folder), "echo old > /tmp/note");
        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        LinuxCommandSandbox again = Sandbox();
        await again.SweepTemporaries(_root);
        File.Exists(Path.Combine(_folder, "note")).ShouldBeTrue();
        _log.Entries.ShouldContain(entry => entry.Id.Id == 7011);

        ThreadTemporary kept = again.NewTemporary(_folder);
        (await KeptAsync(again, kept, Look), kept.Without).ShouldBe(("end\n", null));
        await again.Temporaries.Deleted;
        Directory.GetFileSystemEntries(_root).ShouldBe([_folder]);
    }

    [Fact]
    public async Task One_that_cannot_be_made_gives_an_empty_tmp_and_blocks_nothing()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        await File.WriteAllTextAsync(_root, "in its place", Stop);
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        (await KeptAsync(sandbox, kept, Look + "; touch /tmp/x"), kept.Without).ShouldBe(("end\n", TemporaryNote.NotMade));
        File.Delete(_root);
        (await KeptAsync(sandbox, kept, Look), kept.Without, kept.TakeReplaced()).ShouldBe(("end\n", null, null));
    }

    /// <summary>bwrap refuses it (its folder went as the command started): another takes its place and the command starts again.</summary>
    [Fact]
    public async Task One_that_stops_the_sandbox_is_replaced_and_the_command_starts_again()
    {
        int given = 0;
        LinuxCommandSandbox sandbox = new(_log, TestRunner.Sources(HostSocketSources.System))
        {
            TemporaryGiven = folder =>
            {
                if (++given == 2)
                {
                    Directory.Delete(folder, recursive: true);
                }
            },
        };
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        await KeptAsync(sandbox, kept, "touch /tmp/before");
        kept.TakeReplaced().ShouldBeNull();
        (await KeptAsync(sandbox, kept, "echo ran | tee /tmp/note"), given, kept.TakeReplaced()).ShouldBe(("ran\n", 3, TemporaryNote.ReplacedUnreadable));
        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced()).ShouldBe(("note\nran\nend\n", null));
    }

    /// <summary>What the thread's agents left is gone, so the next of them is told; with nothing left there yet, there is nothing to tell.</summary>
    [Fact]
    public async Task One_that_went_between_two_commands_is_replaced_and_said()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        await KeptAsync(sandbox, kept, "touch /tmp/before");
        kept.TakeReplaced().ShouldBeNull();
        Directory.Delete(_folder, recursive: true);

        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced(), kept.Without).ShouldBe(("end\n", TemporaryNote.ReplacedUnreadable, null));
        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced()).ShouldBe(("end\n", null));
    }

    /// <summary>Only what is known to have ended has ended: where no process could be held, what a command started may still write there.</summary>
    [Theory]
    [InlineData((int)LeftOver.Nothing, null)]
    [InlineData((int)LeftOver.Something, TemporaryNote.ReplacedNotEnded)]
    [InlineData((int)LeftOver.NotKnown, TemporaryNote.ReplacedNotEnded)]
    public void One_that_something_may_still_write_in_is_replaced(int left, TemporaryNote? replaced)
    {
        KeptTemporary kept = (KeptTemporary)Sandbox().NewTemporary(_folder);
        kept.Begin(inTheWay: false).ShouldBe(_folder);
        File.WriteAllText(Path.Combine(_folder, "note"), "old");

        kept.Left((LeftOver)left);
        kept.Ended(mayHaveRun: true);

        (kept.TakeReplaced(), File.Exists(Path.Combine(_folder, "note"))).ShouldBe((replaced, replaced is null));
    }

    [Fact]
    public async Task Many_small_files_count_as_the_room_they_take_on_disk()
    {
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostBytes = 1024 * 1024 });
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        await KeptAsync(sandbox, kept, "i=0; while [ $i -lt 600 ]; do echo a > /tmp/$i; i=$((i+1)); done");

        kept.TakeReplaced().ShouldBe(TemporaryNote.ReplacedTooMuch);
    }

    [Fact]
    public async Task Deleting_a_threads_deletes_what_was_put_out_of_the_way_of_it_too()
    {
        Directory.CreateDirectory(Path.Combine(_folder + ".gone-1", "d"));

        (await Sandbox().DeleteTemporaryAsync(_folder)).ShouldBeTrue();

        Directory.GetFileSystemEntries(_root).ShouldBeEmpty();
    }

    /// <summary>A thread that has none does not wait for another's to be deleted.</summary>
    [Fact]
    public async Task Deleting_a_thread_without_one_waits_for_nothing()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "d"));
        using Held clock = new();
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostWaiting = TimeSpan.Zero }, clock);
        (await sandbox.DeleteTemporaryAsync(_folder)).ShouldBeFalse();

        (await sandbox.DeleteTemporaryAsync(Path.Combine(_root, "t2"))).ShouldBeTrue();

        clock.LetGo();
        await sandbox.Temporaries.Deleted;
    }

    [Fact]
    public void Where_the_computers_tmp_is_a_link_or_is_not_there_no_kept_one_is_given()
    {
        string link = Path.Combine(_rig.Root, "link");
        File.CreateSymbolicLink(link, _rig.Data);
        ToolchainMounts mounts = new([], [], [], []);

        LinuxCommandSandbox.IsTemporaryInTheWay(_rig.Policy, mounts, _rig.Data).ShouldBeFalse();
        LinuxCommandSandbox.IsTemporaryInTheWay(_rig.Policy, mounts, link).ShouldBeTrue();
        LinuxCommandSandbox.IsTemporaryInTheWay(_rig.Policy, mounts, link + "2").ShouldBeTrue();
    }

    /// <summary>Infosec L-3: a folder bwrap can never bind refuses one command, not every one of the thread.</summary>
    [Fact]
    public async Task One_that_stops_the_sandbox_twice_is_given_up_and_the_next_command_has_an_empty_one()
    {
        LinuxCommandSandbox sandbox = new(_log, TestRunner.Sources(HostSocketSources.System)) { TemporaryGiven = Directory.Delete };
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        (await RunAsync(sandbox, kept, "echo ran")).SandboxFailure.ShouldBe(SandboxReasons.StartFailed);

        for (int next = 0; next < 2; next++)
        {
            (await KeptAsync(sandbox, kept, Look + "; touch /tmp/x"), kept.Without).ShouldBe(("end\n", TemporaryNote.NotMade));
        }
    }

    /// <summary>Infosec L-1: whatever goes wrong once a command has ended, a folder that was not cleaned is given to nobody.</summary>
    [Fact]
    public async Task One_whose_cleaning_never_came_to_an_end_is_not_given_again()
    {
        Broken clock = new();
        LinuxCommandSandbox sandbox = Sandbox(time: clock);
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        await KeptAsync(sandbox, kept, "echo clean > /tmp/note");
        clock.IsBroken = true;
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(sandbox, kept, "mkfifo /tmp/p"));
        clock.IsBroken = false;

        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced()).ShouldBe(("end\n", TemporaryNote.ReplacedUnreadable));
    }

    /// <summary>Infosec L-2: a folder of many entries, not only a tree of many folders, is left when the time is up; the next try goes on from there.</summary>
    [Fact]
    public async Task A_try_at_deleting_stops_inside_a_folder_when_its_time_is_up_and_the_next_finishes_it()
    {
        string many = Directory.CreateDirectory(Path.Combine(_folder, "many")).FullName;
        for (int file = 0; file < 100; file++)
        {
            await File.WriteAllTextAsync(Path.Combine(many, file.ToString(System.Globalization.CultureInfo.InvariantCulture)), string.Empty, Stop);
        }

        (await Sandbox(new TemporaryLimits { MostDeleting = TimeSpan.FromSeconds(20) }, new Slow()).DeleteTemporaryAsync(_folder)).ShouldBeFalse();
        Directory.Exists(_folder).ShouldBeFalse();
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length.ShouldBeInRange(1, 99);
        _log.Entries.ShouldContain(entry => entry.Id.Id == 7012);

        (await Sandbox().DeleteTemporaryAsync(_folder)).ShouldBeTrue();
        Directory.GetFileSystemEntries(_root).ShouldBeEmpty();
    }

    /// <summary>Infosec L-2: deleting a thread does not wait for as long as a deletion takes.</summary>
    [Fact]
    public async Task Deleting_a_threads_waits_only_so_long_and_it_is_out_of_reach_meanwhile()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "d"));
        using Held clock = new();
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostWaiting = TimeSpan.Zero }, clock);

        (await sandbox.DeleteTemporaryAsync(_folder)).ShouldBeFalse();
        (Directory.Exists(_folder), Directory.GetFileSystemEntries(_root).Length).ShouldBe((false, 1));
        clock.LetGo();
        await sandbox.Temporaries.Deleted;

        (await sandbox.DeleteTemporaryAsync(_folder)).ShouldBeTrue();
        Directory.GetFileSystemEntries(_root).ShouldBeEmpty();
    }

    /// <summary>Any user may make this one device since Linux 5.8: nothing answers behind it.</summary>
    [Fact]
    public async Task A_device_is_removed_after_the_command()
    {
        LinuxCommandSandbox sandbox = Sandbox();
        ThreadTemporary kept = sandbox.NewTemporary(_folder);

        string made = await KeptAsync(sandbox, kept, "mknod /tmp/w c 0 0 2>/dev/null; [ -c /tmp/w ] && echo made; echo end");

        Assert.SkipUnless(made.StartsWith("made", StringComparison.Ordinal), "No device can be made in the sandbox here.");
        (await KeptAsync(sandbox, kept, Look), kept.TakeReplaced()).ShouldBe(("end\n", null));
    }

    /// <summary>
    /// A project under <c>/tmp</c> is shown inside the sandbox's own <c>/tmp</c>: over a kept folder, bwrap would make its folders in it. It has an empty one, as before.
    /// </summary>
    [Fact]
    public async Task A_project_under_tmp_has_an_empty_one_at_each_command()
    {
        string project = Path.Combine("/tmp", "saffron-project-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(project);
        try
        {
            // A folder in /tmp shows its file system, so a socket elsewhere in the computer's /tmp whose name is gone refuses the command (R-077): another
            // "dotnet test" of a solution holds one until it ends. This test isn't about those, so only a socket in the project is listed.
            LinuxCommandSandbox sandbox = new(_log, TestRunner.Only(project, TestRunner.Sources(HostSocketSources.System)));
            ThreadTemporary kept = sandbox.NewTemporary(_folder);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            SandboxPolicy policy = CommandPolicy.For(project, [], home, _rig.Data, gitDirectory: null, gitWorkTree: null) with { Temporary = kept };
            CommandRunner runner = new(sandbox, NullLogger.Instance);

            Ran(await runner.RunAsync(policy, "touch /tmp/note here", project, TimeSpan.FromSeconds(60), live: null, Stop));
            CommandResult next = await runner.RunAsync(policy, "ls -A /tmp .", project, TimeSpan.FromSeconds(60), live: null, Stop);

            Ran(next).ShouldBe($".:\nhere\n\n/tmp:\n{Path.GetFileName(project)}\n");
            (kept.Without, kept.TakeReplaced(), Directory.Exists(_folder)).ShouldBe((TemporaryNote.InTheWay, null, false));
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }

    [Theory]
    [InlineData("/work", "/home/u", false)]
    [InlineData("/tmp", "/home/u", true)]
    [InlineData("/tmp/project", "/home/u", true)]
    [InlineData("/work", "/tmp/home", true)]
    [InlineData("/", "/home/u", true)]
    [InlineData("/tmpfiles", "/home/u", false)]
    public void Any_mount_at_in_or_around_tmp_is_in_the_way(string work, string hidden, bool isInTheWay)
    {
        SandboxPolicy policy = new(work, [], [hidden], new Dictionary<string, string>());

        LinuxCommandSandbox.IsTemporaryInTheWay(policy, new ToolchainMounts([], [], [], []) { SharedHidden = ["/var/tmp"] }).ShouldBe(isInTheWay);
        LinuxCommandSandbox.IsTemporaryInTheWay(policy, new ToolchainMounts([new ToolchainBind("/tmp/sdk", "/tmp/sdk")], [], [], [])).ShouldBeTrue();
    }

    /// <summary>Its own network namespace shows a network run the computer's sockets, and its sockets to the computer: never one in a <c>/tmp</c> another command is given.</summary>
    [Fact]
    public async Task A_socket_a_network_run_made_by_a_relative_name_refuses_no_other_threads_command()
    {
        Assert.SkipUnless(File.Exists("/usr/bin/python3"), "python3 is not installed.");
        LinuxCommandSandbox sandbox = Sandbox();
        Assert.SkipUnless(SandboxRig.BuiltAppWrapper.Value is not null || !sandbox.NetworkRunsScopeAbstractSockets, "The app is not built.");
        string elsewhere = Path.Combine(_rig.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult> held = RunAsync(
            sandbox, null, "cd /tmp && exec python3 -c 'import signal, socket\ns = socket.socket(socket.AF_UNIX); s.bind(\"relative.sock\"); s.listen(1); print(\"up\", flush=True); signal.pause()'",
            network: true, stop: stop.Token, live: _ => listening.TrySetResult());
        await (await Task.WhenAny(listening.Task, held));
        held.IsCompleted.ShouldBeFalse();

        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        CommandResult other = await new CommandRunner(sandbox, NullLogger.Instance).RunAsync(
            _rig.Policy with { WorkingDirectory = elsewhere, Temporary = kept }, "echo ran", elsewhere, TimeSpan.FromSeconds(60), live: null, Stop);

        Ran(other).ShouldBe("ran\n");
        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => held);
    }

    [Fact]
    public async Task Nothing_of_what_is_in_it_is_logged()
    {
        const string marker = "marker-7f3a";
        LinuxCommandSandbox sandbox = Sandbox(new TemporaryLimits { MostEntries = 2 });
        ThreadTemporary kept = sandbox.NewTemporary(_folder);
        CapturingLogger<CommandRunner> runs = new();

        await new CommandRunner(sandbox, runs).RunAsync(
            _rig.Policy with { Temporary = kept }, $"for i in 1 2 3; do echo {marker} > /tmp/{marker}$i; done", _rig.Work, TimeSpan.FromSeconds(60), live: null, Stop);
        await sandbox.Temporaries.Deleted;

        string logged = string.Join('\n', _log.Entries.Select(entry => entry.Message).Concat(runs.Entries.Select(entry => entry.Message)));
        logged.ShouldContain("replaced: ReplacedTooMuch");
        (logged.Contains(marker, StringComparison.Ordinal), logged.Contains(_rig.Root, StringComparison.Ordinal)).ShouldBe((false, false));
    }

    private sealed class Broken : TimeProvider
    {
        public bool IsBroken { get; set; }

        public override long GetTimestamp() => IsBroken ? throw new InvalidOperationException("The clock is broken.") : base.GetTimestamp();
    }

    /// <summary>Whoever looks at the clock waits until it is let go.</summary>
    private sealed class Held : TimeProvider, IDisposable
    {
        private readonly ManualResetEventSlim _go = new();

        public void LetGo() => _go.Set();

        public override long GetTimestamp()
        {
            _go.Wait(SandboxRig.HangGuard).ShouldBeTrue();
            return base.GetTimestamp();
        }

        public void Dispose() => _go.Dispose();
    }

    /// <summary>Each look at the clock finds a second gone.</summary>
    private sealed class Slow : TimeProvider
    {
        private long _seconds;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => Interlocked.Increment(ref _seconds);
    }
}
