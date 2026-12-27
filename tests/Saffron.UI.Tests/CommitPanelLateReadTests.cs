using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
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
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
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
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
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

        // The saves go one after another as they were turned, so this one waits for the held one.
        Task turningPush = TurnAsync("push");
        Shown("push").ShouldBeFalse();
        keeping.SetResult();
        await WithinAsync(turning);
        await WithinAsync(turningPush);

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

    private async Task<ReviewRuleEditor> EditRuleAsync()
    {
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.EditRuleCommand.ExecuteAsync(null)));
        ReviewRuleEditor editor = _harness.Ui.Run(() => _panel.RuleEditor).ShouldNotBeNull();
        await WithinAsync(_harness.Ui.RunAsync(() => editor.Checking));
        return editor;
    }

    [Fact]
    public async Task A_read_that_ends_after_a_rule_is_refused_keeps_the_reason_and_the_box()
    {
        await ShowAsync(State());
        ReviewRuleEditor editor = await EditRuleAsync();
        TaskCompletionSource end = Hold();
        _harness.World.ReviewRules.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.ReviewRules.ReadHeld.Task);
        _harness.World.ReviewRules.RefuseNextSet = "Mine is not an agent's name.";

        await WithinAsync(_harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null)));
        end.SetResult();
        await WithinAsync(read);

        _harness.Ui.Run(() => (editor.Problem, ReferenceEquals(_panel.RuleEditor, editor))).ShouldBe(("Mine is not an agent's name.", true));
    }

    [Fact]
    public async Task A_read_that_ends_after_a_rule_is_set_does_not_show_the_old_rule()
    {
        await ShowAsync(State());
        ReviewRuleEditor editor = await EditRuleAsync();
        _harness.Ui.Post(() => editor.Rows[0].Take("infosec", fromProject: false));
        _harness.Ui.Run(() => editor.Rows[0].Condition = "verdict == \"approved\"");
        await WithinAsync(_harness.Ui.RunAsync(() => editor.Checking));
        TaskCompletionSource end = Hold();
        _harness.World.ReviewRules.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.ReviewRules.ReadHeld.Task);

        await WithinAsync(_harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null)));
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
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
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

    // Infosec over issue #64: a draft of a tree that is gone, and a switch turned while the button is pressed or whose save fails.

    [Fact]
    public async Task A_draft_that_is_under_way_when_the_thread_works_again_is_cancelled()
    {
        _harness.World.CommitDrafts.Hold = Hold();
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State());
        await WithinAsync(_harness.World.CommitDrafts.FirstAsked.Task);
        _harness.World.CommitDrafts.LastToken.IsCancellationRequested.ShouldBeFalse();

        _harness.Ui.Post(_panel.Withdraw);

        _harness.World.CommitDrafts.LastToken.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public async Task A_draft_that_is_under_way_when_the_users_own_message_is_committed_is_cancelled()
    {
        _harness.World.CommitDrafts.Hold = Hold();
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await WithinAsync(_harness.World.CommitDrafts.FirstAsked.Task);
        _harness.Ui.Post(() => _panel.Message = "Mine");

        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));

        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.IsDrafting, _panel.Message)).ShouldBe((true, false, string.Empty));
        _harness.World.CommitDrafts.LastToken.IsCancellationRequested.ShouldBeTrue();
    }

    private static CommitState ToPush() => State(changes: false) with { LastCommit = new CommitMade(Head, Head[..7], "saffron/x", "Put model calls behind a Provider", WithoutReview: false, [], DateTimeOffset.UnixEpoch) };

    /// <summary>Shown with a message and a pull request text that can be sent.</summary>
    private async Task ReadyAsync(CommitState state)
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(state);
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.WantsPullRequest && _panel.CanSendPullRequest);
    }

    /// <summary>Turns a switch whose save waits; the source lets it be kept.</summary>
    private async Task<(Task Turning, TaskCompletionSource Keep)> BeginTurnAsync(string which)
    {
        TaskCompletionSource keep = Hold();
        Task started;
        if (which == "push")
        {
            _harness.World.Commits.SwitchHold = keep;
            started = _harness.World.Commits.SwitchStarted.Task;
        }
        else
        {
            _harness.World.PullRequests.SwitchHold = keep;
            started = _harness.World.PullRequests.SwitchStarted.Task;
        }

        Task turning = TurnAsync(which);
        await WithinAsync(started);
        return (turning, keep);
    }

    [Fact]
    public async Task Commit_pressed_while_the_pull_request_switch_is_being_turned_off_opens_none()
    {
        await ReadyAsync(State());
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync("pull request");

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.ShowsPullRequestEditor)).ShouldBe((CommitSentences.CommitAndPush, false));
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));

        CommitRequest sent = _harness.World.Commits.Requests.ShouldHaveSingleItem().Request;
        (sent.Push, sent.PullRequest).ShouldBe((true, null));
        keep.SetResult();
        await WithinAsync(turning);
    }

    [Fact]
    public async Task Push_pressed_while_the_pull_request_switch_is_being_turned_off_opens_none()
    {
        await ReadyAsync(ToPush());
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync("pull request");

        _harness.Ui.Run(() => _panel.PushButtonText).ShouldBe(CommitSentences.PushOffer);
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null)));

        _harness.World.Commits.Pushes.ShouldHaveSingleItem().PullRequest.ShouldBeNull();
        keep.SetResult();
        await WithinAsync(turning);
    }

    [Fact]
    public async Task Commit_pressed_while_the_push_switch_is_being_turned_off_neither_pushes_nor_opens_a_pull_request()
    {
        await ReadyAsync(State());
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync("push");

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.PullRequestOn, _panel.ShowsPullRequestEditor)).ShouldBe((CommitSentences.Commit, false, false));
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));

        CommitRequest sent = _harness.World.Commits.Requests.ShouldHaveSingleItem().Request;
        (sent.Push, sent.PullRequest).ShouldBe((false, null));
        keep.SetResult();
        await WithinAsync(turning);
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    public async Task Commit_without_review_while_a_switch_is_being_turned_neither_pushes_nor_opens_a_pull_request(string which)
    {
        await ReadyAsync(State());
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync(which);

        Task committing = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await WithinAsync(committing);

        CommitRequest sent = _harness.World.Commits.Requests.ShouldHaveSingleItem().Request;
        (sent.Push, sent.PullRequest).ShouldBe((false, null));
        keep.SetResult();
        await WithinAsync(turning);
    }

    private void FailTheNextSave(string which)
    {
        IOException failure = new("The fake was told to fail.");
        if (which == "push")
        {
            _harness.World.Commits.NextSwitchFailure = failure;
        }
        else
        {
            _harness.World.PullRequests.NextSwitchFailure = failure;
        }
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    public async Task A_switch_turned_off_whose_save_fails_stays_off_through_the_next_read(string which)
    {
        await ReadyAsync(State());
        FailTheNextSave(which);

        await WithinAsync(TurnAsync(which));
        bool afterTheFailure = Shown(which);
        await RefreshAsync();

        // The store still says on, and the read brings that; the panel keeps what the user chose, and its button says so.
        (afterTheFailure, Shown(which)).ShouldBe((false, false));
        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.WantsPullRequest)).ShouldBe((which == "push" ? CommitSentences.Commit : CommitSentences.CommitAndPush, false));
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    public async Task A_switch_whose_save_failed_can_be_turned_on_again(string which)
    {
        await ReadyAsync(State());
        FailTheNextSave(which);
        await WithinAsync(TurnAsync(which));

        await WithinAsync(TurnAsync(which));
        await RefreshAsync();

        Shown(which).ShouldBeTrue();
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    public async Task A_switch_turned_on_whose_save_fails_goes_back_off(string which)
    {
        await ShowAsync(State() with { PushOn = which != "push", PullRequest = State().PullRequest with { On = false } });
        FailTheNextSave(which);

        await WithinAsync(TurnAsync(which));

        Shown(which).ShouldBeFalse();
    }

    private static CommitState With(CommitState state, string which, bool on) => which switch
    {
        "push" => state with { PushOn = on },
        "pull request" => state with { PullRequest = state.PullRequest with { On = on } },
        "draft" => state with { PullRequest = state.PullRequest with { Draft = on } },
        _ => state with { PullRequest = state.PullRequest with { RemoveWhenMerged = on } },
    };

    [Theory]
    [InlineData("push", true, false)]
    [InlineData("pull request", true, false)]
    [InlineData("draft", true, true)]
    [InlineData("draft", false, false)]
    [InlineData("remove", true, true)]
    [InlineData("remove", false, false)]
    public async Task A_switch_whose_held_save_fails_says_so_and_a_later_read_can_move_it(string which, bool before, bool after)
    {
        await ShowAsync(With(State(), which, before));
        FailTheNextSave(which);
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync(which);
        Shown(which).ShouldBe(!before);

        keep.SetResult();
        await WithinAsync(turning);

        Shown(which).ShouldBe(after);
        _harness.Ui.Run(() => _panel.RefusalLine).ShouldBe(which is "push" or "pull request" ? CommitSentences.SwitchNotSavedOff : CommitSentences.SwitchNotSaved);

        // The store agrees with the panel, then another thread of the project turns the switch: each read is followed again.
        await ShowAsync(With(State(), which, after));
        Shown(which).ShouldBe(after);
        await ShowAsync(With(State(), which, !after));
        Shown(which).ShouldBe(!after);
    }

    [Fact]
    public async Task A_read_that_crossed_a_failed_save_does_not_stand_for_the_store_saying_off()
    {
        // The store said off when the read looked, then on was saved and the off after it was not: the store says on.
        await ShowAsync(With(State(), "push", on: false));
        (Task read, TaskCompletionSource end) = await BeginReadAsync();
        await WithinAsync(TurnAsync("push"));
        FailTheNextSave("push");
        await WithinAsync(TurnAsync("push"));

        end.SetResult();
        await WithinAsync(read);
        await RefreshAsync();

        Shown("push").ShouldBeFalse();
    }

    [Fact]
    public async Task Turning_a_switch_again_takes_the_line_of_its_failed_save_away()
    {
        await ShowAsync(State());
        FailTheNextSave("push");
        await WithinAsync(TurnAsync("push"));

        await WithinAsync(TurnAsync("push"));

        _harness.Ui.Run(() => (_panel.RefusalLine, _panel.PushOn)).ShouldBe((string.Empty, true));
    }

    [Fact]
    public async Task The_remove_switch_shows_on_again_when_the_engine_answers_off_and_still_holds_it_on()
    {
        await ShowAsync(With(State(), "remove", on: true));
        _harness.World.PullRequests.RemoveAnswersOffAndKeepsOn = true;
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync("remove");

        using (_harness.Ui.Hold())
        {
            Task answered = _harness.Ui.QueuedAsync();
            keep.SetResult();
            await answered;
        }

        await WithinAsync(turning);
        Shown("remove").ShouldBeTrue();
    }

    [Fact]
    public async Task A_read_that_begins_after_a_rule_is_refused_keeps_the_reason_while_the_box_is_open()
    {
        await ShowAsync(State());
        ReviewRuleEditor editor = await EditRuleAsync();
        _harness.World.ReviewRules.RefuseNextSet = "Mine is not an agent's name.";
        await WithinAsync(_harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null)));

        await RefreshAsync();

        _harness.Ui.Run(() => (editor.Problem, ReferenceEquals(_panel.RuleEditor, editor))).ShouldBe(("Mine is not an agent's name.", true));
    }

    [Fact]
    public async Task An_older_read_does_not_show_the_old_rule_when_the_read_after_the_save_failed()
    {
        await ShowAsync(State());
        ReviewRuleEditor editor = await EditRuleAsync();
        _harness.Ui.Post(() => editor.Rows[0].Take("infosec", fromProject: false));
        _harness.Ui.Run(() => editor.Rows[0].Condition = "verdict == \"approved\"");
        await WithinAsync(_harness.Ui.RunAsync(() => editor.Checking));
        TaskCompletionSource end = Hold();
        _harness.World.ReviewRules.ReadHold = end;
        Task read = _harness.Ui.RunAsync(_panel.RefreshAsync);
        await WithinAsync(_harness.World.ReviewRules.ReadHeld.Task);
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await WithinAsync(_harness.Ui.RunAsync(() => editor.SaveCommand.ExecuteAsync(null)));

        end.SetResult();
        await WithinAsync(read);

        _harness.Ui.Run(() => _panel.RuleSummary).ShouldContain("infosec");
    }

    [Fact]
    public async Task After_a_commit_only_a_read_begun_since_offers_or_drafts_the_next()
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        int drafts = _harness.World.CommitDrafts.Asked.Count;
        (Task older, TaskCompletionSource end) = await BeginReadAsync();

        // The read after the commit fails, so the older one is the only one to end.
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));
        _harness.Ui.Post(() => _panel.Message = "Again");
        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.CanCommit, _panel.CanCommitWithoutReview)).ShouldBe((true, false, false));
        _harness.Ui.Post(() => _panel.Message = string.Empty);
        end.SetResult();
        await WithinAsync(older);
        _harness.Ui.Run(() => (_panel.CanCommit, _panel.IsDrafting)).ShouldBe((false, false));
        _harness.World.CommitDrafts.Asked.Count.ShouldBe(drafts);

        _harness.World.Commits.ReadFailure = null;
        await ShowAsync(State("tree-2") with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        _harness.World.CommitDrafts.Asked.Count.ShouldBe(drafts + 1);
    }

    [Theory]
    [InlineData("push")]
    [InlineData("pull request")]
    public async Task Push_turned_off_while_it_is_being_turned_on_with_the_pull_request_switch_ends_off_and_never_shows_on_again(string held)
    {
        await ShowAsync(State() with { PushOn = false, PullRequest = State().PullRequest with { On = false } });
        TaskCompletionSource keep = Hold();
        Task started = held == "push" ? _harness.World.Commits.SwitchStarted.Task : _harness.World.PullRequests.SwitchStarted.Task;
        _harness.World.Commits.SwitchHold = held == "push" ? keep : null;
        _harness.World.PullRequests.SwitchHold = held == "push" ? null : keep;
        Task on = TurnAsync("pull request");
        await WithinAsync(started);
        List<(bool Push, bool PullRequest)> seen = [];
        Task off = TurnAsync("push");
        _harness.Ui.Post(() => _panel.PropertyChanged += (_, _) => seen.Add((_panel.PushOn, _panel.PullRequestOn)));

        keep.SetResult();
        await WithinAsync(on);
        await WithinAsync(off);
        await RefreshAsync();

        seen.ShouldAllBe(shown => !shown.Push && !shown.PullRequest);
        _harness.World.Commits.PushSwitches.ShouldBe([true, false]);
        _harness.World.PullRequests.PullRequestSwitches.ShouldBe([true, false]);
    }

    [Fact]
    public async Task What_a_switchs_save_came_to_is_posted_before_the_next_save_can_begin()
    {
        await ShowAsync(State() with { PushOn = false, PullRequest = State().PullRequest with { On = false } });
        (Task turning, TaskCompletionSource keep) = await BeginTurnAsync("pull request");
        Task save = _panel.SwitchSaves;
        List<bool> endedWhenPosted = [];
        _harness.Ui.Posting = () => endedWhenPosted.Add(save.IsCompleted);

        keep.SetResult();
        await WithinAsync(turning);
        _harness.Ui.Posting = null;

        // The next save waits for this one to end, so no result of a later turn can be posted ahead of it.
        endedWhenPosted.ShouldBe([false]);
    }

    [Fact]
    public async Task An_answer_that_comes_out_of_order_does_not_turn_on_what_the_user_turned_off_last()
    {
        await ShowAsync(State() with { PushOn = false, PullRequest = State().PullRequest with { On = false } });

        using (_harness.Ui.Hold())
        {
            // Nothing else runs while the dispatcher is held, so the commands are pressed from here.
            Task on = _panel.TogglePullRequestCommand.ExecuteAsync(null);
            Task off = _panel.TogglePushCommand.ExecuteAsync(null);
            await WithinAsync(Task.WhenAll(on, off));
            _harness.Ui.ReverseHeld().ShouldBe(2);
        }

        (Shown("push"), Shown("pull request")).ShouldBe((false, false));
        _harness.Ui.Run(() => _panel.CommitButtonText).ShouldBe(CommitSentences.Commit);
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("remove")]
    public async Task The_answer_to_a_switchs_first_turn_does_not_undo_the_turn_after_it(string which)
    {
        _harness.World.PullRequests.TokenState = HostTokenState.None;
        await ShowAsync(State());
        IAsyncRelayCommand command = which == "draft" ? _panel.ToggleDraftCommand : _panel.ToggleRemoveWhenMergedCommand;
        TaskCompletionSource keep = Hold();
        Task first;
        Task second;
        using (_harness.Ui.Hold())
        {
            // Its save has ended and its answer waits for the UI thread when the switch is pressed again.
            Task answered = _harness.Ui.QueuedAsync();
            first = command.ExecuteAsync(null);
            await answered;
            if (which == "draft")
            {
                await WithinAsync(first);
            }

            _harness.World.PullRequests.SwitchHold = keep;
            second = command.CanExecute(null) ? command.ExecuteAsync(null) : Task.CompletedTask;
        }

        // The draft switch takes the second press and keeps it; the remove switch takes none until its answer is shown.
        Shown(which).ShouldBe(which == "remove");
        keep.SetResult();
        await WithinAsync(Task.WhenAll(first, second));
        Shown(which).ShouldBe(which == "remove");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_drafting_line_goes_when_the_user_typed_and_the_draft_is_dropped(bool threadWorks)
    {
        _harness.World.CommitDrafts.Hold = Hold();
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State());
        await WithinAsync(_harness.World.CommitDrafts.FirstAsked.Task);
        _harness.Ui.Post(() => _panel.Message = "Mine");
        _harness.Ui.Run(() => _panel.DraftLine).ShouldBe(CommitSentences.Drafting);

        if (threadWorks)
        {
            _harness.Ui.Post(_panel.Withdraw);
        }
        else
        {
            await ShowAsync(State("tree-2"));
        }

        _harness.Ui.Run(() => (_panel.DraftLine, _panel.Message)).ShouldBe((CommitSentences.OwnMessage, "Mine"));
    }

    [Fact]
    public async Task A_panel_whose_last_read_failed_reads_again_when_it_is_next_shown()
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));
        _harness.World.Commits.ReadFailure = null;
        _harness.World.Commits.Set(State("tree-2") with { PushOn = false });
        int reads = _harness.World.Commits.Reads;

        // Shown all along: nothing is read. Closed and opened: read once.
        Task before = _harness.Ui.Run(() => _panel.ReadAgain);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        _harness.Ui.Run(() => _panel.ReadAgain).ShouldBeSameAs(before);
        _harness.Ui.Post(() => _panel.SetShown(false, open: false));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        _harness.Ui.Post(() => _panel.SetShown(false, open: false));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));

        _harness.World.Commits.Reads.ShouldBe(reads + 1);
    }

    /// <summary>Issue #65: the read after the commit failed, and then one that began before the commit ended well.</summary>
    [Fact]
    public async Task An_older_read_that_ends_after_the_failed_one_does_not_stop_the_panel_reading_again()
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        (Task older, TaskCompletionSource end) = await BeginReadAsync();
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));
        end.SetResult();
        await WithinAsync(older);
        _harness.Ui.Run(() => (_panel.CanCommit, _panel.ReadFailedLine)).ShouldBe((false, CommitSentences.ReadAfterCommitFailed.Line));
        _harness.World.Commits.ReadFailure = null;
        _harness.World.Commits.Set(State("tree-2") with { PushOn = false });
        int reads = _harness.World.Commits.Reads;

        // Still shown: nothing is read. Closed and opened: read once.
        Task before = _harness.Ui.Run(() => _panel.ReadAgain);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        _harness.Ui.Run(() => _panel.ReadAgain).ShouldBeSameAs(before);
        _harness.Ui.Post(() => _panel.SetShown(false, open: false));
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);

        _harness.World.Commits.Reads.ShouldBe(reads + 1);
        _harness.Ui.Run(() => (_panel.ReadFailedLine, _panel.ShowsReadFailed)).ShouldBe((string.Empty, false));
    }

    [Fact]
    public async Task Why_commit_is_off_is_not_said_while_the_read_after_the_commit_is_on_its_way()
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        TaskCompletionSource end = Hold();
        _harness.World.Commits.ReadHold = end;
        Task committing = _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null));
        await WithinAsync(_harness.World.Commits.ReadHeld.Task);

        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.CanCommit, _panel.ReadFailedLine)).ShouldBe((true, false, string.Empty));

        end.SetResult();
        await WithinAsync(committing);
    }

    /// <summary>With no commit made, Commit stays on after a failed read; once the thread works, there is no Commit to explain.</summary>
    [Fact]
    public async Task Why_commit_is_off_is_said_only_after_a_commit_and_while_there_is_one_to_make()
    {
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await ShowAsync(State() with { PushOn = false });
        await _harness.Ui.Until(() => !_panel.IsDrafting && _panel.CanCommit);
        _harness.World.Commits.ReadFailure = new IOException("The fake was told to fail.");
        await RefreshAsync();
        _harness.Ui.Run(() => (_panel.CanCommit, _panel.ReadFailedLine)).ShouldBe((true, string.Empty));

        await WithinAsync(_harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)));
        _harness.Ui.Run(() => _panel.ShowsReadFailed).ShouldBeTrue();
        _harness.Ui.Post(_panel.Withdraw);

        _harness.Ui.Run(() => _panel.ShowsReadFailed).ShouldBeFalse();
    }
}
