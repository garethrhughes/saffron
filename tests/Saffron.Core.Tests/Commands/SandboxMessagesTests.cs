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
    public void A_git_folder_that_cannot_be_protected_is_said_plainly(string reason, string message)
    {
        // ADR 0081: about this folder, never "commands can't run on this machine".
        SandboxMessages.For(reason).ShouldBe(message);
        SandboxMessages.Cause(reason).ShouldBe(message);
    }

    private const string Refused = "Saffron didn't run this command: it couldn't be sure of keeping it from another program's socket on this computer. ";
    private const string After = " Until then other commands may be refused too. The file tools still work. The socket's name: ";

    private static string RowFor(HostSocketAtFault socket) =>
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail(socket.Holder?.Program, socket));

    private static HostSocketAtFault Held(string name, string program, SocketHolderKind kind = SocketHolderKind.Program) =>
        new(name) { Holder = new SocketHolder(program, 4242, kind) };

    [Fact]
    public void A_host_socket_refusal_names_the_program_and_the_socket_and_says_to_close_the_program()
    {
        // Infosec N-1, the owner's answer (2026-12-15), and issue #31.
        RowFor(Held("/opt/thing/s.sock", "python3"))
            .ShouldBe(Refused + "It is held by python3 (process 4242). Close that program, then try again." + After + "/opt/thing/s.sock");
    }

    [Fact]
    public void A_socket_several_processes_hold_says_so()
    {
        RowFor(Held("/opt/s", "nginx") with { OtherHolders = 1 }).ShouldContain("It is held by nginx (process 4242) and 1 other process. Close them all, then try again.");
        RowFor(Held("/opt/s", "nginx") with { OtherHolders = 3 }).ShouldContain("It is held by nginx (process 4242) and 3 other processes. Close them all, then try again.");

        // Ending the build server alone would not close the socket, so its command is not offered.
        RowFor(Held("/opt/s", "MSBuild", SocketHolderKind.DotnetBuildServer) with { OtherHolders = 1 }).ShouldContain("(process 4242) and 1 other process. Close them all, then try again.");
    }

    [Fact]
    public void A_dotnet_build_server_is_said_to_be_one_with_the_command_that_ends_it()
    {
        RowFor(Held("/opt/s", "MSBuild", SocketHolderKind.DotnetBuildServer)).ShouldBe(
            Refused + "It is held by MSBuild (process 4242), a .NET build server. Once it is idle, `dotnet build-server shutdown` from the same .NET SDK ends it; or close that program. Then try again." + After + "/opt/s");
    }

    [Fact]
    public void A_dotnet_test_run_is_said_to_be_one_and_no_command_is_claimed_to_end_it()
    {
        string row = RowFor(Held("/opt/s", "dotnet", SocketHolderKind.DotnetTestRun));

        row.ShouldBe(Refused + "It is held by dotnet (process 4242), part of a .NET test run. Wait for that run to end, or stop it; if it is over, close that program. Then try again." + After + "/opt/s");
        row.ShouldNotContain("build-server");
    }

    [Fact]
    public void A_socket_no_program_can_be_found_for_says_that()
    {
        RowFor(new HostSocketAtFault("/opt/s")).ShouldBe(
            Refused + "Saffron can't see which program holds it. If you know which one does, close it, then try again." + After + "/opt/s");
    }

    [Fact]
    public void A_socket_file_with_a_name_saffron_cannot_use_says_to_delete_it()
    {
        RowFor(new HostSocketAtFault("/p/a\nb.sock") { NameUnusable = true }).ShouldBe(
            "Saffron didn't run this command: a socket file in this project has a name Saffron can't use, so it couldn't keep the command from it. Close the program that uses it, if one does, and delete the file, then try again." + After + "/p/a\uFFFDb.sock");
    }

    [Fact]
    public void Too_many_sockets_says_how_many_and_what_makes_them_fewer()
    {
        RowFor(new HostSocketAtFault("/p/1.sock") { TooMany = 1500, Most = 1024 }).ShouldBe(
            "Saffron didn't run this command: the folders it can see hold 1500 sockets, and Saffron can keep a command from at most 1024. Programs can leave socket files behind: delete the ones in this project that no program uses, or close programs that hold others, then try again. The file tools still work. One of them: /p/1.sock");
    }

    [Fact]
    public void A_sockets_name_and_its_programs_are_cleaned_and_cut_and_the_name_comes_last()
    {
        // Whoever made the socket chose both: neither may draw as nothing, or run on, and nothing follows the longer.
        string row = RowFor(Held("/p/\u202E\n" + new string('y', 300) + "/s.sock", "evil\u202Ename" + new string('x', 40)));

        row.ShouldContain("held by evil\uFFFDname" + new string('x', 23) + " (process 4242).");
        string name = row[(row.IndexOf(After, StringComparison.Ordinal) + After.Length)..];
        name.Length.ShouldBe(SandboxMessages.LongestPlace);
        name.ShouldStartWith("/p/\uFFFD\uFFFDyy");
        name.ShouldContain("y\u2026y");
        name.ShouldEndWith("y/s.sock");
    }

    [Fact]
    public void What_the_agent_is_told_never_holds_the_socket_or_its_program()
    {
        SandboxCheck check = new(SandboxReasons.HostSocketUnsafe, new RefusalDetail("python3", Held("/opt/thing/s.sock", "python3")));

        check.Message.ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
        check.ForUserOnly.ShouldBe(RowFor(Held("/opt/thing/s.sock", "python3")));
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

    [Fact]
    public void A_git_folder_refusal_says_where_it_is_to_the_user()
    {
        SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: "deep/sub/.git")
            .ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe) + " It is at: deep/sub/.git");
    }

    [Fact]
    public void The_place_of_a_git_folder_is_cleaned_of_hidden_characters_and_cut_in_the_middle()
    {
        string message = SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: "a\n\u202Eb" + new string('x', 300) + "/.git");

        string shown = message[(message.IndexOf("It is at: ", StringComparison.Ordinal) + 10)..];
        shown.Length.ShouldBe(SandboxMessages.LongestPlace);
        shown.ShouldStartWith("a\uFFFD\uFFFDbx");
        shown.ShouldContain("x\u2026x");
        shown.ShouldEndWith("x/.git");
    }

    [Fact]
    public void A_refusal_with_no_program_known_reads_as_before()
    {
        SandboxMessages.For(SandboxReasons.GitFolderUnsafe, heldBy: null).ShouldBe(SandboxMessages.For(SandboxReasons.GitFolderUnsafe));
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, detail: null).ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
    }
}
