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

    [Fact]
    public void A_host_socket_refusal_names_the_program_holding_it_and_says_it_can_be_closed()
    {
        // Infosec N-1, the owner's answer (2026-12-15): the refusal names the program, so the user can close it.
        string message = SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: "python3");

        message.ShouldBe(
            "Commands can't run on this machine: a socket on this machine is at a path Saffron can't cover safely. It is held by python3; closing that program lets commands run again. Saffron did not run it. Don't try commands again in this turn; the file tools still work.");
    }

    [Fact]
    public void The_program_named_is_cleaned_of_hidden_characters_and_cut_to_32_characters()
    {
        string message = SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: "evil\u202Ename" + new string('x', 40));

        message.ShouldContain("held by evil\uFFFDname" + new string('x', 23) + ";");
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

    [Fact]
    public void A_self_test_that_never_ends_does_not_say_to_try_again()
    {
        string message = SandboxMessages.For(SandboxReasons.SelfTestNeverEnds);

        message.ShouldNotContain("ry it again");
        message.ShouldContain("Restart Saffron");
        SandboxMessages.Cause(SandboxReasons.SelfTestNeverEnds).ShouldBe(message);
    }

    [Fact]
    public void A_refusal_with_no_program_known_reads_as_before()
    {
        SandboxMessages.For(SandboxReasons.HostSocketUnsafe, heldBy: null).ShouldBe(SandboxMessages.For(SandboxReasons.HostSocketUnsafe));
    }
}
