using Saffron.Contracts.Commits;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-277, DQ-278 and DQ-285: the refusals in three parts, in the words the designer drew. They carry security facts, so the built words are shown until infosec has
/// confirmed these (<see cref="SecurityWords.Refusals"/>; feature 0047, AC-5).
/// </summary>
public sealed class CommitRefusalsTests
{
    private static string Parts(RefusalText text) => string.Join(" | ", text.What, text.Setting, text.DoText, text.Why, text.IsWarning ? "warn" : "danger");

    [Fact]
    public void A_refused_commit_in_the_frames_words()
    {
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramInTree) { Setting = "filter.x.clean" }, framesWords: true)).ShouldBe(
            "Nothing was committed: an agent could change a program git runs. | filter.x.clean | Use a script outside the project instead. For sed, use a delimiter other than /. | It is in a folder an agent can change, or takes its code or a file from there. Git would run it as you, outside the sandbox. | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramLeftOut, "cannot run gpg"), framesWords: true)).ShouldBe(
            "Nothing was committed: git couldn't find a program it runs. |  | Install it outside the project, or give its full path in your git settings. | Saffron had left folders of your PATH out: those that are relative or in this project, where an agent could put a program of that name. Git: cannot run gpg | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.ConfigurationInTree), framesWords: true)).ShouldBe(
            "Nothing was committed: an agent could change your git settings. |  | Move the settings file, or the file it includes, out of this project. Or commit from a terminal. | The file is in this project's folder, or is named in a way Saffron can't follow, such as ~name/. If it is outside, write its path in full. If the project is your home folder, open a folder inside it that has its own repository. If ~/.gitconfig is a link into the project, make it a real file outside. | danger");
        Parts(CommitRefusals.Of(new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true }, framesWords: true)).ShouldBe(
            "Nothing was committed: the repository's hooks changed since this thread started. |  | Saffron won't run them. Commit without them, start a new thread, or commit from a terminal. |  | danger");
        CommitRefusals.Of(new CommitRefused(CommitRefusal.HooksChanged), framesWords: true).DoText.ShouldBe("Saffron won't run them. Start a new thread, or commit from a terminal.");
    }

    [Theory]
    [InlineData(ProgramCause.PythonModule, "Add -P (Python 3.11 or later) or -I before -m or -c")]
    [InlineData(ProgramCause.QuotedFileName, "Remove the quotes around %f.")]
    public void The_two_causes_with_a_way_out_of_their_own_keep_it(ProgramCause cause, string wayOut)
    {
        CommitRefusals.Of(new CommitRefused(CommitRefusal.ProgramInTree) { Cause = cause }, framesWords: true).DoText.ShouldStartWith(wayOut);
        CommitRefusals.Of(new PushRefused(PushRefusal.ProgramInTree) { Cause = cause }, framesWords: true).DoText.ShouldStartWith(wayOut);
    }

    [Fact]
    public void A_refused_push_in_the_frames_words()
    {
        CommitRefusals.Of(new PushRefused(PushRefusal.Unavailable, Unavailable: PushUnavailable.ProgramInTree) { Setting = "hook.x.command" }, framesWords: true).What
            .ShouldBe("Nothing was pushed: an agent could change a program git runs.");
        CommitRefusals.Of(new PushRefused(PushRefusal.ProgramLeftOut), framesWords: true).What.ShouldBe("Nothing was pushed: git couldn't find a program it runs.");
        CommitRefusals.Of(new PushRefused(PushRefusal.ConfigurationInTree), framesWords: true).DoText
            .ShouldBe("Move the settings file, or the file it includes, out of this project. Or push from a terminal.");
        CommitRefusals.Of(new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true }, framesWords: true).Line
            .ShouldBe("Nothing was pushed: the repository's hooks changed since this thread started. Saffron won't run them. Push without them, start a new thread, or push from a terminal.");
        Parts(CommitRefusals.Of(new PushRefused(PushRefusal.LfsAddressChanged) { LfsHost = "lfs.example.org" }, framesWords: true)).ShouldBe(
            "Nothing was pushed: this thread changed where large files go. |  | They would go to lfs.example.org. If that is right, push from a terminal. If not, undo the change to .lfsconfig. |  | warn");
        Parts(CommitRefusals.Of(new PushRefused(PushRefusal.LfsAddressChanged), framesWords: true)).ShouldBe(
            "Nothing was pushed: Saffron can't read where large files would go. |  | It can't compare the address in .lfsconfig with this thread's start. If it is right, push from a terminal. If not, undo any change to .lfsconfig. |  | warn");
    }

    [Fact]
    public void A_refused_opening_in_the_frames_words() =>
        Parts(CommitRefusals.Of(new PullRequestRefused(PullRequestRefusal.DestinationChanged), PushUnavailable.None, framesWords: true)).ShouldBe(
            "Nothing was opened: the remote leads to another repository now. |  | Check it, then open the pull request again. |  | warn");

    [Fact]
    public void The_built_words_stand_until_infosec_has_confirmed_the_new_ones()
    {
        // Feature 0047, AC-5: whoever turns one on changes this too.
        (SecurityWords.Warnings, SecurityWords.Refusals, SecurityWords.Worktrees, SecurityWords.ProjectAgent).ShouldBe((false, false, false, false));

        RefusalText built = CommitRefusals.Of(new CommitRefused(CommitRefusal.HooksChanged) { OffersWithoutHooks = true });
        (built.What, built.DoText).ShouldBe(("The repository's hooks changed since this thread started, so Saffron won't run them. Nothing was committed.", "Start a new thread, or commit from a terminal."));
    }
}
