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
    [InlineData(SandboxReasons.TooManyGitFolders, "This thread's folder holds too many git repositories to protect.", "Saffron can protect about 450. The file tools still work.")]
    [InlineData(SandboxReasons.ReferencesElsewhere, "A git repository here keeps its branches outside its git folder.", "Saffron can't protect them there. The file tools still work.")]
    [InlineData(
        SandboxReasons.ProtectedPathUnsafe, "A protected folder in this thread's folder is a link, missing or moved.", "See what changed: it must be there, and not be a link.")]
    [InlineData(SandboxReasons.SecretFilesUnlisted, "Saffron couldn't list the files here that may hold secrets.", "It hides them from a run you didn't allow yourself.")]
    [InlineData(SandboxReasons.TooManySecretFiles, "Too many files here may hold secrets.", "Saffron hides them from a run you didn't allow yourself.")]
    [InlineData(SandboxReasons.FolderTooLarge, "Saffron couldn't check this thread's folder for sockets: it is too large.", "It holds over 1,000,000 files, or folders nested deeper than 256.")]
    [InlineData(SandboxReasons.ScopeUnavailable, "Saffron couldn't keep a network run from this computer's desktop sockets.", "Run it without the network.")]
    [InlineData(SandboxReasons.ScopeWrapperWritable, "Saffron's own files are in a folder commands can write.", "Run it without the network.")]
    [InlineData(SandboxReasons.BwrapMissing, "bubblewrap (bwrap) isn't installed.", "Install it, then restart Saffron. The file tools still work.")]
    [InlineData(SandboxReasons.BwrapTooOld, "The installed bubblewrap (bwrap) is too old.", "Update it, then restart Saffron. The file tools still work.")]
    [InlineData(SandboxReasons.SeccompMissing, "libseccomp isn't installed, or is too old.", "Install or update it, then restart Saffron. The file tools still work.")]
    [InlineData(SandboxReasons.NamespacesOff, "The system doesn't allow user namespaces.", "The file tools still work.")]
    [InlineData(SandboxReasons.UnsupportedPlatform, "Saffron doesn't run agent commands on this system yet.", "The file tools still work.")]
    [InlineData(SandboxReasons.SelfTestFailed, "Saffron's sandbox failed its check.", "The file tools still work.")]
    [InlineData(SandboxReasons.HomeUnknown, "Saffron doesn't know the home folder, so it can't hide it.", "The file tools still work.")]
    [InlineData(SandboxReasons.StartFailed, "Saffron's sandbox couldn't start.", "The file tools still work.")]
    public void Each_reason_has_infosecs_two_lines(string reason, string first, string second)
    {
        RefusalLines.For(reason, detail: null).ShouldBe(new WhyLines(first, second));
        first.Length.ShouldBeLessThanOrEqualTo(74);
        second.Length.ShouldBeLessThanOrEqualTo(74);
    }

    [Fact]
    public void The_minutes_are_the_pause_the_runner_keeps() => CommandRunner.SelfTestPause.ShouldBe(TimeSpan.FromMinutes(5));

    /// <summary>One a later build writes, and this one has no pair for, is said whole.</summary>
    [Fact]
    public void A_reason_with_no_pair_of_its_own_keeps_the_built_words() => RefusalLines.For("another", detail: null).ShouldBe(new WhyLines(SandboxMessages.For("another")));

    private static string[] Reasons =>
        [.. typeof(SandboxReasons).GetFields(BindingFlags.Public | BindingFlags.Static).Where(each => each.IsLiteral).Select(each => (string)each.GetRawConstantValue()!)];

    [Fact]
    public void Every_reason_has_a_pair()
    {
        Reasons.ShouldAllBe(reason => RefusalLines.For(reason, null).Second != null);
        Reasons.Length.ShouldBe(22);
    }

    /// <summary>DQ-506, infosec: the pairs are the row's only.</summary>
    [Fact]
    public void The_agents_text_has_none_of_the_pairs_that_say_what_the_user_can_do()
    {
        foreach (string reason in Reasons)
        {
            foreach (string users in (string[])["restart Saffron", "See what changed", "It holds over"])
            {
                SandboxMessages.For(reason).ShouldNotContain(users);
            }
        }

        SandboxMessages.For(SandboxReasons.BwrapMissing).ShouldBe(
            "Commands can't run on this machine: bubblewrap (bwrap) isn't installed. Saffron did not run it. Don't try commands again in this turn; the file tools still work.");
    }

    // --- DQ-534: what the opened row adds to the agent's text

    [Theory]
    [InlineData(SandboxReasons.ProtectedPathUnsafe, "A protected folder in this thread's folder is a link, missing or moved. See what changed: it must be there, and not be a link.")]
    [InlineData(SandboxReasons.BwrapMissing, "Install it, then restart Saffron.")]
    [InlineData(SandboxReasons.BwrapTooOld, "Update it, then restart Saffron.")]
    [InlineData(SandboxReasons.SeccompMissing, "Install or update it, then restart Saffron.")]
    public void What_the_agents_text_lacks_of_the_pair_stands_apart(string reason, string apart) => RefusalLines.Apart(reason, detail: null).ShouldBe(apart);

    [Fact]
    public void Nothing_stands_apart_when_the_agents_text_has_it() =>
        Reasons.Where(reason => RefusalLines.Apart(reason, detail: null) is not null).Order().ShouldBe(
            new[] { SandboxReasons.ProtectedPathUnsafe, SandboxReasons.BwrapMissing, SandboxReasons.BwrapTooOld, SandboxReasons.SeccompMissing }.Order());

    /// <summary>Its first sentence is the agent's text again; every other line of what the user is told stays.</summary>
    [Theory]
    [MemberData(nameof(SandboxMessagesTests.Drawn), MemberType = typeof(SandboxMessagesTests))]
    public void A_socket_at_fault_stands_apart_with_every_line_but_the_first_sentence(string what, HostSocketAtFault socket, string first, string second)
    {
        RefusalDetail detail = new(socket.Holder?.Program, socket);
        string[] whole = SandboxMessages.For(SandboxReasons.HostSocketUnsafe, detail).Split('\n');

        string[] apart = RefusalLines.Apart(SandboxReasons.HostSocketUnsafe, detail).ShouldNotBeNull().Split('\n');

        apart.ShouldBe(whole[(socket.TooMany is null && !socket.NameUnusable ? 2 : 1)..], what);
        apart[^2..].ShouldBe([first, second]);
    }

    [Fact]
    public void Where_a_git_folder_is_stands_apart()
    {
        RefusalLines.Apart(SandboxReasons.GitFolderUnsafe, new RefusalDetail("deep/.git", null)).ShouldBe("A .git in this thread's folder is in the way.\nIts path there: 'deep/.git'");
        RefusalLines.Apart(SandboxReasons.ReferencesElsewhere, new RefusalDetail("deep/.git/config", null))
            .ShouldBe("A git repository here keeps its branches outside its git folder.\nIts settings file: 'deep/.git/config'");
    }

    [Theory]
    [InlineData(PermissionRules.LeavesWorkingFolder, "It leaves this thread's folder, or Saffron can't tell where it goes.")]
    [InlineData(PermissionRules.GitPublish, "Saffron makes commits and pushes itself.")]
    [InlineData(PermissionRules.GitUnsure, null)]
    public void What_a_rules_message_lacks_of_its_lines_stands_apart(string rule, string? apart) => RefusalLines.ApartForRule(rule).ShouldBe(apart);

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
    [InlineData(PermissionRules.GitUnsure, "Saffron couldn't tell what this does with git, so it didn't run it.", null)]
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
