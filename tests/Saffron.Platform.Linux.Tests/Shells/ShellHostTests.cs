using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Diagnostics;
using Saffron.Core.Shells;
using Saffron.Platform.Linux.Shells;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Shells;

/// <summary>
/// AC-2, AC-3, AC-5 and AC-5b with real processes: stand-ins of the test's own and bash without anyone's files, in an environment the test wrote. Nothing of the real one is ever printed: a stand-in
/// says only whether a name the test planted is there.
/// </summary>
public sealed partial class ShellHostTests : IDisposable
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    private readonly TestFolder _folder = new();
    private readonly List<ShellReader> _shells = [];

    public void Dispose()
    {
        // By session and through handles, as AC-5b says: only what this test started.
        Task.WaitAll([.. _shells.Where(shell => !shell.IsDisposed).Select(shell => shell.Process.EndAsync(TimeSpan.Zero))]);
        _shells.ForEach(shell => shell.Dispose());

        _folder.Dispose();
    }

    [Fact]
    public async Task A_shell_gets_the_block_saffron_started_with_and_nothing_of_saffrons()
    {
        string[] dropped =
        [
            "SAFFRON_BRIDGE_CAPABILITY", "SAFFRON_ANY", "CLAUDECODE", "CLAUDE_CODE_OAUTH_TOKEN", "ANTHROPIC_API_KEY", "DESKTOP_STARTUP_ID", "XDG_ACTIVATION_TOKEN", "GIO_LAUNCHED_DESKTOP_FILE",
            "GIO_LAUNCHED_DESKTOP_FILE_PID", "NOTIFY_SOCKET", "LISTEN_PID", "LISTEN_FDS", "LISTEN_FDNAMES", "INVOCATION_ID", "JOURNAL_STREAM",
        ];
        string block = Block([.. dropped.Select(name => name + "=planted"), "KEPT=a=b c", "SHELL=/bin/other", "TERM=dumb", "COLORTERM=no", "NOT_CLAUDE=kept"]);

        ShellReader shell = Start(StandIn("tr '\\0' '\\n' < /proc/self/environ; echo done."), ShellEnvironment.From(Encoding.UTF8.GetBytes(block)));

        string[] lines = [.. (await shell.Until("done.")).Split("\r\n").TakeWhile(line => line != "done.")];
        lines.ShouldBe([$"HOME={_folder.Path}", "PATH=/usr/bin:/bin", "KEPT=a=b c", "NOT_CLAUDE=kept", $"SHELL={_folder.File("stand-in")}", "TERM=xterm-256color", "COLORTERM=truecolor"], ignoreOrder: true);
    }

    /// <summary>A value that is no text goes through as it is.</summary>
    [Fact]
    public async Task A_value_is_passed_on_byte_for_byte()
    {
        byte[] block = [.. Encoding.UTF8.GetBytes(Block([])), .. "RAW="u8, 0xFF, 0xFE, 0];

        ShellReader shell = Start(StandIn("printf %s \"$RAW\" | od -An -tx1; echo done."), ShellEnvironment.From(block));

        (await shell.Until("done.")).ShouldStartWith(" ff fe");
    }

    /// <summary>
    /// What is set in Saffron's process once it runs, through .NET or by a library, reaches no shell; nor does what the runtime itself put there. The block is this process's real one, so it is looked at
    /// here, given to no program and never printed.
    /// </summary>
    [Fact]
    public void What_is_set_after_the_start_reaches_no_shell()
    {
        Environment.SetEnvironmentVariable("PLANTED_THROUGH_DOTNET", "x");
        _ = setenv("PLANTED_NATIVELY", "x", 1);
        try
        {
            IReadOnlyList<byte[]> given = ShellEnvironment.ReadOwn().ShouldNotBeNull().For("/bin/sh");

            (Has("PLANTED_"), Has("PATH=")).ShouldBe((false, true));

            bool Has(string start) => given.Any(pair => pair.AsSpan().StartsWith(Encoding.UTF8.GetBytes(start)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PLANTED_THROUGH_DOTNET", null);
            _ = unsetenv("PLANTED_NATIVELY");
        }
    }

    [Fact]
    public void Without_that_block_no_shell_starts()
    {
        new LinuxShellHost(null, TimeProvider.System).Start(StartOf("/bin/bash")).ShouldBe(new ShellStartResult(null, ShellRefusal.EnvironmentUnreadable));
        ShellEnvironment.From(Encoding.UTF8.GetBytes("SECRET=value\0")).ToString().ShouldBe(nameof(ShellEnvironment));
    }

    /// <summary>Descriptors 0 to 2 are the terminal, and there is no other, though the process has one that would be inherited.</summary>
    [Fact]
    public async Task A_shell_has_its_terminal_and_no_other_descriptor()
    {
        int inheritable = open("/dev/null", 0);
        inheritable.ShouldBeGreaterThan(2);
        try
        {
            ShellReader shell = Start(StandIn("for f in 0 1 2 3 4 5 6 7 8 9 $(seq 11 300); do [ -e /proc/$$/fd/$f ] && echo $f; done; readlink /proc/$$/fd/0 /proc/$$/fd/1 /proc/$$/fd/2; echo done."));

            string[] lines = (await shell.Until("done.")).Split("\r\n");

            // 10 isn't looked at: it is dash's own, the stand-in's script.
            lines[..3].ShouldBe(["0", "1", "2"]);
            lines[3].ShouldStartWith("/dev/pts/");
            lines[3..6].Distinct().Count().ShouldBe(1);
        }
        finally
        {
            _ = close(inheritable);
        }
    }

    /// <summary>With a shell open, a program Saffron starts has no end of its terminal.</summary>
    [Fact]
    public async Task No_other_program_gets_a_shells_terminal()
    {
        ShellReader shell = Start(StandIn("echo ready; read line"));
        await shell.Until("ready");

        using Process other = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "for f in /proc/$$/fd/*; do readlink $f; done"]) { RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true })!;
        string open = await other.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await other.WaitForExitAsync(TestContext.Current.CancellationToken);

        open.ShouldNotBeEmpty();
        open.ShouldNotContain("ptmx");
        open.ShouldNotContain("/pts/");
        open.ShouldNotContain("eventfd");
        open.ShouldNotContain("pidfd");
    }

    /// <summary>AC-5a: a folder that a program still works in is told from one beside it.</summary>
    [Fact]
    public async Task A_folder_that_something_works_in_is_known_by_it_and_those_above()
    {
        LinuxShellHost host = new(null, TimeProvider.System);
        string folder = _folder.Folder("used");
        string below = _folder.Folder("used/below");
        host.IsUsed(folder).ShouldBeFalse();

        ShellReader shell = Start(StandIn($"cd '{below}'; echo ready; read line"));
        await shell.Until("ready");

        (host.IsUsed(folder), host.IsUsed(below), host.IsUsed(_folder.Folder("use")), host.IsUsed(_folder.File("gone"))).ShouldBe((true, true, false, false));
    }

    [Fact]
    public async Task A_shell_leads_its_own_session_with_the_terminal_and_every_signal_as_usual()
    {
        // Signals 32 and 33 are the C library's own, which no program uses: an older one (2.39) leaves them ignored in every program that it starts.
        const ulong OfTheLibrary = 0x180000000;

        // Read by the stand-in itself: while it starts a program it blocks every signal for a moment, and that program could see it.
        const string Signals = "while read -r name mask; do case $name in SigBlk:|SigIgn:) echo $mask;; esac; done < /proc/$$/status";
        ShellReader shell = Start(StandIn("cut -d' ' -f1,5,6,8 /proc/$$/stat; " + Signals + "; [ -t 0 ] && : < /dev/tty && echo has it; stty size; pwd; echo done."), size: new ShellSize(93, 31));

        string[] lines = (await shell.Until("done.")).Split("\r\n");

        string pid = lines[0].Split(' ')[0];
        lines[0].ShouldBe($"{pid} {pid} {pid} {pid}", "the process, its group, its session, and the group that has the terminal");
        lines[1].ShouldBe("0000000000000000", "none is blocked");
        (ulong.Parse(lines[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture) & ~OfTheLibrary).ShouldBe(0UL, "none is ignored");
        lines[3..6].ShouldBe(["has it", "31 93", _folder.Path]);
    }

    [Fact]
    public async Task Bash_is_started_as_a_login_shell()
    {
        File.WriteAllText(_folder.File(".bash_profile"), "echo \"$0 $(shopt login_shell)\"; exit 7\n");

        ShellReader shell = Start("/bin/bash");

        (await shell.Until("login_shell")).ShouldContain("-bash login_shell");
        await shell.Ended;
        shell.Process.ReadExit().ShouldBe(new ShellExit(ShellEndKind.Exited, 7));
        shell.Process.Kind.ShouldBe(ShellKind.Bash);
    }

    [Fact]
    public async Task An_end_by_a_signal_says_which()
    {
        ShellReader shell = Start(StandIn("kill -TERM $$"));

        await shell.Ended;

        shell.Process.ReadExit().ShouldBe(new ShellExit(ShellEndKind.Signalled, 15));
        shell.Process.ReadExit().ShouldBe(new ShellExit(ShellEndKind.Signalled, 15), "reading it doesn't let its number go");
    }

    [Fact]
    public void A_shell_that_is_none_is_refused()
    {
        string plain = _folder.File("plain");
        File.WriteAllText(plain, "text");
        string noInterpreter = Script("gone", "#!/no/such/interpreter\n");
        string linked = _folder.File("linked");
        File.CreateSymbolicLink(linked, Script("nologin", "#!/bin/sh\n"));

        Refusal(string.Empty).ShouldBe(ShellRefusal.NoShellInAccount);
        Refusal("/no/such/shell").ShouldBe(ShellRefusal.ShellMissing);
        Refusal("bash").ShouldBe(ShellRefusal.ShellMissing);
        Refusal(plain).ShouldBe(ShellRefusal.ShellMissing);
        Refusal(_folder.Path).ShouldBe(ShellRefusal.ShellMissing);
        Refusal(noInterpreter).ShouldBe(ShellRefusal.ShellMissing);
        Refusal("/bin/false").ShouldBe(ShellRefusal.ShellNotAllowed);
        Refusal("/no/such/nologin").ShouldBe(ShellRefusal.ShellNotAllowed);
        Refusal(linked).ShouldBe(ShellRefusal.ShellNotAllowed);
    }

    [Fact]
    public void A_folder_that_is_gone_or_another_is_refused()
    {
        string folder = _folder.Folder("here");
        FolderId id = ShellReader.IdOf(folder);
        ShellStart start = new(StandIn("read line"), folder, id, new ShellSize(80, 24));

        Directory.Move(folder, _folder.File("moved"));
        Refusal(start).ShouldBe(ShellRefusal.FolderGone);

        Directory.CreateDirectory(folder);
        Refusal(start).ShouldBe(ShellRefusal.FolderChanged, "another folder of that name");

        Directory.Delete(folder);
        Directory.CreateSymbolicLink(folder, _folder.File("moved"));
        Refusal(start).ShouldBe(ShellRefusal.FolderChanged, "a link, though it leads to the folder itself");

        File.Delete(folder);
        File.WriteAllText(folder, "x");
        Refusal(start).ShouldBe(ShellRefusal.FolderChanged);

        File.Delete(folder);
        Directory.Move(_folder.File("moved"), folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Refusal(start).ShouldBe(ShellRefusal.FolderGone, "the user can't go into it");
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Refusal(start).ShouldBeNull();
    }

    /// <summary>The account's record, and never what the environment says.</summary>
    [Fact]
    public void The_account_comes_from_the_systems_record()
    {
        string? home = Environment.GetEnvironmentVariable("HOME");
        Environment.SetEnvironmentVariable("HOME", "/planted");
        Environment.SetEnvironmentVariable("SHELL", "/planted");
        try
        {
            ShellAccount account = new LinuxShellHost(null, TimeProvider.System).ReadAccount().ShouldNotBeNull();
            bool isTheirs = account.Home != "/planted" && account.Shell != "/planted" && Path.IsPathRooted(account.Home);
            isTheirs.ShouldBeTrue();
            account.ToString().ShouldBe(nameof(ShellAccount));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOME", home);
        }
    }

    [Fact]
    public async Task Programs_are_named_and_the_shell_itself_is_not()
    {
        ShellReader shell = StartBash();
        shell.Type("echo re''ady\r");
        await shell.Until("ready");
        shell.Process.ReadPrograms().ShouldBeEmpty();

        // Each says so itself, once it has become that program.
        shell.Type($"tail -f {Text("tail is up")} &\r");
        await shell.Until("tail is up");
        shell.Type($"cat {Text("cat is up")} -\r");
        await shell.Until("cat is up");

        shell.Process.ReadPrograms().Order().ShouldBe(["cat", "tail"]);
    }

    /// <summary>A shell that became another program is a program the user is asked about.</summary>
    [Fact]
    public async Task A_shell_that_became_another_program_is_named()
    {
        ShellReader shell = StartBash();
        shell.Type($"exec tail -f {Text("tail is up")}\r");
        await shell.Until("tail is up");

        shell.Process.ReadPrograms().ShouldBe(["tail"]);
        shell.Process.ReadPrompt().IsStartedProgram.ShouldBeFalse();
    }

    /// <summary>Jobs in groups of their own, one that listens to a hang-up and one that ignores it: each is ended.</summary>
    [Fact]
    public async Task Ending_a_session_ends_every_process_of_it()
    {
        string polite = Script("polite", $"#!/bin/bash\ntrap 'echo bye > {_folder.File("bye")}; exit' HUP\necho polite up\nwhile :; do sleep 1000 & wait; done\n");
        string stubborn = Script("stubborn", "#!/bin/bash\ntrap '' HUP TERM INT\necho stubborn up\nwhile :; do sleep 1000; done\n");
        TestClock time = new();
        ShellReader shell = Keep(new ShellReader(new LinuxShellHost(ShellReader.Environment(_folder.Path), time).Start(StartOf("/bin/bash"), ["--norc", "--noprofile"])));
        shell.Type($"{polite} &\r");
        await shell.Until("polite up");
        int listens = shell.SessionPids().Single(pid => File.ReadAllText($"/proc/{pid}/comm") == "polite\n");
        shell.Type($"{stubborn} &\r");
        await shell.Until("stubborn up");
        IReadOnlyList<int> all = shell.SessionPids();
        all.Count.ShouldBeGreaterThanOrEqualTo(3);
        List<ProcessExitHandle> watched = [.. all.Select(ProcessExit.Watch).OfType<ProcessExitHandle>()];

        // The grace is over once the one that listens has gone, however long that takes.
        time.Now = () => shell.SessionPids().Contains(listens) ? TimeSpan.Zero : Guard;
        IReadOnlyList<string> left = await shell.Process.EndAsync(Guard);

        left.ShouldBeEmpty();
        shell.SessionPids().ShouldBeEmpty();
        await ProcessExit.WhenAllEndedAsync(watched, Guard);
        watched.ForEach(handle => handle.Dispose());
        File.Exists(_folder.File("bye")).ShouldBeTrue();
    }

    /// <summary>A stopped program would never see the hang-up: it is told to go on as well. The shell waits for its child and tells it nothing, so what wakes it is Saffron.</summary>
    [Fact]
    public async Task A_stopped_program_is_told_too()
    {
        string stopped = Script("stopped", $"#!/bin/bash\ntrap 'echo bye > {_folder.File("woken")}; exit' HUP\nkill -STOP $$\nwhile :; do sleep 1000 & wait; done\n");
        string shellOf = Script("waits", $"#!/bin/bash\nset -m\ntrap : HUP\n{stopped} &\nwait $!\necho it stopped\nwhile kill -0 $! 2> /dev/null; do wait -f %1; done\n");
        ShellReader shell = Start(shellOf);
        await shell.Until("it stopped");

        (await shell.Process.EndAsync(Guard)).ShouldBeEmpty();

        File.Exists(_folder.File("woken")).ShouldBeTrue();
    }

    /// <summary>A program of another user's (a stand-in for <c>sudo</c>: the system refuses the signal) is left, and said to be; everything else is ended.</summary>
    [Fact]
    public async Task What_may_not_be_ended_is_told()
    {
        const int notPermitted = 1;
        ShellReader shell = StartBash();
        shell.Type($"(trap '' HUP; exec tail -f {Text("tail is up")}) &\r");
        await shell.Until("tail is up");
        int others = shell.SessionPids().Single(pid => pid != shell.Pid);
        ShellSession.Seams system = ShellSession.Seams.System;

        IReadOnlyList<ProcessFacts> left = ShellSession.End(
            shell.Process.Leader, TimeSpan.Zero, TimeProvider.System, system with { Send = (process, handle, signal) => process.Pid == others ? notPermitted : system.Send(process, handle, signal) });

        left.Select(process => process.Pid).ShouldBe([others]);
        await shell.Ended;
    }

    /// <summary>AC-5b: looked at again before each signal. A number that has come to mean another process, or one in another session, gets none.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public async Task A_number_that_is_another_process_now_gets_no_signal(int laterStart, int otherSession)
    {
        ShellReader shell = StartBash();
        shell.Type("echo re''ady\r");
        await shell.Until("ready");
        List<int> sent = [];
        ShellSession.Seams seams = new(
            pid => ShellSession.Seams.System.Look(pid) is ProcessFacts now ? now with { StartTicks = now.StartTicks + (ulong)laterStart, SessionId = now.SessionId + otherSession } : null,
            (_, _, signal) =>
            {
                sent.Add(signal);
                return 0;
            });

        ShellLeader looked = shell.Process.Leader with { StartTicks = shell.Process.Leader.StartTicks + (ulong)laterStart };
        ShellSession.End(looked, TimeSpan.Zero, TimeProvider.System, seams).Select(process => process.Pid).ShouldBe([shell.Pid]);

        sent.ShouldBeEmpty();
    }

    /// <summary>E-6: the shell's own number is another process's now. Its session is not the shell's, and nobody in it is touched or named.</summary>
    [Fact]
    public async Task A_shells_number_that_is_another_process_now_ends_nothing()
    {
        ShellReader shell = StartBash();
        shell.Type($"tail -f {Text("tail is up")} &\r");
        await shell.Until("tail is up");
        ShellLeader earlier = shell.Process.Leader with { StartTicks = shell.Process.Leader.StartTicks - 1 };

        ShellSession.End(earlier, TimeSpan.Zero, TimeProvider.System).ShouldBeEmpty();

        ShellSession.Living(earlier, ShellSession.Seams.System.Look).ShouldBeEmpty();
        shell.SessionPids().Count.ShouldBe(2);
    }

    /// <summary>E-6: it changes between two looks, as the first signal is on its way.</summary>
    [Fact]
    public async Task A_shells_number_is_looked_at_before_each_signal()
    {
        ShellReader shell = StartBash();
        shell.Type($"tail -f {Text("tail is up")} &\r");
        await shell.Until("tail is up");
        List<int> sent = [];
        ShellSession.Seams system = ShellSession.Seams.System;
        ShellSession.Seams seams = new(
            pid => system.Look(pid) is ProcessFacts now ? now with { StartTicks = now.StartTicks + (pid == shell.Pid && sent.Count > 0 ? 1UL : 0) } : null,
            (process, _, signal) =>
            {
                sent.Add(signal);
                return 0;
            });

        ShellSession.End(shell.Process.Leader, TimeSpan.Zero, TimeProvider.System, seams).ShouldBeEmpty();

        sent.Count.ShouldBe(1);
    }

    /// <summary>The shell's number stays its own until its session is empty: ended, but not let go, while a job runs on.</summary>
    [Fact]
    public async Task The_shells_number_is_kept_until_its_session_is_empty()
    {
        ShellReader shell = StartBash();
        shell.Type($"(trap '' HUP; exec tail -f {Text("tail is up")}) &\r");
        await shell.Until("tail is up");
        shell.Type("disown -a; exit 5\r");
        await shell.Ended;

        shell.Process.ReadExit().ShouldBe(new ShellExit(ShellEndKind.Exited, 5));
        shell.Process.ReadPrograms().ShouldBe(["tail"]);
        (await shell.Process.EndAsync(TimeSpan.Zero)).ShouldBeEmpty();
        shell.Process.ReadPrograms().ShouldBeEmpty();
        File.Exists($"/proc/{shell.Pid}/stat").ShouldBeTrue("its number is still held");

        shell.Dispose();
        File.Exists($"/proc/{shell.Pid}/stat").ShouldBeFalse("and now it isn't");
    }

    /// <summary>Let go with something still in it, as when a program of another user's stays: the number is kept, and let go by a later start.</summary>
    [Fact]
    public async Task A_session_that_could_not_be_ended_keeps_its_number_until_it_has()
    {
        LinuxShellHost host = new(ShellReader.Environment(_folder.Path), TimeProvider.System);
        ShellReader shell = Keep(new ShellReader(host.Start(StartOf("/bin/bash"), ["--norc", "--noprofile"])));
        shell.Type($"(trap '' HUP; exec tail -f {Text("tail is up")}) &\r");
        await shell.Until("tail is up");
        shell.Type("disown -a; exit\r");
        await shell.Ended;
        int job = shell.SessionPids().Single();
        using ProcessExitHandle watched = ProcessExit.Watch(job).ShouldNotBeNull();

        try
        {
            shell.Dispose();
            File.Exists($"/proc/{shell.Pid}/stat").ShouldBeTrue();
            Keep(new ShellReader(host.Start(StartOf(StandIn("exit")))));
            File.Exists($"/proc/{shell.Pid}/stat").ShouldBeTrue();
            (shell.Process.ReadExit()?.Kind, shell.Process.ReadPrograms().Single()).ShouldBe((ShellEndKind.Exited, "tail"), "it can still be asked");
        }
        finally
        {
            // The hang-up passes it by, and a shell that was disposed is ended by nobody else.
            watched.Kill();
        }

        await watched.EndedAsync(Guard);
        shell.Process.ReadPrograms().ShouldBeEmpty();
        Keep(new ShellReader(host.Start(StartOf(StandIn("exit")))));
        File.Exists($"/proc/{shell.Pid}/stat").ShouldBeFalse();
        (shell.Process.ReadExit(), shell.Process.ReadPrograms().Count, (await shell.Process.EndAsync(TimeSpan.Zero)).Count).ShouldBe((new ShellExit(ShellEndKind.Unknown, null), 0, 0));
    }

    /// <summary>What a tab left can be ended after its terminal was closed (E-1).</summary>
    [Fact]
    public async Task What_a_closed_terminal_left_can_still_be_ended()
    {
        ShellReader shell = StartBash();
        shell.Type($"(trap '' HUP; exec tail -f {Text("tail is up")}) &\r");
        await shell.Until("tail is up");
        shell.Type("disown -a; exit\r");
        await shell.Ended;
        using ProcessExitHandle watched = ProcessExit.Watch(shell.SessionPids().Single()).ShouldNotBeNull();
        try
        {
            shell.Dispose();

            (await shell.Process.EndAsync(TimeSpan.Zero)).ShouldBeEmpty();

            await watched.EndedAsync(Guard);
        }
        finally
        {
            watched.Kill();
        }
    }

    /// <summary>(d) of AC-15 at the system: what was typed and nobody has read yet.</summary>
    [Fact]
    public async Task Input_that_waits_to_be_read_is_seen()
    {
        ShellReader shell = Start(StandIn("mkfifo gate end; stty raw -echo; echo ready; read line < gate; head -c 1 > /dev/null; echo taken; read line < end"));
        await shell.Until("ready");
        shell.Process.ReadPrompt().HasUnreadInput.ShouldBeFalse();

        shell.Type("x");
        shell.Process.ReadPrompt().HasUnreadInput.ShouldBeTrue();

        // Done once the stand-in has opened it to read.
        await Task.Run(() => File.WriteAllText(_folder.File("gate"), "\n"), TestContext.Current.CancellationToken).WaitAsync(Guard, TestContext.Current.CancellationToken);
        await shell.Until("taken");
        shell.Process.ReadPrompt().HasUnreadInput.ShouldBeFalse();
    }

    [Fact]
    public async Task Typed_text_and_a_size_reach_the_program()
    {
        ShellReader shell = Start(StandIn("trap 'stty size' WINCH; echo ready; while read line; do echo \"got $line\"; done"));
        await shell.Until("ready");

        // The delete takes the character before it, which is two bytes.
        shell.Type("h\u00e9\u007fello\r");
        await shell.Until("got hello");
        shell.Process.Resize(new ShellSize(101, 41));
        await shell.Until("41 101");
    }

    /// <summary>A clock that stands, and goes on by what the test says.</summary>
    private sealed class TestClock : TimeProvider
    {
        public Func<TimeSpan> Now { get; set; } = () => TimeSpan.Zero;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now().Ticks;
    }

    private string Block(string[] more) => string.Concat(((string[])["HOME=" + _folder.Path, "PATH=/usr/bin:/bin", .. more]).Select(pair => pair + "\0"));

    private string StandIn(string script) => Script("stand-in", "#!/bin/sh\n" + script + "\n");

    /// <summary>A file with that line, for a program to print.</summary>
    private string Text(string line)
    {
        string path = _folder.File(line.Replace(' ', '-'));
        File.WriteAllText(path, line + "\n");
        return path;
    }

    // A child writes it, not this process: what this one has open for writing is open too in every child another test starts at that moment, until that one runs its own
    // program, and running the file meanwhile fails with "Text file busy". As StandInExecutable in Saffron.Engine.Testing, which this project doesn't refer to.
    private string Script(string name, string content)
    {
        string path = _folder.File(name);
        ProcessStartInfo start = new("/bin/sh", ["-c", "cat > \"$1\" && chmod 700 \"$1\"", "sh", path]) { RedirectStandardInput = true, UseShellExecute = false };
        using Process writer = Process.Start(start)!;
        writer.StandardInput.Write(content);
        writer.StandardInput.Close();
        (writer.WaitForExit(Guard) && writer.ExitCode == 0).ShouldBeTrue("the script is written");
        return path;
    }

    private ShellStart StartOf(string shell, ShellSize? size = null) => new(shell, _folder.Path, ShellReader.IdOf(_folder.Path), size ?? new ShellSize(80, 24));

    private ShellReader Start(string shell, ShellEnvironment? environment = null, ShellSize? size = null) =>
        Keep(new ShellReader(new LinuxShellHost(environment ?? ShellReader.Environment(_folder.Path), TimeProvider.System).Start(StartOf(shell, size))));

    private ShellReader StartBash() =>
        Keep(new ShellReader(new LinuxShellHost(ShellReader.Environment(_folder.Path), TimeProvider.System).Start(StartOf("/bin/bash"), ["--norc", "--noprofile"])));

    private ShellReader Keep(ShellReader shell)
    {
        _shells.Add(shell);
        return shell;
    }

    private ShellRefusal? Refusal(string shell) => Refusal(StartOf(shell));

    private ShellRefusal? Refusal(ShellStart start)
    {
        ShellStartResult result = new LinuxShellHost(ShellReader.Environment(_folder.Path), TimeProvider.System).Start(start);
        if (result.Process is not null)
        {
            Keep(new ShellReader(result));
        }

        return result.Refusal;
    }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int open(string path, int flags);

    [LibraryImport("libc")]
    private static partial int close(int descriptor);

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int setenv(string name, string value, int overwrite);

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int unsetenv(string name);
}
