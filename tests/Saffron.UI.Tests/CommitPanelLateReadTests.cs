using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Issue #64: the Commit panel reads the thread's state off the UI thread while the thread goes on and the user acts. Each test holds a
/// read once it has looked, lets something newer happen, then lets the read end: what is newer stays.
/// </summary>
public sealed class CommitPanelLateReadTests : IDisposable
{
    private const string Project = "project-1";

    private const string Head = "0123456789abcdef0123456789abcdef01234567";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly PullRequestView Open12 = new(12, "github.com", Draft: false, AlreadyOpen: false, ChecksLine.Waiting, MergeWatchLine.Off);

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public CommitPanelLateReadTests()
    {
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread)
        {
            PullRequests = _harness.World.PullRequests,
            Rules = _harness.World.ReviewRules,
        };
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState State(string tree = "tree-1", bool changes = true) =>
        new(Thread, CommitUnavailable.None, tree, changes ? [new("1", ChangeKind.Modified, "src/core/session.ts")] : [], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null)
        {
            ProjectId = Project,
            PushOn = true,
            Push = new PushFacts(PushUnavailable.None, "origin", "saffron/x", "saffron/x", Head, SomethingToPush: true, UpstreamSet: false) { Host = "github.com" },
            PullRequest = new PullRequestFacts(PullRequestUnavailable.None) { Host = "github.com", Repository = "octo-org/hello.world", RemoveWhenMergedOffered = true, On = true },
        };

    private static Task WithinAsync(Task task) => task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

    private static TaskCompletionSource Hold() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private Task RefreshAsync() => WithinAsync(_harness.Ui.RunAsync(_panel.RefreshAsync));

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        await RefreshAsync();
    }

    /// <summary>Begins a read and returns once it has looked; the source lets it end.</summary>
    private async Task<(Task Read, TaskCompletionSource End)> BeginReadAsync()
    {
        TaskCompletionSource end = Hold();
        _harness.World.Commits.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.Commits.ReadHeld.Task);
        return (read, end);
    }

    [Fact]
    public async Task A_read_that_ends_after_the_thread_works_again_offers_nothing()
    {
        _harness.World.Commits.Set(State());
        _harness.Ui.Post(() => _panel.SetShown(true));
        (Task read, TaskCompletionSource end) = await BeginReadAsync();

        _harness.Ui.Post(_panel.Withdraw);
        end.SetResult();
        await WithinAsync(read);

        _harness.Ui.Run(() => (_panel.IsOffered, _panel.HasChanges, _panel.CanCommit)).ShouldBe((false, false, false));

        // Nor does the diff leave the machine for a draft of what the thread is changing.
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_read_after_the_thread_stops_again_is_shown()
    {
        await ShowAsync(State());
        _harness.Ui.Post(_panel.Withdraw);

        await RefreshAsync();

        _harness.Ui.Run(() => _panel.HasChanges).ShouldBeTrue();
    }

    [Fact]
    public async Task Of_two_reads_that_cross_the_one_that_began_last_is_shown()
    {
        _harness.World.Commits.Set(State());
        (Task older, TaskCompletionSource end) = await BeginReadAsync();
        await ShowAsync(State(changes: false));

        end.SetResult();
        await WithinAsync(older);

        _harness.Ui.Run(() => (_panel.HasChanges, _panel.FileRows.Count)).ShouldBe((false, 0));
    }

    [Fact]
    public async Task An_older_read_is_shown_when_the_newer_one_failed()
    {
        _harness.World.Commits.Set(State());
        (Task older, TaskCompletionSource end) = await BeginReadAsync();
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await RefreshAsync();

        end.SetResult();
        await WithinAsync(older);

        _harness.Ui.Run(() => _panel.HasChanges).ShouldBeTrue();
    }

    private bool Shown(string which) => _harness.Ui.Run(() => which switch
    {
        "push" => _panel.PushOn,
        "pull request" => _panel.PullRequestOn,
        "draft" => _panel.DraftOn,
        _ => _panel.RemoveOn,
    });

    private Task TurnAsync(string which) => _harness.Ui.RunAsync(() => (which switch
    {
        "push" => _panel.TogglePushCommand,
        "pull request" => _panel.TogglePullRequestCommand,
        "draft" => _panel.ToggleDraftCommand,
        _ => _panel.ToggleRemoveWhenMergedCommand,
    }).ExecuteAsync(null));

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    [InlineData("draft")]
    [InlineData("remove")]
    public async Task A_read_that_ends_after_a_switch_is_turned_leaves_it_turned(string which)
    {
        await ShowAsync(State());
        bool before = Shown(which);
        (Task read, TaskCompletionSource end) = await BeginReadAsync();

        await WithinAsync(TurnAsync(which));
        end.SetResult();
        await WithinAsync(read);

        Shown(which).ShouldBe(!before);
    }

    [Theory]
    [InlineData("pull request")]
    [InlineData("draft")]
    [InlineData("remove")]
    public async Task A_read_that_begins_and_ends_while_a_switch_is_being_kept_leaves_it_turned(string which)
    {
        await ShowAsync(State());
        bool before = Shown(which);
        TaskCompletionSource keeping = Hold();
        _harness.World.PullRequests.SwitchHold = keeping;
        Task turning = TurnAsync(which);
        await WithinAsync(_harness.World.PullRequests.SwitchStarted.Task);

        await RefreshAsync();

        Shown(which).ShouldBe(!before);
        keeping.SetResult();
        await WithinAsync(turning);
        Shown(which).ShouldBe(!before);
    }

    [Fact]
    public async Task A_switch_that_is_kept_does_not_turn_back_another_turned_meanwhile()
    {
        await ShowAsync(State() with { PullRequest = State().PullRequest with { On = false } });
        TaskCompletionSource keeping = Hold();
        _harness.World.PullRequests.SwitchHold = keeping;
        Task turning = TurnAsync("pull request");
        await WithinAsync(_harness.World.PullRequests.SwitchStarted.Task);

        await WithinAsync(TurnAsync("push"));
        keeping.SetResult();
        await WithinAsync(turning);

        Shown("push").ShouldBeFalse();
    }

    [Fact]
    public async Task A_read_that_ends_after_the_saved_token_is_removed_does_not_bring_its_line_back()
    {
        _harness.World.PullRequests.TokenState = HostTokenState.Saved;
        await ShowAsync(State() with { PullRequest = State().PullRequest with { Opened = Open12 } });
        _harness.Ui.Run(() => _panel.ShowsTokenLine).ShouldBeTrue();
        TaskCompletionSource end = Hold();
        _harness.World.PullRequests.TokenReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.PullRequests.TokenReadHeld.Task);

        await WithinAsync(_harness.Ui.RunAsync(() => _panel.RemoveTokenCommand.ExecuteAsync(null)));
        end.SetResult();
        await WithinAsync(read);

        _harness.Ui.Run(() => _panel.ShowsTokenLine).ShouldBeFalse();
    }

    [Fact]
    public async Task A_read_that_ends_after_a_rule_is_refused_keeps_the_reason_and_the_box()
    {
        await ShowAsync(State());
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.EditRuleCommand.ExecuteAsync(null)));
        TaskCompletionSource end = Hold();
        _harness.World.ReviewRules.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.ReviewRules.ReadHeld.Task);
        _harness.World.ReviewRules.RefuseNextSet = "Mine is not an agent's name.";
        _harness.Ui.Post(() => _panel.RuleDraft = "Mine: ok == true");

        await WithinAsync(_harness.Ui.RunAsync(() => _panel.SaveRuleCommand.ExecuteAsync(null)));
        end.SetResult();
        await WithinAsync(read);

        _harness.Ui.Run(() => (_panel.RuleProblem, _panel.IsEditingRule, _panel.RuleDraft)).ShouldBe(("Mine is not an agent's name.", true, "Mine: ok == true"));
    }

    [Fact]
    public async Task A_read_that_ends_after_a_rule_is_set_does_not_show_the_old_rule()
    {
        await ShowAsync(State());
        TaskCompletionSource end = Hold();
        _harness.World.ReviewRules.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.ReviewRules.ReadHeld.Task);
        _harness.Ui.Post(() => _panel.RuleDraft = "infosec: verdict == \"approved\"");

        await WithinAsync(_harness.Ui.RunAsync(() => _panel.SaveRuleCommand.ExecuteAsync(null)));
        string set = _harness.Ui.Run(() => _panel.RuleSummary);
        end.SetResult();
        await WithinAsync(read);

        set.ShouldContain("infosec");
        _harness.Ui.Run(() => _panel.RuleSummary).ShouldBe(set);
    }

    [Fact]
    public async Task An_answer_about_hooks_does_not_bring_back_the_state_from_before_the_question()
    {
        CommitState asked = State() with { PushOn = false, HooksWillRun = true, Hooks = HooksAnswer.NotAsked };
        await ShowAsync(asked);
        Task committing = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        await ShowAsync(asked with { Tree = "tree-2" });

        // Skip the hooks, then Cancel "Commit without review": nothing is committed and nothing reads the state again.
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await _harness.Ui.Until(() => _harness.Dialogs.Current?.Title == CommitSentences.WithoutReviewTitle);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await WithinAsync(committing);
        _harness.Ui.Post(() => _panel.Message = "Put model calls behind a Provider");
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));

        _harness.World.Commits.Requests.ShouldHaveSingleItem().Request.Tree.ShouldBe("tree-2");
    }

    [Fact]
    public async Task An_openings_result_does_not_take_back_a_change_that_came_first()
    {
        await ShowAsync(State(changes: false) with
        {
            LastCommit = new CommitMade(Head, Head[..7], "saffron/x", "Put model calls behind a Provider", WithoutReview: false, [], DateTimeOffset.UnixEpoch),
            Push = State().Push with { SomethingToPush = false, UpstreamSet = true },
        });
        _harness.Ui.Post(() => _panel.SetShown(true));
        await _harness.Ui.Until(() => _panel.CanOfferOpen && _panel.CanSendPullRequest && !_panel.IsDraftingPullRequest);
        TaskCompletionSource opens = Hold();
        _harness.World.PullRequests.OpenHold = opens;
        TaskCompletionSource end = Hold();
        _harness.World.Commits.ReadHold = end;
        Task opening = _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null));
        await WithinAsync(_harness.World.PullRequests.OpenStarted.Task);

        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { Checks = new ChecksLine(ChecksStatus.Passed, 3, 3, 0, 0, []) }));
        opens.SetResult();
        await WithinAsync(_harness.World.Commits.ReadHeld.Task);

        _harness.Ui.Run(() => (_panel.OpenedLine, _panel.ChecksText)).ShouldBe((CommitSentences.OpenedPullRequest(12), "All 3 checks passed"));
        end.SetResult();
        await WithinAsync(opening);
    }
}
