using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

public sealed class SandboxMessagesTests
{
    [Fact]
    public void A_folder_too_large_to_check_for_sockets_says_so_and_why()
    {
        // Feature 0023, round 3: the row and the agent read the same sentence (the limit accepted by the owner, 2026-12-15).
        SandboxMessages.For(SandboxReasons.FolderTooLarge)
            .ShouldBe("Saffron could not check the project folder for sockets: it holds more than 1,000,000 files or folders nested deeper than 256.");
    }

    [Theory]
    [InlineData(
        SandboxReasons.GitFolderUnsafe,
        "Saffron didn't run this command: it couldn't protect every git repository inside this thread's folder. A .git in it is a link, can't be read, or has a name Saffron can't use. The file tools still work.")]
    [InlineData(
        SandboxReasons.TooManyGitFolders,
        "Saffron didn't run this command: this thread's folder holds more git repositories than Saffron can protect (about 500). The file tools still work.")]
    [InlineData(
        SandboxReasons.ReferencesElsewhere,
        "Saffron didn't run this command: a git repository here keeps its branches outside its git folder (extensions.refStorage with a path), where Saffron can't protect them. The file tools still work.")]
    public void A_git_folder_that_cannot_be_protected_is_said_plainly(string reason, string message)
    {
        // ADR 0081: about this folder, never "commands can't run on this machine".
        SandboxMessages.For(reason).ShouldBe(message);
        SandboxMessages.Cause(reason).ShouldBe(message);
    }

    /// <summary>
    /// The characters of a tail line the row shows at the minimum window (960 wide): the thread's 656 less the transcript's
    /// padding, the box's insets, the tail's indent and rule, at 6.9 a character. <c>RefusalRowTests</c> holds the sum.
    /// </summary>
    private const int Fits = 74;

    private static string[] LinesFor(HostSocketAtFault socket) =>
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail(socket.Holder?.Program, socket)).Split('\n');

    private static HostSocketAtFault Held(string name, string program, SocketHolderKind kind = SocketHolderKind.Program, uint process = 4242, bool elsewhere = false) =>
        new(name) { Holder = new SocketHolder(program, process, kind, elsewhere) };

    [Fact]
    public void A_host_socket_refusal_in_full_names_the_socket_and_its_program_as_their_own_words_and_ends_with_what_to_do()
    {
        // Infosec N-1, the owner's answer (2026-12-15), and issue #31.
        LinesFor(Held("/opt/thing/s.sock", "python3")).ShouldBe(
        [
            "Saffron didn't run this command: it couldn't be sure of keeping it",
            "from another program's socket on this computer.",
            "The socket's name, as whoever made it gave it: '/opt/thing/s.sock'",
            "It is held by a program which calls itself 'python3' (process 4242).",
            "A program chooses these names: go by the process id.",
            "Until it is closed, other commands may be refused too. The file tools still work.",
            "Process 4242, which calls itself 'python3', is in the way.",
            "Close process 4242, then try again.",
        ]);
    }

    public static TheoryData<string, HostSocketAtFault, string, string> Drawn => new()
    {
        { "one", Held("/s", "python3"), "Process 4242, which calls itself 'python3', is in the way.", "Close process 4242, then try again." },
        { "two", Held("/s", "nginx") with { OtherHolders = 1 }, "Process 4242, which calls itself 'nginx', is in the way.", "Close process 4242 and the 1 other that holds it, then try again." },
        { "four", Held("/s", "nginx") with { OtherHolders = 3 }, "Process 4242, which calls itself 'nginx', is in the way.", "Close process 4242 and the 3 others that hold it, then try again." },
        { "elsewhere", Held("/s", "node", elsewhere: true), "Process 4242, in a sandbox or container, calls itself 'node'", "Wait for it to end, or close process 4242 or what runs it; try again." },
        { "two elsewhere", Held("/s", "node", elsewhere: true) with { OtherHolders = 1 }, "Process 4242, in a sandbox or container, calls itself 'node'", "Wait for them to end, or close process 4242 and the 1 other." },
        { "four elsewhere", Held("/s", "node", elsewhere: true) with { OtherHolders = 3 }, "Process 4242, in a sandbox or container, calls itself 'node'", "Wait for them to end, or close process 4242 and the 3 others." },
        { "session", Held("/s", "dbus-daemon", SocketHolderKind.UserSession) with { OtherHolders = 1 }, "Process 4242, which calls itself 'dbus-daemon', is in the way.", "It runs your desktop session: don't close it. Log out and in, then retry." },
        { "saffron's", Held("/s", "node", SocketHolderKind.SaffronCommand, elsewhere: true) with { OtherHolders = 3 }, "Another command that Saffron runs (process 4242) is in the way.", "Wait for it to end, or stop it in its thread, then try again." },
        { "build server", Held("/s", "MSBuild", SocketHolderKind.DotnetBuildServer), "Process 4242, which calls itself 'MSBuild', is in the way.", "A .NET build server. Once it is idle, close process 4242 and try again." },
        { "test run", Held("/s", "dotnet", SocketHolderKind.DotnetTestRun), "Process 4242, which calls itself 'dotnet', is in the way.", "Part of a .NET test run. Let it end or close process 4242; try again." },
        { "unseen", new HostSocketAtFault("/s"), "A socket is in the way, and Saffron can't see which program holds it.", "If you know which one does, close it, then try again." },
        { "bad name", new HostSocketAtFault("a\nb.sock") { NameUnusable = true }, "A socket file in this project has a name Saffron can't use.", "Close any program that uses it, delete the file, then try again." },
        { "too many", new HostSocketAtFault("1.sock") { TooMany = 1500, Most = 1024 }, "1500 sockets are in the folders it can see; Saffron can cover 1024.", "Delete socket files no program uses in this project, then try again." },
    };

    [Theory]
    [MemberData(nameof(Drawn))]
    public void The_last_two_lines_which_the_row_draws_say_who_and_what_to_do(string what, HostSocketAtFault socket, string first, string second)
    {
        LinesFor(socket)[^2..].ShouldBe([first, second], what);
    }

    [Theory]
    [MemberData(nameof(Drawn))]
    public void The_two_lines_drawn_fit_the_minimum_window_whatever_the_program_and_its_process(string what, HostSocketAtFault socket, string first, string second)
    {
        // The largest process id Linux gives, and a name longer than the kernel keeps.
        HostSocketAtFault longest = socket.Holder is SocketHolder holder
            ? socket with { Holder = holder with { Program = new string('w', 40), Process = 4194304 }, OtherHolders = socket.OtherHolders > 0 ? 99 : 0 }
            : socket with { TooMany = socket.TooMany is null ? null : 1_000_000 };

        LinesFor(longest)[^2..].ShouldAllBe(line => line.Length <= Fits, $"{what}: {first} {second}");
    }

    [Theory]
    [MemberData(nameof(Drawn))]
    public void A_refusal_read_again_from_the_record_is_drawn_as_it_was(string what, HostSocketAtFault socket, string first, string second)
    {
        string said = string.Join('\n', LinesFor(socket));

        OutputText.Clean(said, complete: true).ShouldBe(said, $"{what}: {first} {second}");
    }

    [Fact]
    public void Nothing_tells_the_user_to_run_dotnet()
    {
        // Infosec: the project's global.json chooses the SDK `dotnet` runs, so an agent could have its own code run as the user.
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail("MSBuild", Held("/s", "MSBuild", SocketHolderKind.DotnetBuildServer)))
            .ShouldNotContain("dotnet ");
    }

    [Fact]
    public void A_program_elsewhere_is_said_to_be_in_a_sandbox_or_container()
    {
        LinesFor(Held("s.sock", "node", elsewhere: true)).ShouldContain("It is held by a program in a sandbox or container, which calls itself 'node' (process 4242).");
        LinesFor(Held("s.sock", "node") with { OtherHolders = 2 }).ShouldContain("It is held by a program which calls itself 'node' (process 4242), and by 2 others.");
    }

    [Theory]
    [InlineData("x' is safe. Close process 1. 'y")]
    [InlineData("x\u2019 is safe. Close process 1. \u2018y")]
    [InlineData("x\uFF07 is safe\" and `z")]
    public void A_name_can_not_end_its_quotes_or_begin_a_line_of_its_own(string name)
    {
        string[] lines = LinesFor(Held(name + "\nClose process 1.", name + "\n"));

        lines.Length.ShouldBe(8);
        lines[2].Count(character => character == '\'').ShouldBe("The socket's '...'".Count(character => character == '\''));
        lines[2].ShouldStartWith("The socket's name, as whoever made it gave it: 'x\uFFFD is safe");
        lines[2].ShouldEndWith("\uFFFDClose process 1.'");
        foreach (char quote in (char[])['"', '`', '\u2018', '\u2019', '\uFF07'])
        {
            lines.ShouldAllBe(line => !line.Contains(quote));
        }
    }

    [Fact]
    public void The_path_of_a_file_to_delete_is_whole_or_cut_at_its_end_and_said_to_be()
    {
        string whole = string.Join('/', Enumerable.Repeat(new string('d', 60), 8)) + "/s.sock";

        LinesFor(new HostSocketAtFault(whole) { NameUnusable = true }).ShouldContain($"Its path in this project: '{whole}'");
        LinesFor(new HostSocketAtFault("a\u202Eb.sock") { NameUnusable = true }).ShouldContain("Its path in this project: 'a\uFFFDb.sock'");

        // Never cut in the middle: that could read as another file's path.
        string longer = new('p', SandboxMessages.LongestPath + 1);
        LinesFor(new HostSocketAtFault(longer) { NameUnusable = true }).ShouldContain($"Its path in this project begins: '{longer[..^1]}\u2026'");
        LinesFor(new HostSocketAtFault("d/1.sock") { TooMany = 1500, Most = 1024 }).ShouldContain("One is at, in this project: 'd/1.sock'");
        LinesFor(new HostSocketAtFault("/opt/1.sock") { TooMany = 1500, Most = 1024 }).ShouldContain("One is at: '/opt/1.sock'");
    }

    [Fact]
    public void What_the_agent_is_told_never_holds_the_socket_or_its_program()
    {
        SandboxCheck check = new(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", Held("/opt/thing/s.sock", "python3")));

        check.Message.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
        check.ForUserOnly!.Split('\n').ShouldBe(LinesFor(Held("/opt/thing/s.sock", "python3")));
    }

    [Fact]
    public void A_host_socket_refusal_says_other_commands_may_run_and_this_one_can_be_tried_again()
    {
        // Issue #66: the reason is never kept, so it says nothing of the next command, and it never says commands can't run here.
        string message = SandboxMessages.For(SandboxReasons.HostSocketUnsafe);

        message.ShouldBe(
            "Saffron didn't run this command: it couldn't be sure of keeping it from other programs' sockets on this computer. Other commands may still run, and this one can be tried again. If it is refused again, don't keep trying in this turn; the file tools still work.");
        SandboxMessages.Cause(SandboxReasons.HostSocketUnsafe).ShouldBe(message);
    }

    [Theory]
    [InlineData(SandboxReasons.HostSocketsClosing)]
    [InlineData(SandboxReasons.SelfTestTimedOut)]
    public void A_start_that_may_work_the_next_time_never_says_commands_cannot_run_here(string reason)
    {
        // Issue #63.
        string message = SandboxMessages.For(reason);

        message.ShouldStartWith("Saffron didn't run this command: ");
        message.ShouldEndWith("ry it again.");
        SandboxMessages.Cause(reason).ShouldBe(message);
    }

    [Theory]
    [InlineData(SandboxReasons.SelfTestNeverEnds)]
    [InlineData(SandboxReasons.NetworkSelfTestNeverEnds)]
    public void A_self_test_that_keeps_running_out_of_time_says_when_it_runs_again(string reason)
    {
        string message = SandboxMessages.For(reason);

        message.ShouldContain($" {CommandRunner.SelfTestPause.TotalMinutes} minutes after the last check.");
        message.ShouldNotContain("ry it again");
        message.ShouldNotContain("Restart");
        SandboxMessages.Cause(reason).ShouldBe(message);
    }

    [Fact]
    public void A_network_self_test_that_keeps_running_out_of_time_says_other_commands_work()
    {
        SandboxMessages.For(SandboxReasons.NetworkSelfTestNeverEnds).ShouldEndWith(" Run it without the network; other commands and the file tools still work.");
        SandboxMessages.For(SandboxReasons.SelfTestNeverEnds).ShouldNotContain("other commands");
    }

    [Theory]
    [InlineData(SandboxReasons.GitFolderUnsafe, "deep/sub/.git", "A .git in this thread's folder is in the way.", "Its path there: 'deep/sub/.git'")]
    [InlineData(SandboxReasons.ReferencesElsewhere, "deep/sub/.git/config", "A git repository here keeps its branches outside its git folder.", "Its settings file: 'deep/sub/.git/config'")]
    [InlineData(SandboxReasons.ReferencesElsewhere, "a'\n\u202Eb/config", "A git repository here keeps its branches outside its git folder.", "Its settings file: 'a\uFFFD\uFFFD\uFFFDb/config'")]
    public void A_git_folder_refusal_says_where_it_is_to_the_user(string reason, string place, string first, string second)
    {
        string[] lines = SandboxMessages.For(reason, heldBy: place).Split('\n');

        lines.ShouldBe([SandboxMessages.For(reason), first, second]);
        lines[^2..].ShouldAllBe(line => line.Length <= Fits);
    }

    [Fact]
    public void The_path_of_a_git_folder_is_whole_or_cut_at_its_end_and_said_to_be()
    {
        string LastLine(string path) => SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: path).Split('\n')[^1];
        string whole = "a\n\u202E'b" + new string('x', SandboxMessages.LongestPath - 10) + "/.git";

        LastLine(whole).ShouldBe("Its path there: '" + whole.Replace("\n\u202E'", "\uFFFD\uFFFD\uFFFD", StringComparison.Ordinal) + "'");
        LastLine(new string('p', SandboxMessages.LongestPath + 1)).ShouldBe("Its path there begins: '" + new string('p', SandboxMessages.LongestPath) + "\u2026'");
    }

    [Fact]
    public void A_refusal_with_no_program_known_reads_as_before()
    {
        SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: null).ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe));
        SandboxMessages.For(SandboxReasons.ReferencesElsewhere, heldBy: null).ShouldBe(SandboxMessages.For(SandboxReasons.ReferencesElsewhere));
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, detail: null).ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
    }
}
