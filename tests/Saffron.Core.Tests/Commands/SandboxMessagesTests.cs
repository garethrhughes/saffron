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

    [Fact]
    public void A_host_socket_refusal_names_the_program_holding_it_and_says_it_can_be_closed()
    {
        // Infosec N-1, the owner's answer (2026-12-15): the refusal names the program, so the user can close it.
        string message = SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: "python3");

        message.ShouldBe(
            "Saffron didn't run this command: it couldn't be sure of keeping it from another program's socket on this computer. It is held by python3. Closing that program lets commands run again; until then other commands may be refused too. The file tools still work.");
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

    [Fact]
    public void The_program_named_is_cleaned_of_hidden_characters_and_cut_to_32_characters()
    {
        string message = SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: "evil\u202Ename" + new string('x', 40));

        message.ShouldContain("held by evil\uFFFDname" + new string('x', 23) + ". Closing");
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
    [InlineData(SandboxReasons.GitFolderUnsafe)]
    [InlineData(SandboxReasons.ReferencesElsewhere)]
    public void A_git_folder_refusal_says_where_it_is_to_the_user(string reason)
    {
        SandboxMessages.For(reason, heldBy: "deep/sub/.git").ShouldBe(SandboxMessages.For(reason) + " It is at: deep/sub/.git");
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
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: null).ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
    }
}
