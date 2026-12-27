using Saffron.Contracts.Commits;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-277, DQ-278 and DQ-285: the refusals in three parts. They carry security facts, so the words are the designer's as infosec settled them on 2026-12-28 (feature 0047,
/// AC-5): that nothing was done, the setting's name, the large files' host, the way out and what the button leaves out are never behind Why.
/// </summary>
public sealed class CommitRefusalsTests
{
    private static string Parts(RefusalText text) => string.Join(" | ", text.What, text.Setting, text.DoText, text.Why, text.IsWarning ? "warn" : "danger");

    [Fact]
    public void A_refused_commit_says_what_happened_and_what_to_do()
    {
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramInTree) { Setting = "filter.x.clean" })).ShouldBe(
            "Nothing was committed: an agent could change what git would run. | filter.x.clean | Use a script outside the project instead. For sed, use a delimiter other than /. | It is in a folder an agent can change, or takes its code or a file from there. Git would run it as you, outside the sandbox. | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramLeftOut, "cannot run gpg"))).ShouldBe(
            "Nothing was committed: git couldn't find a program it runs. |  | Install it outside the project, or give the full path of one that is outside in your git settings. | Saffron had left folders of your PATH out: those that are relative or in this project, where an agent could put a program of that name. Git: cannot run gpg | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ConfigurationInTree))).ShouldBe(
            "Nothing was committed: an agent could change your git settings. |  | Move the settings file, or the file it includes, out of this project, or commit from a terminal. If it is outside already, or this project is your home folder, open Why. | The file is in this project's folder, or is named in a way Saffron can't follow, such as ~name/. If it is outside, write its path in full. If the project is your home folder, open a folder inside it that has its own repository. If ~/.gitconfig is a link into the project, make it a real file outside. | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true })).ShouldBe(
            "Nothing was committed: the repository's hooks changed since this thread started. |  | Saffron won't run them. Commit without hooks leaves out every hook, your own checks too, and doesn't push. Or look at what changed, then start a new thread or commit from a terminal, where they run. |  | danger");
        CommitRefusals.Of(new CommitRefused(CommitRefusal.HooksChanged)).DoText.ShouldBe("Saffron won't run them. Look at what changed, then start a new thread or commit from a terminal, where they run.");
    }

    [Theory]
    [InlineData(ProgramCause.PythonModule, "Add -P (Python 3.11 or later) or -I before -m or -c")]
    [InlineData(ProgramCause.QuotedFileName, "Remove the quotes around %f.")]
    public void The_two_causes_with_a_way_out_of_their_own_keep_it(ProgramCause cause, string wayOut)
    {
        CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramInTree) { Cause = cause }).DoText.ShouldStartWith(wayOut);
        CommitRefusals.Of(new PushRefused(PushRefusal.ProgramInTree) { Cause = cause }).DoText.ShouldStartWith(wayOut);
    }

    [Fact]
    public void A_refused_push_says_what_happened_and_what_to_do()
    {
        CommitRefusals.Of(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ProgramInTree) { Setting = "hook.x.command" }).What
            .ShouldBe("Nothing was pushed: an agent could change what git would run.");
        CommitRefusals.Of(new PushRefused(PushRefusal.ProgramLeftOut)).What.ShouldBe("Nothing was pushed: git couldn't find a program it runs.");
        CommitRefusals.Of(new PushRefused(PushRefusal.ConfigurationInTree)).DoText
            .ShouldBe("Move the settings file, or the file it includes, out of this project, or push from a terminal. If it is outside already, or this project is your home folder, open Why.");
        CommitRefusals.Of(new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true }).Line
            .ShouldBe("Nothing was pushed: the repository's hooks changed since this thread started. Saffron won't run them. Push without hooks leaves out every hook, your own checks too, and opens no pull request. If this repository uses Git LFS, its large files aren't uploaded: only their pointers are sent. Or look at what changed, then start a new thread or push from a terminal, where they run.");
        CommitRefusals.Of(new PushRefused(PushRefusal.HooksChanged)).DoText
            .ShouldBe("Saffron won't run them. Look at what changed, then start a new thread or push from a terminal, where they run.");
        Parts(CommitRefusals.Of(new PushRefused(PushRefusal.LfsAddressChanged) { LfsHost = "lfs.example.org" })).ShouldBe(
            "Nothing was pushed: where large files go changed since this thread started. |  | They would go to lfs.example.org. If that is right, push from a terminal. If not, undo the change to .lfsconfig. |  | warn");
        Parts(CommitRefusals.Of(new PushRefused(PushRefusal.LfsAddressChanged))).ShouldBe(
            "Nothing was pushed: Saffron can't read where large files would go. |  | It can't compare the address in .lfsconfig with this thread's start. If it is right, push from a terminal. If not, undo any change to .lfsconfig. |  | warn");
    }

    [Fact]
    public void A_refused_opening_says_what_happened_and_what_to_do() =>
        Parts(CommitRefusals.Of(new PullRequestRefused(PullRequestRefusal.DestinationChanged), PushUnavailable.None)).ShouldBe(
            "Nothing was opened: the remote leads to another repository now. |  | Check it, then open the pull request again. |  | warn");
}
