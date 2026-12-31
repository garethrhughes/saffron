using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Testing;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0057, AC-2 in the Commit panel: one line over Push for the commits that Saffron didn't make, the list it opens, and Commit and Push as two presses while there is one. The words
/// blame nobody: that Saffron has no record of making them is all it knows.
/// </summary>
public sealed class OutsideCommitsPanelTests : IDisposable
{
    private const string Tree = "tree-1";
    private const string Head = "0123456789abcdef0123456789abcdef01234567";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly IReadOnlyList<ChangedFile> OneFile = [new("1", ChangeKind.Modified, "src/core/session.ts")];

    private static readonly OutsideCommit ByHand = new("abc1234", "by hand", [new OutsideCommitFile(ChangeKind.Added, "new.txt")], MoreFiles: 0);

    private static readonly PullRequestFacts OnGitHub = new(PullRequestUnavailable.None) { Host = "github.com", Repository = "ada/thing" };

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public OutsideCommitsPanelTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard)) { PullRequests = _harness.World.PullRequests };
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState State(OutsideCommits? outside, bool changes, bool pushOn = false, bool somethingToPush = true) =>
        new(Thread, CommitUnavailable.None, Tree, changes ? OneFile : [], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null)
        {
            Push = new PushFacts(PushUnavailable.None, "origin", "main", "main", Head, somethingToPush, UpstreamSet: true) { Outside = outside },
            PushOn = pushOn,
        };

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting);
    }

    private static OutsideCommit[] Several(int count) => [.. Enumerable.Repeat(ByHand, count)];

    public static TheoryData<OutsideCommits, string> Lines => new()
    {
        { new OutsideCommits(1, 1, [ByHand]), "The commit to push wasn't made by Saffron, and no review looked at it." },
        { new OutsideCommits(1, 5, [ByHand]), "1 of the 5 commits to push wasn't made by Saffron, and no review looked at it." },
        { new OutsideCommits(3, 5, Several(3)), "3 of the 5 commits to push weren't made by Saffron, and no review looked at them." },
        { new OutsideCommits(2, 2, Several(2)), "The 2 commits to push weren't made by Saffron, and no review looked at them." },
        { new OutsideCommits(1, null, [ByHand]), "1 commit new to this branch since the thread started wasn't made by Saffron, and no review looked at it." },
        { new OutsideCommits(2, null, Several(2)), "2 commits new to this branch since the thread started weren't made by Saffron, and no review looked at them." },
        { new OutsideCommits(3, 10_000, Several(3)) { OfIsAtLeast = true }, "3 of the 10,000 or more commits to push weren't made by Saffron, and no review looked at them." },
        { new OutsideCommits(10_000, 10_000, Several(OutsideCommits.MostListed)) { IsAtLeast = true }, "At least 10,000 of the commits to push weren't made by Saffron, and no review looked at them. Only the newest 50 were checked for things that the final files don't hold." },
        {
            new OutsideCommits(2, 5, [ByHand with { NotInTheEnd = 1 }, ByHand]),
            "2 of the 5 commits to push weren't made by Saffron, and no review looked at them. 1 of them holds something that the final files don't."
        },
        { new OutsideCommits(1, 1, [ByHand with { NotInTheEnd = 2 }]), "The commit to push wasn't made by Saffron, and no review looked at it. It holds something that the final files don't." },
        { new OutsideCommits(1, 1, [ByHand]) { NotLookedAt = ["a.txt"] }, "The commit to push wasn't made by Saffron, and no review looked at it. 1 file wasn't checked: git was told not to look at it." },
        {
            new OutsideCommits(1, 1, [ByHand]) { NotLookedAt = ["a.txt"], MoreNotLookedAt = 3 },
            "The commit to push wasn't made by Saffron, and no review looked at it. 4 files weren't checked: git was told not to look at them."
        },
        { new OutsideCommits(3, 7, Several(3)) { Earlier = 4 }, "3 of the 7 commits to push weren't made by Saffron, and no review looked at them. 4 more commits are from before this thread." },
        { new OutsideCommits(1, null, [ByHand]) { Earlier = 1 }, "1 commit new to this branch since the thread started wasn't made by Saffron, and no review looked at it. 1 more commit is from before this thread." },
        { new OutsideCommits(1, 10_000, [ByHand]) { OfIsAtLeast = true, Earlier = 9_998, EarlierIsAtLeast = true }, "1 of the 10,000 or more commits to push wasn't made by Saffron, and no review looked at it. 9,998 or more commits are from before this thread." },
        { new OutsideCommits(0, 6, []) { Earlier = 4 }, "4 of the 6 commits to push are from before this thread, and Saffron didn't make them." },
        { new OutsideCommits(0, 6, []) { Earlier = 1 }, "1 of the 6 commits to push is from before this thread, and Saffron didn't make it." },
        { new OutsideCommits(0, 1, []) { Earlier = 1 }, "The commit to push is from before this thread, and Saffron didn't make it." },
        { new OutsideCommits(0, 4, []) { Earlier = 4 }, "The 4 commits to push are from before this thread, and Saffron didn't make them." },
        { new OutsideCommits(0, 10_000, []) { OfIsAtLeast = true, Earlier = 10_000, EarlierIsAtLeast = true }, "At least 10,000 of the commits to push are from before this thread, and Saffron didn't make them." },
        {
            new OutsideCommits(52, 60, Several(OutsideCommits.MostListed)),
            "52 of the 60 commits to push weren't made by Saffron, and no review looked at them. Only the newest 50 were checked for things that the final files don't hold."
        },
        { OutsideCommits.Unread, "Saffron couldn't check which of the commits to push it made. Look at them before you push." },
    };

    [Theory]
    [MemberData(nameof(Lines), DisableDiscoveryEnumeration = true)]
    public async Task Over_push_one_line_says_how_many_commits_saffron_did_not_make(OutsideCommits outside, string line)
    {
        await ShowAsync(State(outside, changes: false));

        _harness.Ui.Run(() => (_panel.OutsideLine, _panel.ShowsPushOffer, _panel.ShowsStrips)).ShouldBe((line, true, true));
    }

    [Fact]
    public async Task With_none_there_is_no_line_and_commit_and_push_stays_one_press()
    {
        await ShowAsync(State(null, changes: true, pushOn: true));

        _harness.Ui.Run(() => (_panel.OutsideLine, _panel.ShowsOutsideList, _panel.ShowsPushToggle, _panel.CommitButtonText)).ShouldBe((string.Empty, false, true, CommitSentences.CommitAndPush));
    }

    [Fact]
    public async Task With_nothing_to_push_and_nothing_to_commit_there_is_no_line()
    {
        await ShowAsync(State(new OutsideCommits(1, 1, [ByHand]), changes: false, somethingToPush: false));

        _harness.Ui.Run(() => _panel.OutsideLine).ShouldBeEmpty();
    }

    [Fact]
    public async Task While_there_is_one_commit_and_push_are_two_presses()
    {
        OutsideCommits outside = new(1, 2, [ByHand]);
        await ShowAsync(State(outside, changes: true, pushOn: true) with { Push = State(outside, changes: true).Push with { PrePushHookWillRun = true }, Hooks = HooksAnswer.Run });

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.ShowsPushToggle, _panel.PrePushLine)).ShouldBe((CommitSentences.Commit, false, string.Empty));
        _harness.Ui.Run(() => _panel.OutsideLine).ShouldBe("1 of the 2 commits to push wasn't made by Saffron, and no review looked at it. Commit first, then push.");

        _harness.Ui.Run(() => _panel.Message = "Change it");
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.ShowsPushOffer);

        _harness.World.Commits.Requests.Single().Request.Push.ShouldBeFalse();
        _harness.World.Commits.Pushes.ShouldBeEmpty();
        _harness.Ui.Run(() => (_panel.RefusalLine, _panel.OutsideLine)).ShouldBe((string.Empty, "1 of the 2 commits to push wasn't made by Saffron, and no review looked at it."));
    }

    [Fact]
    public async Task With_only_earlier_ones_the_line_is_a_fact_and_commit_and_push_stays_one_press()
    {
        await ShowAsync(State(new OutsideCommits(0, 2, []) { Earlier = 2 }, changes: true, pushOn: true));

        _harness.Ui.Run(() => (_panel.OutsideLine, _panel.ShowsOutsideList, _panel.ShowsPushToggle, _panel.CommitButtonText)).ShouldBe(
            ("The 2 commits to push are from before this thread, and Saffron didn't make them.", false, true, CommitSentences.CommitAndPush));
    }

    [Theory]
    [InlineData(true, 1, 0, "1 changed file isn't in this commit, as Saffron keeps no copy of it: a.env.")]
    [InlineData(true, 2, 0, "2 changed files aren't in this commit, as Saffron keeps no copy of them: a.env, b.env.")]
    [InlineData(true, 3, 4, "7 changed files aren't in this commit, as Saffron keeps no copy of them: a.env, b.env, c.env and 4 more.")]
    [InlineData(false, 1, 0, "1 changed file isn't committed, as Saffron keeps no copy of it: a.env.")]
    [InlineData(false, 3, 1, "4 changed files aren't committed, as Saffron keeps no copy of them: a.env, b.env, c.env and 1 more.")]
    public async Task A_changed_file_saffron_has_no_copy_of_is_named_before_the_press(bool changes, int named, int more, string line)
    {
        await ShowAsync(State(null, changes) with { NoCopy = [.. "abc".Take(named).Select(letter => letter + ".env")], MoreNoCopy = more });

        _harness.Ui.Run(() => (string.Concat((_panel.NoCopyRuns ?? []).Select(run => run.Text)), _panel.ShowsWarnings, _panel.ShowsPushOffer)).ShouldBe((line, true, !changes));

        await ShowAsync(State(null, changes));
        _harness.Ui.Run(() => (_panel.NoCopyRuns?.Count ?? 0, _panel.ShowsWarnings)).ShouldBe((0, false));
    }

    [Fact]
    public async Task Actions_files_the_remote_has_already_are_a_fact_with_no_warning()
    {
        await ShowAsync(State(null, changes: false) with { PullRequest = OnGitHub with { ActionsAlreadyThere = true } });

        _harness.Ui.Run(() => (_panel.ActionsWarning, _panel.ActionsNote, _panel.ShowsWarnings)).ShouldBe(
            (string.Empty, "GitHub Actions files changed since the thread started. By this repository's record, the remote has them already.", true));
    }

    [Fact]
    public async Task What_was_read_goes_back_with_the_commit()
    {
        await ShowAsync(State(null, changes: true) with { Listed = "listed-1" });

        _harness.Ui.Run(() => _panel.Message = "Change it");
        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.Commits.Requests.Single().Request.Listed.ShouldBe("listed-1");
    }

    [Fact]
    public async Task While_there_is_one_a_pull_request_waits_for_the_push_too()
    {
        await ShowAsync(State(new OutsideCommits(1, 2, [ByHand]), changes: true, pushOn: true) with { PullRequest = OnGitHub with { On = true } });

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.ShowsPullRequestToggle, _panel.ShowsPullRequestEditor)).ShouldBe((CommitSentences.Commit, false, false));

        await ShowAsync(State(new OutsideCommits(1, 2, [ByHand]), changes: false) with { PullRequest = OnGitHub with { On = true } });

        _harness.Ui.Run(() => (_panel.PushButtonText, _panel.ShowsPullRequestToggle)).ShouldBe((CommitSentences.PushAndOpen, true));
    }

    [Fact]
    public async Task Once_a_branch_with_no_commit_of_saffrons_is_pushed_a_pull_request_is_offered()
    {
        await ShowAsync(State(null, changes: false, somethingToPush: false) with { PullRequest = OnGitHub, HasPushed = true });

        _harness.Ui.Run(() => _panel.ShowsOpenOffer).ShouldBeTrue();
    }

    [Fact]
    public async Task The_line_opens_the_list_of_the_commits_with_their_files()
    {
        OutsideCommits outside = new(52, 60,
        [
            new OutsideCommit("abc1234", "takes it out", [new(ChangeKind.Deleted, "secret.txt")], MoreFiles: 0),
            new OutsideCommit("def5678", "holds it", [new(ChangeKind.Added, "secret.txt", InTheEnd.Gone), new(ChangeKind.Modified, "a.txt", InTheEnd.Changed)], MoreFiles: 3) { NotInTheEnd = 2 },
            new OutsideCommit("0a0a0a0", "empty", [], MoreFiles: 0),
            new OutsideCommit("1b1b1b1", "large", [], MoreFiles: 0) { IsUnread = true },
        ])
        {
            NotLookedAt = ["README.md"],
            MoreNotLookedAt = 2,
        };
        await ShowAsync(State(outside, changes: false));

        _harness.Ui.Run(() => _panel.ShowsOutsideList).ShouldBeTrue();
        Task shown = _harness.Ui.RunAsync(() => _panel.ShowOutsideCommitsCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);

        DialogRequest dialog = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        (dialog.Title, dialog.Caption, dialog.IsAskedFor, dialog.Buttons.Single().Text, dialog.CancelButton).ShouldBe(("Commits not made by Saffron", "52 of the 60 commits to push", true, "Close", 0));
        string.Concat(dialog.Body.Select(run => run.Text)).ShouldBe("Saffron has no record of making these, and it can't tell who did. No review looked at them.");
        dialog.Warnings.Select(warning => string.Concat(warning.Select(run => run.Text))).ShouldBe(
        [
            "1 of them holds something that the final files don't. A push sends that too, and it stays in the history.",
            "Only the newest 4 were checked for things that the final files don't hold.",
        ]);
        string.Join('\n', dialog.Text!.Rows.Select(row => row.Text)).ShouldBe("""
            abc1234  takes it out
                Deleted   secret.txt

            def5678  holds it
                Added     secret.txt  (gone since)
                Modified  a.txt  (changed since)
                and 3 more files

            0a0a0a0  empty
                No files

            1b1b1b1  large
                Saffron couldn't read all of what this one changed

            and 48 more commits

            Not checked, as git was told not to look at them:
                README.md
                and 2 more files
            """);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await shown.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.World.Commits.Pushes.ShouldBeEmpty();
    }

    [Fact]
    public async Task What_cannot_be_told_has_a_line_and_no_list_and_still_takes_two_presses()
    {
        await ShowAsync(State(OutsideCommits.Unread, changes: true, pushOn: true));

        _harness.Ui.Run(() => (_panel.ShowsOutsideList, _panel.ShowsPushToggle, _panel.CommitButtonText)).ShouldBe((false, false, CommitSentences.Commit));
    }

    [Fact]
    public void A_push_left_for_its_own_press_says_so()
    {
        CommitSentences.RefusedPush(new PushRefused(PushRefusal.CommitsNotMadeBySaffron)).ShouldBe("Not pushed yet: a commit on this branch wasn't made by Saffron. Look at it, then push.");
    }
}
