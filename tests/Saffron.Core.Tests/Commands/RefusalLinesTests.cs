using System.Reflection;
using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>The two lines under a row Saffron didn't run (feature 0047, D-2; infosec's words, D-S23 and D-S26).</summary>
public sealed class RefusalLinesTests
{
    [Theory]
    [InlineData(SandboxReasons.HostSocketsClosing, "Other programs kept closing sockets while this command was starting.", "Commands can still run. Try it again.")]
    [InlineData(SandboxReasons.SelfTestTimedOut, "The check of its sandbox took too long.", "This computer may be very busy. Try it again.")]
    [InlineData(SandboxReasons.SelfTestNeverEnds, "The check of its sandbox keeps running out of time.", "The first command 5 minutes after the last check tries it again.")]
    [InlineData(
        SandboxReasons.NetworkSelfTestNeverEnds, "The check of its sandbox for network runs keeps running out of time.", "Run it without the network, or try again 5 minutes after the last check.")]
    [InlineData(SandboxReasons.HostSocketUnsafe, "Saffron couldn't be sure of keeping it from other programs' sockets.", "Other commands may still run. This one can be tried again.")]
    [InlineData(SandboxReasons.GitFolderUnsafe, "Saffron couldn't protect a git repository inside this thread's folder.", "A .git there is a link, can't be read, or has a name it can't use.")]
    [InlineData(SandboxReasons.TooManyGitFolders, "This thread's folder holds too many git repositories to protect.", "Saffron can protect about 500. The file tools still work.")]
    [InlineData(SandboxReasons.ReferencesElsewhere, "A git repository here keeps its branches outside its git folder.", "Saffron can't protect them there. The file tools still work.")]
    public void Each_reason_has_infosecs_two_lines(string reason, string first, string second)
    {
        RefusalLines.For(reason, detail: null).ShouldBe(new WhyLines(first, second));
        first.Length.ShouldBeLessThanOrEqualTo(74);
        second.Length.ShouldBeLessThanOrEqualTo(74);
    }

    [Fact]
    public void The_minutes_are_the_pause_the_runner_keeps() => CommandRunner.SelfTestPause.ShouldBe(TimeSpan.FromMinutes(5));

    [Theory]
    [InlineData(SandboxReasons.ProtectedPathUnsafe)]
    [InlineData(SandboxReasons.FolderTooLarge)]
    [InlineData(SandboxReasons.ScopeUnavailable)]
    [InlineData(SandboxReasons.ScopeWrapperWritable)]
    [InlineData(SandboxReasons.BwrapMissing)]
    [InlineData(SandboxReasons.BwrapTooOld)]
    [InlineData(SandboxReasons.SeccompMissing)]
    [InlineData(SandboxReasons.NamespacesOff)]
    [InlineData(SandboxReasons.SelfTestFailed)]
    [InlineData(SandboxReasons.UnsupportedPlatform)]
    [InlineData(SandboxReasons.HomeUnknown)]
    [InlineData(SandboxReasons.StartFailed)]
    public void A_reason_with_no_pair_of_its_own_keeps_the_built_words(string reason) =>
        RefusalLines.For(reason, detail: null).ShouldBe(new WhyLines(SandboxMessages.For(reason)));

    [Fact]
    public void Every_reason_is_one_or_the_other()
    {
        IEnumerable<string> reasons = typeof(SandboxReasons).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!);

        reasons.ShouldAllBe(reason => RefusalLines.For(reason, null).First.Length > 0);
        reasons.Count().ShouldBe(20);
    }

    [Theory]
    [MemberData(nameof(SandboxMessagesTests.Drawn), MemberType = typeof(SandboxMessagesTests))]
    public void A_socket_at_fault_keeps_its_own_pair(string what, HostSocketAtFault socket, string first, string second) =>
        RefusalLines.For(SandboxReasons.HostSocketUnsafe, new RefusalDetail(socket.Holder?.Program, socket)).ShouldBe(new WhyLines(first, second), what);

    [Fact]
    public void A_git_folder_in_the_way_is_named_in_the_second_line_only()
    {
        RefusalLines.For(SandboxReasons.GitFolderUnsafe, new RefusalDetail("deep/\n'sub/.git", null))
            .ShouldBe(new WhyLines("A .git in this thread's folder is in the way.", "Its path there: 'deep/\uFFFD\uFFFDsub/.git'"));

        // Where its settings file is stays in the opened text.
        RefusalLines.For(SandboxReasons.ReferencesElsewhere, new RefusalDetail("deep/.git/config", null)).Second.ShouldBe("Saffron can't protect them there. The file tools still work.");
    }

    [Theory]
    [InlineData(PermissionRules.LeavesWorkingFolder, "It leaves this thread's folder, or Saffron can't tell where it goes.", "Commands run inside it: use paths inside this thread's folder.")]
    [InlineData(PermissionRules.GitUnsure, "Saffron couldn't tell what this command does with git, so it didn't run it.", null)]
    [InlineData(PermissionRules.GitPublish, "Saffron makes commits and pushes itself. Agents can't.", null)]
    public void A_fixed_rule_that_refuses_a_command_has_its_lines(string rule, string first, string? second) =>
        RefusalLines.ForRule(rule).ShouldBe(new WhyLines(first, second));

    [Fact]
    public void Another_rule_has_none() => RefusalLines.ForRule(PermissionRules.GitDir).ShouldBeNull();

    [Fact]
    public void A_request_that_was_not_saved_and_an_end_that_was_not_read_have_theirs()
    {
        RefusalLines.RequestNotSaved.ShouldBe(new WhyLines("Saffron couldn't save this request, so it didn't run.", "Ask the agent to try again."));
        RefusalLines.StatusUnknown.ShouldBe(new WhyLines("Saffron couldn't read how this command ended.", "It doesn't count as passed. Run it again."));
    }
}
