using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0036 (slice 5c; frame WsDone): the Commit panel's pull request. The PR switch, remembered per project, turns push on and
/// says why it is not offered (AC-1, AC-7; DQ-249); the title and body editor, drafted through the engine and sent exactly as edited
/// (AC-5; DQ-250); "Open as a draft" (AC-6; DQ-251); the primary button's words, progress, Cancel and a sentence per refusal (AC-7,
/// AC-8; DQ-252); the token dialog and the saved token's line (AC-3; DQ-253); the pull request once open: its link, the already-open
/// line, the checks line with Wait again, the merge watch's switch and line (AC-10, AC-11, AC-14; DQ-254 to DQ-257); and the GitHub
/// Actions warning (AC-17; DQ-258).
/// </summary>
public sealed class PullRequestPanelTests : IDisposable
{
    private const string Tree = "tree-1";

    private const string Head = "0123456789abcdef0123456789abcdef01234567";

    private const string Branch = "saffron/provider-interface";

    private const string Message = "Put model calls behind a Provider\n\nCore asks the provider for its models.";

    private static readonly ThreadId Thread = new("0123456789abcdef0123456789abcdef");

    private static readonly string[] LinkThenHint = ["div:pull request draft offer", "button:Draft it", "span:pull request hint"];

    private static readonly IReadOnlyList<ChangedFile> OneFile = [new("1", ChangeKind.Modified, "src/core/session.ts")];

    private static readonly PushFacts ToOrigin = new(PushUnavailable.None, "origin", Branch, Branch, Head, SomethingToPush: true, UpstreamSet: false) { Host = "github.com" };

    private static readonly PullRequestFacts OnGitHub = new(PullRequestUnavailable.None) { Host = "github.com", Repository = "octo-org/hello.world", RemoveWhenMergedOffered = true };

    private static readonly PullRequestView Open12 = new(12, "github.com", Draft: false, AlreadyOpen: false, ChecksLine.Waiting, MergeWatchLine.Off);

    private readonly Harness _harness = new();
    private readonly CommitViewModel _panel;

    public PullRequestPanelTests()
    {
        _harness.World.CommitDrafts.Draft = Message;
        _panel = new CommitViewModel(_harness.World.Commits, _harness.World.CommitDrafts, _harness.Ui, _harness.Dialogs, Thread, new CardPointerGuard(_harness.Time, _harness.Keyboard))
        {
            PullRequests = _harness.World.PullRequests,
        };
    }

    public void Dispose()
    {
        _panel.Dispose();
        _harness.Dispose();
    }

    private static CommitState WithChanges(PullRequestFacts pullRequest, bool pushOn = true) =>
        new(Thread, CommitUnavailable.None, Tree, OneFile, MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: null)
        {
            Push = ToOrigin,
            PushOn = pushOn,
            PullRequest = pullRequest,
        };

    private static readonly CommitMade Made = new(Head, Head[..7], Branch, "Put model calls behind a Provider", WithoutReview: false, [], DateTimeOffset.UnixEpoch);

    private static CommitState NothingToCommit(PullRequestFacts pullRequest, bool somethingToPush) =>
        new(Thread, CommitUnavailable.None, Tree, [], MoreFiles: 0, new ReviewCheck(Met: true, []), LastCommit: Made)
        {
            Push = ToOrigin with { SomethingToPush = somethingToPush, UpstreamSet = !somethingToPush },
            PullRequest = pullRequest,
        };

    // A tuple compares a list it holds by reference, so a recorded list is compared as its joined values.
    private static string Listed<T>(IEnumerable<T> values) => string.Join(",", values);

    // As ShowAsync, while the pull request's draft is held: once the commit message is in and the draft has started.
    private async Task ShowHeldAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.World.PullRequests.DraftStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting && _panel.IsDraftingPullRequest);
    }

    private async Task ShowAsync(CommitState state)
    {
        _harness.World.Commits.Set(state);
        _harness.Ui.Post(() => _panel.SetShown(true, open: true));
        await _harness.Ui.RunAsync(_panel.RefreshAsync).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.HasArrived && !_panel.IsDrafting && !_panel.IsDraftingPullRequest);
    }

    /// <summary>ADR 0075, amendment 8: "Push without hooks" says push and no more, whatever the switch under it.</summary>
    [Fact]
    public async Task Push_without_hooks_opens_no_pull_request_though_the_switch_is_on()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        _harness.Time.Advance(Saffron.UI.Threads.CardPointerGuard.Length);

        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.PushedLine.Length > 0);

        _harness.World.Commits.Pushes.Select(push => (push.WithoutHooks, Opens: push.PullRequest is not null)).ShouldBe([(false, true), (true, false)]);
    }

    /// <summary>Feature 0047, H-S10: the refusal names the push button as it is, with the switch on and off.</summary>
    [Fact]
    public async Task A_push_with_nothing_to_leave_out_names_its_button_as_the_switch_makes_it()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksChanged) { OffersWithoutHooks = true };
        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.WithoutHooksText.Length > 0 && _panel.CanGoWithoutHooks);
        _harness.Time.Advance(Saffron.UI.Threads.CardPointerGuard.Length);
        _harness.World.Commits.NextPushRefusal = new PushRefused(PushRefusal.HooksNotChanged);
        await _harness.Ui.RunAsync(() => _panel.GoWithoutHooksCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _panel.Refusal is { IsWarning: true } && !_panel.IsPushing);
        _harness.Ui.Run(() => (_panel.PushButtonText, _panel.Refusal!.DoText)).ShouldBe(("Push and open PR", "Press Push and open PR again. Any git hooks will run."));

        await _harness.Ui.RunAsync(() => _panel.TogglePullRequestCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => (_panel.PushButtonText, _panel.Refusal!.DoText)).ShouldBe(("Push", "Press Push again. Any git hooks will run."));

        await _harness.Ui.RunAsync(() => _panel.TogglePullRequestCommand.ExecuteAsync(null));
        _harness.Ui.Run(() => (_panel.PushButtonText, _panel.Refusal!.DoText)).ShouldBe(("Push and open PR", "Press Push and open PR again. Any git hooks will run."));
    }

    /// <summary>Infosec over feature 0037's stream C, L-3: the pull request's text is drafted from the diff too, so it is held as the message is.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_drafts_are_held_neither_the_message_nor_the_pull_request_is_drafted_and_the_users_act_starts_them(bool hasChanges)
    {
        _harness.World.PullRequests.DraftHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(_panel.HoldDrafts);

        // With nothing to commit the pull request is drafted from the branch, with no message before it.
        await ShowAsync(hasChanges ? WithChanges(OnGitHub with { On = true }) : NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));

        _harness.Ui.Run(() => (_panel.PullRequestOn, _panel.IsDrafting, _panel.IsDraftingPullRequest)).ShouldBe((true, false, false));
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();

        // DQ-437: said under the pull request's fields too.
        _harness.Ui.Run(() => (_panel.PullRequestHint, _panel.PullRequestTitle, _panel.ShowsPullRequestProblem)).ShouldBe(("Not drafted yet.", string.Empty, false));

        _harness.Ui.Post(_panel.AllowDrafts);
        await _harness.World.PullRequests.DraftStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.World.CommitDrafts.Asked.Count.ShouldBe(hasChanges ? 1 : 0);
        _harness.Ui.Run(() => _panel.PullRequestHint).ShouldBe(CommitSentences.DraftingPullRequest);
        _harness.World.PullRequests.DraftHold.SetResult();
    }

    /// <summary>DQ-533: with nothing to commit there is no "Draft a message", so "Draft it" stands beside "Not drafted yet." and starts the pull request's text alone.</summary>
    [Fact]
    public async Task With_nothing_to_commit_draft_it_starts_the_pull_requests_text_alone()
    {
        _harness.World.PullRequests.DraftHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        _harness.Ui.Run(() => (_panel.PullRequestHint, _panel.ShowsPullRequestDraftOffer, _panel.ShowsPullRequestHint)).ShouldBe(("Not drafted yet.", true, false));

        _harness.Ui.Post(() => _panel.DraftPullRequestCommand.Execute(null));

        await _harness.World.PullRequests.DraftStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.Ui.Run(() => (_panel.ShowsPullRequestDraftOffer, _panel.ShowsPullRequestHint)).ShouldBe((false, true));
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
        _harness.World.PullRequests.DraftHold.SetResult();
    }

    /// <summary>DQ-533: the panel draws the link while the model offers it, and the plain sentence otherwise.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_link_beside_not_drafted_yet_is_drawn_only_while_it_is_offered(bool hasChanges)
    {
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(hasChanges ? WithChanges(OnGitHub with { On = true }) : NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        CommitView view = _harness.Ui.Run(() =>
        {
            PopoverHeightTests.Prepare();
            return new CommitView { BindingContext = _panel };
        });

        bool[] drawn = _harness.Ui.Run(() => LinkThenHint.Select(id => IsDrawn(view, id)).ToArray());

        drawn.ShouldBe([!hasChanges, !hasChanges, hasChanges]);
    }

    private static bool IsDrawn(CommitView view, string id)
    {
        for (Element? at = view.GetVisualTreeDescendants().OfType<VisualElement>().Single(each => DesignId.GetId(each) == id); at is not null && at != view; at = at.Parent)
        {
            if (at is VisualElement { IsVisible: false })
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>DQ-533: with something to commit the text is made from the commit's message, so "Draft a message" starts both and there is no second link.</summary>
    [Fact]
    public async Task With_something_to_commit_the_one_link_is_draft_a_message()
    {
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Run(() => (_panel.ShowsDraftOffer, _panel.PullRequestHint, _panel.ShowsPullRequestDraftOffer, _panel.ShowsPullRequestHint)).ShouldBe((true, "Not drafted yet.", false, true));
    }

    public static TheoryData<string> PanelCommands => [.. typeof(CommitViewModel).GetProperties()
        .Where(property => property.PropertyType.IsAssignableTo(typeof(System.Windows.Input.ICommand))).Select(property => property.Name)];

    /// <summary>A tool that works only through accessibility actions presses no key and no pointer button: every command of the panel lets the drafts go.</summary>
    [Theory]
    [MemberData(nameof(PanelCommands))]
    public async Task Every_command_of_the_panel_starts_a_held_draft(string command)
    {
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(WithChanges(OnGitHub));
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();

        _harness.Ui.Post(() => ((System.Windows.Input.ICommand)typeof(CommitViewModel).GetProperty(command)!.GetValue(_panel)!).Execute(null));

        await _harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Typing_a_message_lets_the_pull_requests_held_draft_follow_it()
    {
        _harness.World.PullRequests.DraftHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.Ui.Post(_panel.HoldDrafts);
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Post(() => _panel.Message = "Mine");
        _harness.Ui.Post(_panel.MessageBoxLeft);

        await _harness.World.PullRequests.DraftStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        _harness.World.CommitDrafts.Asked.ShouldBeEmpty();
        _harness.World.PullRequests.DraftHold.SetResult();
    }

    // AC-1, AC-7 (DQ-249): the PR switch.

    [Fact]
    public async Task On_github_the_pr_switch_is_offered_off_the_first_time_with_its_caption()
    {
        await ShowAsync(WithChanges(OnGitHub));

        _harness.Ui.Run(() => (_panel.ShowsPullRequestToggle, _panel.PullRequestOn, _panel.PullRequestCaption))
            .ShouldBe((true, false, "In octo-org/hello.world on GitHub"));
    }

    [Fact]
    public async Task The_pr_switch_caption_shows_hidden_characters_in_the_repository_name()
    {
        await ShowAsync(WithChanges(OnGitHub with { Repository = "octo-org/hello\u202E.world" }));

        _harness.Ui.Run(() => _panel.PullRequestCaption).ShouldBe("In octo-org/hello\uFFFD.world on GitHub");
    }

    [Fact]
    public async Task The_pr_switch_starts_as_the_project_last_left_it()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Run(() => _panel.PullRequestOn).ShouldBeTrue();
    }

    [Theory]
    [InlineData(PullRequestUnavailable.OtherHost, "Pull requests for this host come in a later update")]
    [InlineData(PullRequestUnavailable.SeveralPushUrls, "This remote pushes to several places, so Saffron won't open a pull request")]
    [InlineData(PullRequestUnavailable.LocalFolder, "This remote is a folder on this computer, which has no pull requests")]
    [InlineData(PullRequestUnavailable.NoRepository, "Saffron can't tell which repository this remote is")]
    public async Task Without_a_repository_on_github_no_pr_switch_is_drawn_and_the_row_says_why(PullRequestUnavailable why, string caption)
    {
        await ShowAsync(WithChanges(new PullRequestFacts(why)));

        _harness.Ui.Run(() => (_panel.ShowsPullRequestRow, _panel.ShowsPullRequestToggle, _panel.PullRequestCaption)).ShouldBe((true, false, caption));
    }

    [Fact]
    public async Task With_no_push_destination_the_pr_row_does_not_repeat_the_push_switchs_reason()
    {
        await ShowAsync(WithChanges(new PullRequestFacts(PullRequestUnavailable.NoPushDestination)) with
        {
            Push = new PushFacts(PushUnavailable.NoRemote, null, null, null, null, SomethingToPush: false, UpstreamSet: false),
        });

        _harness.Ui.Run(() => _panel.PullRequestCaption).ShouldBe("Nothing to push to yet");
    }

    [Fact]
    public void Every_reason_the_pr_switch_is_not_offered_has_its_own_sentence() =>
        Enum.GetValues<PullRequestUnavailable>().Where(why => why != PullRequestUnavailable.None)
            .Select(why => CommitSentences.NoPullRequest(why, PushUnavailable.NoRemote)).Distinct().Count()
            .ShouldBe(Enum.GetValues<PullRequestUnavailable>().Length - 1);

    [Fact]
    public async Task Turning_the_pr_switch_on_turns_push_on_and_keeps_both_for_the_project()
    {
        await ShowAsync(WithChanges(OnGitHub, pushOn: false));

        await _harness.Ui.RunAsync(() => _panel.TogglePullRequestCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (_harness.Ui.Run(() => (_panel.PullRequestOn, _panel.PushOn)), Listed(_harness.World.PullRequests.PullRequestSwitches), Listed(_harness.World.Commits.PushSwitches))
            .ShouldBe(((true, true), "True", "True"));
    }

    [Fact]
    public async Task Turning_push_off_turns_the_pr_switch_off()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        await _harness.Ui.RunAsync(() => _panel.TogglePushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (_harness.Ui.Run(() => (_panel.PullRequestOn, _panel.PushOn)), Listed(_harness.World.PullRequests.PullRequestSwitches)).ShouldBe(((false, false), "False"));
    }

    [Fact]
    public async Task The_pr_switch_says_whether_it_is_on_to_a_screen_reader()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Run(() => _panel.PullRequestSwitchName).ShouldBe("Open a pull request, on. In octo-org/hello.world on GitHub");
    }

    // AC-7 (DQ-252): the primary button's words.

    [Fact]
    public async Task With_something_to_commit_and_the_pr_switch_on_the_button_reads_commit_push_and_open_pr()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Run(() => _panel.CommitButtonText).ShouldBe("Commit, push and open PR");
    }

    [Fact]
    public async Task With_only_commits_to_push_and_the_pr_switch_on_the_button_reads_push_and_open_pr()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));

        _harness.Ui.Run(() => (_panel.ShowsPushOffer, _panel.PushButtonText)).ShouldBe((true, "Push and open PR"));
    }

    [Fact]
    public async Task With_only_commits_to_push_and_the_pr_switch_off_the_button_reads_push()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: true));

        _harness.Ui.Run(() => _panel.PushButtonText).ShouldBe("Push");
    }

    [Fact]
    public async Task With_everything_pushed_and_no_pull_request_the_panel_offers_open_a_pull_request()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));

        _harness.Ui.Run(() => (_panel.ShowsOpenOffer, _panel.ShowsCommitButton, _panel.ShowsPullRequestEditor, _panel.IsOffered)).ShouldBe((true, false, true, true));
    }

    [Fact]
    public async Task With_everything_pushed_and_a_pull_request_open_there_is_no_open_offer()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        _harness.Ui.Run(() => _panel.ShowsOpenOffer).ShouldBeFalse();
    }

    [Fact]
    public async Task A_thread_that_never_committed_has_no_open_offer()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false) with { LastCommit = null });

        _harness.Ui.Run(() => _panel.ShowsOpenOffer).ShouldBeFalse();
    }

    [Fact]
    public async Task With_a_pull_request_open_a_later_commit_reads_commit_and_push()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true, Opened = Open12 }));

        _harness.Ui.Run(() => (_panel.CommitButtonText, _panel.ShowsPullRequestEditor)).ShouldBe(("Commit and push", false));
    }

    // AC-5 (DQ-250): the title and body.

    [Fact]
    public async Task With_the_pr_switch_on_the_editor_shows_the_title_and_body_drafted_from_the_commit_message()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        (_harness.Ui.Run(() => (_panel.ShowsPullRequestEditor, _panel.PullRequestTitle, _panel.PullRequestBody, _panel.PullRequestHint)), _harness.World.PullRequests.Drafts[^1].Message)
            .ShouldBe(((true, "Put model calls behind a Provider", "Core asks the provider for its models.", "Drafted from the commit message. Nothing is sent until you press the button."), Message));
    }

    [Fact]
    public async Task With_the_pr_switch_off_there_is_no_editor_and_no_draft_is_asked_for()
    {
        await ShowAsync(WithChanges(OnGitHub));

        (_harness.Ui.Run(() => _panel.ShowsPullRequestEditor), _harness.World.PullRequests.Drafts.Count).ShouldBe((false, 0));
    }

    // Review of stream C, Major 2 (AC-5): with something to commit, the draft comes from the message in the box, and follows it.

    [Fact]
    public async Task Every_draft_is_asked_for_with_the_message_in_the_box()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        Listed(_harness.World.PullRequests.Drafts.Select(draft => draft.Message ?? "(none)")).ShouldBe(Message);
    }

    [Fact]
    public async Task Leaving_the_commit_message_box_drafts_the_title_and_body_again_from_what_was_typed()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Post(() =>
        {
            _panel.Message = "Own subject\n\nOwn body.";
            _panel.MessageBoxLeft();
        });
        await _harness.Ui.Until(() => !_panel.IsDraftingPullRequest && _panel.PullRequestTitle == "Own subject");

        _harness.Ui.Run(() => (_panel.PullRequestTitle, _panel.PullRequestBody)).ShouldBe(("Own subject", "Own body."));
    }

    [Fact]
    public async Task Going_to_the_pull_request_editor_drafts_the_title_and_body_again_from_what_was_typed()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Post(() =>
        {
            _panel.Message = "Own subject\n\nOwn body.";
            _panel.PullRequestEditorEntered();
        });
        await _harness.Ui.Until(() => !_panel.IsDraftingPullRequest && _panel.PullRequestTitle == "Own subject");

        _harness.Ui.Run(() => (_panel.PullRequestTitle, _panel.PullRequestBody)).ShouldBe(("Own subject", "Own body."));
    }

    [Fact]
    public async Task Typing_in_the_commit_message_box_asks_for_no_draft_and_leaves_the_button_as_it_was()
    {
        // Stream C's reviewer: a draft per keystroke flickered the primary button disabled while the user typed.
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        (int asked, bool could) = _harness.Ui.Run(() => (_harness.World.PullRequests.Drafts.Count, _panel.CanCommit));

        List<bool> seen = _harness.Ui.Run(() =>
        {
            List<bool> states = [];
            foreach (string typed in (string[])["O", "Ow", "Own", "Own s", "Own subject"])
            {
                _panel.Message = typed;
                states.Add(_panel.CanCommit && !_panel.IsDraftingPullRequest);
            }

            return states;
        });

        (_harness.World.PullRequests.Drafts.Count - asked, could, seen.Distinct().Single()).ShouldBe((0, true, true));
    }

    [Fact]
    public async Task With_no_commit_message_no_draft_is_asked_for_until_one_is_written()
    {
        _harness.World.CommitDrafts.Draft = null;
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        int before = _harness.World.PullRequests.Drafts.Count;

        _harness.Ui.Post(() =>
        {
            _panel.Message = "Own subject\n\nOwn body.";
            _panel.MessageBoxLeft();
        });
        await _harness.Ui.Until(() => !_panel.IsDraftingPullRequest && _panel.PullRequestTitle.Length > 0);

        (before, Listed(_harness.World.PullRequests.Drafts.Select(draft => draft.Message ?? "(none)"))).ShouldBe((0, "Own subject\n\nOwn body."));
    }

    [Fact]
    public async Task A_title_typed_before_leaving_the_commit_message_box_is_kept()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        int asked = _harness.Ui.Run(() => _harness.World.PullRequests.Drafts.Count);

        _harness.Ui.Run(() =>
        {
            _panel.PullRequestTitle = "Typed title";
            _panel.Message = "Own subject\n\nOwn body.";
            _panel.MessageBoxLeft();
            return true;
        });

        (_harness.Ui.Run(() => _panel.PullRequestTitle), _harness.World.PullRequests.Drafts.Count - asked).ShouldBe(("Typed title", 0));
    }

    // Review of stream C, Major 3: a draft that arrives after the user typed never replaces what they typed.

    [Fact]
    public async Task A_title_and_body_typed_while_the_draft_is_coming_are_kept()
    {
        _harness.World.PullRequests.DraftHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ShowHeldAsync(WithChanges(OnGitHub with { On = true }));
        _harness.Ui.Post(() =>
        {
            _panel.PullRequestTitle = "Typed title";
            _panel.PullRequestBody = "Typed body";
        });

        _harness.World.PullRequests.DraftHold.SetResult();
        await _harness.Ui.Until(() => !_panel.IsDraftingPullRequest);

        _harness.Ui.Run(() => (_panel.PullRequestTitle, _panel.PullRequestBody)).ShouldBe(("Typed title", "Typed body"));
    }

    // Review of stream C, minor: while the draft is coming nothing can be sent, and no problem is said; once it is in, its problem is.

    [Fact]
    public async Task While_the_draft_is_coming_the_button_waits_and_says_no_problem()
    {
        _harness.World.PullRequests.DraftHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await ShowHeldAsync(WithChanges(OnGitHub with { On = true }));

        (bool, bool, string) shown = _harness.Ui.Run(() => (_panel.IsDraftingPullRequest, _panel.CanCommit, _panel.PullRequestProblem));
        _harness.World.PullRequests.DraftHold.SetResult();

        shown.ShouldBe((true, false, string.Empty));
    }

    [Fact]
    public async Task A_draft_with_no_title_says_why_once_it_arrives()
    {
        _harness.World.PullRequests.Draft = new PullRequestText(string.Empty, "Body");
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.PullRequestProblem)).ShouldBe((false, "Write a title to open the pull request."));
    }

    [Fact]
    public async Task The_hint_names_the_step_output_the_body_takes()
    {
        _harness.World.PullRequests.Draft = new PullRequestText("Title", "Body", "developer.pr_draft") { BodyFromLines = 42, BodyFromCharacters = 1900 };
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        _harness.Ui.Run(() => _panel.PullRequestHint).ShouldBe("Drafted from the commit message and 42 lines (1,900 characters) from developer. Nothing is sent until you press the button.");
    }

    [Fact]
    public async Task Commit_push_and_open_pr_sends_exactly_the_editors_text_and_the_draft_switch()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true, Draft = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.Ui.Post(() =>
        {
            _panel.PullRequestTitle = "My own title";
            _panel.PullRequestBody = "Line one\n\tLine two";
        });

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.OpenedLine.Length > 0);

        _harness.World.Commits.Requests.Single().Request.PullRequest.ShouldBe(new PullRequestEdit("My own title", "Line one\n\tLine two", Draft: true) { Host = "github.com", Repository = "octo-org/hello.world" });
    }

    [Fact]
    public async Task Once_opened_the_panel_says_so_and_shows_the_link()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.OpenedLine.Length > 0 && _panel.HasPullRequest);

        _harness.Ui.Run(() => (_panel.OpenedLine, _panel.PullRequestLinkText, _panel.PullRequestLinkName))
            .ShouldBe(("Opened pull request #12", "#12 on GitHub", "Open pull request #12 on GitHub in your browser"));
    }

    [Fact]
    public async Task Push_and_open_pr_sends_the_editors_text_with_the_push()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.OpenedLine.Length > 0);

        _harness.World.Commits.Pushes.Single().PullRequest.ShouldBe(new PullRequestEdit("Put model calls behind a Provider", "Core asks the provider for its models.", Draft: false) { Host = "github.com", Repository = "octo-org/hello.world" });
    }

    [Fact]
    public async Task With_nothing_to_commit_the_draft_is_asked_for_with_no_message()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _harness.World.PullRequests.Drafts.Count > 0);

        _harness.World.PullRequests.Drafts.Single().Message.ShouldBeNull();
    }

    [Fact]
    public async Task Open_a_pull_request_opens_from_the_editors_text()
    {
        _harness.World.PullRequests.Draft = new PullRequestText("Drafted title", "Drafted body");
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        await _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.OpenedLine.Length > 0);

        _harness.World.PullRequests.Opens.Single().ShouldBe(new OpenPullRequestRequest(Thread, new PullRequestEdit("Drafted title", "Drafted body", Draft: false) { Host = "github.com", Repository = "octo-org/hello.world" }));
    }

    [Fact]
    public async Task An_empty_title_holds_the_button_and_says_why()
    {
        _harness.World.PullRequests.Draft = new PullRequestText("Drafted title", "Drafted body");
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        _harness.Ui.Post(() => _panel.PullRequestTitle = "  ");

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.PullRequestProblem)).ShouldBe((false, "Write a title to open the pull request."));
    }

    // Review of stream C, minor: Push and Open a pull request send nothing while the title cannot be sent, whatever presses them.

    [Fact]
    public async Task Push_with_an_empty_title_sends_nothing()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { On = true }, somethingToPush: true));
        _harness.Ui.Post(() => _panel.PullRequestTitle = string.Empty);

        await _harness.Ui.RunAsync(() => _panel.PushCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (_harness.World.Commits.Pushes.Count, _harness.World.PullRequests.Opens.Count).ShouldBe((0, 0));
    }

    [Fact]
    public async Task Open_a_pull_request_with_an_empty_title_sends_nothing()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        _harness.Ui.Post(() => _panel.PullRequestTitle = string.Empty);

        await _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.PullRequests.Opens.Count.ShouldBe(0);
    }

    [Fact]
    public async Task A_title_over_the_limit_holds_the_button_and_says_why()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        _harness.Ui.Post(() => _panel.PullRequestTitle = new string('a', PullRequestText.MostTitleCharacters + 1));

        _harness.Ui.Run(() => (_panel.CanCommit, _panel.PullRequestProblem)).ShouldBe((false, "The title is longer than 256 characters. Shorten it to open the pull request."));
    }

    [Fact]
    public async Task A_hidden_character_the_engine_refuses_is_said()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.HiddenCharacters);
        _harness.Ui.Post(() => _panel.PullRequestTitle = "Fix \u202Eevil");

        await _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => _panel.RefusalLine)
            .ShouldBe("The title or body holds a hidden character, such as a direction mark. Remove it to open the pull request.");
    }

    [Fact]
    public void Every_refusal_has_its_own_sentence() =>
        Enum.GetValues<PullRequestRefusal>().Select(reason => CommitSentences.RefusedPullRequest(new PullRequestRefused(reason, PullRequestUnavailable.OtherHost))).Distinct().Count()
            .ShouldBe(Enum.GetValues<PullRequestRefusal>().Length);

    [Fact]
    public async Task A_failed_opening_after_the_commit_and_push_keeps_both_and_offers_open_a_pull_request()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.Unreachable);

        await _harness.Ui.RunAsync(() => _panel.CommitCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0 && _panel.ShowsOpenOffer);

        _harness.Ui.Run(() => (_panel.CommittedLine.Length > 0, _panel.PushedLine.Length > 0, _panel.RefusalLine))
            .ShouldBe((true, true, "Saffron couldn't reach GitHub. Nothing was opened."));
    }

    [Fact]
    public async Task Commit_without_review_never_opens_a_pull_request()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }) with { Review = new ReviewCheck(Met: false, []) });
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);

        Task commit = _harness.Ui.RunAsync(() => _panel.CommitWithoutReviewCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(1));
        await commit.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.Commits.Requests.Single().Request.ShouldSatisfyAllConditions(
            request => request.Push.ShouldBeFalse(),
            request => request.PullRequest.ShouldBeNull());
    }

    // DQ-252: progress and Cancel.

    [Fact]
    public async Task While_opening_the_panel_says_so_and_cancel_stops_it()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.OpenHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task open = _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null));
        await _harness.World.PullRequests.OpenStarted.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.IsPushing);
        (string Progress, string CancelName, bool Offered) shown = _harness.Ui.Run(() => (_panel.PushProgressLine, _panel.CancelName, _panel.ShowsOpenOffer));
        _harness.Ui.Post(() => _panel.CancelPushCommand.Execute(null));
        await open.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        (shown, _harness.Ui.Run(() => _panel.RefusalLine))
            .ShouldBe((("Opening the pull request…", "Cancel opening the pull request", false), "You cancelled opening the pull request."));
    }

    // AC-6 (DQ-251): the draft switch.

    [Fact]
    public async Task The_draft_switch_shows_with_the_editor_and_is_kept_for_the_project()
    {
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        bool shown = _harness.Ui.Run(() => _panel.ShowsDraftRow);
        await _harness.Ui.RunAsync(() => _panel.ToggleDraftCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (shown, _harness.Ui.Run(() => (_panel.DraftOn, _panel.DraftSwitchName)), Listed(_harness.World.PullRequests.DraftSwitches))
            .ShouldBe((true, (true, "Open as a draft, on. Reviewers aren't asked until you mark it ready on GitHub"), "True"));
    }

    // AC-3 (DQ-253): the token.

    [Fact]
    public async Task With_no_token_the_panel_asks_for_one_in_a_password_field_and_saves_exactly_what_was_pasted()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.NoToken);

        Task open = _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() =>
        {
            _harness.Dialogs.SetFieldText("github_pat_0123456789");
            _harness.Dialogs.Choose(1);
        });
        await open.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.ShowsTokenLine);

        (asked.Title, asked.Field?.IsPassword, Listed(_harness.World.PullRequests.SavedTokens)).ShouldBe(("Paste a GitHub token", true, "github_pat_0123456789"));
    }

    [Fact]
    public async Task A_token_github_refuses_is_said_in_the_dialog_which_never_shows_it_back()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.NoToken);
        _harness.World.PullRequests.AnswerSaves(TokenSaveResult.Refused);

        Task open = _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        _harness.Ui.Post(() =>
        {
            _harness.Dialogs.SetFieldText("github_pat_refused");
            _harness.Dialogs.Choose(1);
        });
        await _harness.Ui.Until(() => _harness.Dialogs.Current is { Field.Problem: not null });
        DialogRequest again = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await open.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        string shown = string.Join("\n", again.Body.Select(run => run.Text).Append(again.Field?.Problem));
        (again.Field?.Problem == "GitHub didn't accept that token. Nothing was saved.", shown.Contains("github_pat_refused", StringComparison.Ordinal), _harness.Dialogs.FieldIsEmpty)
            .ShouldBe((true, false, true));
    }

    // Feature 0047, round B (DQ-253): what the token has to allow as a list, not in a sentence.
    [Fact]
    public async Task The_token_dialog_lists_what_the_token_has_to_allow()
    {
        await ShowAsync(NothingToCommit(OnGitHub, somethingToPush: false));
        await _harness.Ui.Until(() => _panel.PullRequestTitle.Length > 0);
        _harness.World.PullRequests.NextOpen = new PullRequestRefused(PullRequestRefusal.TokenRefused);

        Task open = _harness.Ui.RunAsync(() => _panel.OpenPullRequestCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        DialogRequest asked = _harness.Ui.Run(() => _harness.Dialogs.Current!);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await open.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (asked.Width, string.Join("; ", asked.Facts!.Rows.Select(row => $"{row.What}: {row.Allows}")), asked.Facts.Note, asked.Field!.Hint, asked.Field.Problem).ShouldBe((
            DialogWidth.Medium,
            "Pull requests: read and write; Checks: read; Commit statuses: read; Metadata: read",
            "An expiry of 90 days or less is a good choice.",
            "Saffron keeps it only in your keychain, and never shows it again.",
            "GitHub didn't accept the token Saffron had."));
    }

    [Theory]
    [InlineData(TokenSaveResult.BadShape)]
    [InlineData(TokenSaveResult.Refused)]
    [InlineData(TokenSaveResult.NoAccess)]
    [InlineData(TokenSaveResult.NotChecked)]
    [InlineData(TokenSaveResult.KeychainUnavailable)]
    [InlineData(TokenSaveResult.NoHost)]
    public void Every_reason_a_token_was_not_kept_has_a_sentence(TokenSaveResult result) =>
        CommitSentences.TokenNotSaved(result).ShouldNotBeEmpty();

    [Fact]
    public async Task A_saved_token_has_a_line_with_replace_and_remove()
    {
        _harness.World.PullRequests.TokenState = HostTokenState.Saved;
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        bool shown = _harness.Ui.Run(() => _panel.ShowsTokenLine);
        await _harness.Ui.RunAsync(() => _panel.RemoveTokenCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (shown, _harness.World.PullRequests.TokenRemovals, _harness.Ui.Run(() => _panel.ShowsTokenLine)).ShouldBe((true, 1, false));
    }

    [Fact]
    public async Task Replace_opens_the_token_dialog()
    {
        _harness.World.PullRequests.TokenState = HostTokenState.Saved;
        await ShowAsync(WithChanges(OnGitHub with { On = true }));

        Task replace = _harness.Ui.RunAsync(() => _panel.ReplaceTokenCommand.ExecuteAsync(null));
        await _harness.Ui.Until(() => _harness.Dialogs.Current is not null);
        string title = _harness.Ui.Run(() => _harness.Dialogs.Current!.Title);
        _harness.Ui.Post(() => _harness.Dialogs.Choose(0));
        await replace.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (title, _harness.World.PullRequests.SavedTokens.Count).ShouldBe(("Replace the GitHub token", 0));
    }

    // AC-8, AC-14 (DQ-254, DQ-255): the pull request once open.

    [Fact]
    public async Task A_pull_request_found_open_says_so()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { AlreadyOpen = true } }, somethingToPush: false));

        _harness.Ui.Run(() => (_panel.HasPullRequest, _panel.AlreadyOpenLine)).ShouldBe((true, "A pull request is already open: #12"));
    }

    [Fact]
    public async Task Clicking_the_link_asks_the_engine_to_open_it()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        await _harness.Ui.RunAsync(() => _panel.OpenLinkCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        _harness.World.PullRequests.LinksOpened.ShouldBe(1);
    }

    [Fact]
    public async Task A_link_the_platform_could_not_open_is_said()
    {
        _harness.World.PullRequests.Link = LinkOpening.Failed;
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        await _harness.Ui.RunAsync(() => _panel.OpenLinkCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.RefusalLine.Length > 0);

        _harness.Ui.Run(() => _panel.RefusalLine).ShouldBe("Saffron couldn't open the link in your browser.");
    }

    // AC-10 (DQ-256): the checks line.

    public static TheoryData<ChecksLine, string> ChecksLines => new()
    {
        { ChecksLine.Waiting, "Waiting for checks…" },
        { new ChecksLine(ChecksStatus.Running, 4, 1, 0, 3, []), "Checks running: 1 of 4 done" },
        { new ChecksLine(ChecksStatus.Passed, 4, 4, 0, 0, []), "All 4 checks passed" },
        { new ChecksLine(ChecksStatus.Failed, 4, 2, 2, 0, ["build", "lint\u202E"]), "2 of 4 checks failed: build, lint\uFFFD" },
        { new ChecksLine(ChecksStatus.NoChecks, 0, 0, 0, 0, []), "No checks reported" },
        { new ChecksLine(ChecksStatus.StoppedWaiting, 4, 1, 0, 3, []), "Stopped waiting for checks after 60 minutes" },
        { new ChecksLine(ChecksStatus.CouldNotCheck, 0, 0, 0, 0, [], "rate_limited"), "Saffron couldn't read the checks: GitHub asked it to wait" },
    };

    [Theory]
    [MemberData(nameof(ChecksLines))]
    public async Task The_checks_line_says_where_the_checks_stand(ChecksLine line, string text)
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { Checks = line } }, somethingToPush: false));

        _harness.Ui.Run(() => (_panel.ShowsChecksLine, _panel.ChecksText)).ShouldBe((true, text));
    }

    [Fact]
    public async Task Failed_checks_name_at_most_five()
    {
        ChecksLine failed = new(ChecksStatus.Failed, 7, 0, 7, 0, ["a", "b", "c", "d", "e", "f", "g"]);
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { Checks = failed } }, somethingToPush: false));

        _harness.Ui.Run(() => _panel.ChecksText).ShouldBe("7 of 7 checks failed: a, b, c, d, e");
    }

    [Fact]
    public async Task Wait_again_is_offered_only_once_saffron_stopped_waiting_and_asks_the_engine()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { Checks = ChecksLine.Waiting } }, somethingToPush: false));
        bool whileWaiting = _harness.Ui.Run(() => _panel.CanWaitAgain);
        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { Checks = new ChecksLine(ChecksStatus.StoppedWaiting, 1, 0, 0, 1, []) }));

        bool stopped = _harness.Ui.Run(() => _panel.CanWaitAgain);
        await _harness.Ui.RunAsync(() => _panel.WaitAgainCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        (whileWaiting, stopped, _harness.World.PullRequests.Waits).ShouldBe((false, true, 1));
    }

    // AC-11, AC-12 (DQ-257): the merge watch.

    [Fact]
    public async Task A_new_worktree_thread_offers_the_remove_switch_with_its_caption()
    {
        await ShowAsync(WithChanges(OnGitHub));

        _harness.Ui.Run(() => (_panel.ShowsRemoveToggle, _panel.RemoveCaption, _panel.RemoveSwitchName))
            .ShouldBe((true, "The thread and its history stay", "Remove the worktree once merged, off. The thread and its history stay"));
    }

    [Fact]
    public async Task A_my_checkout_thread_has_no_remove_switch_and_the_row_says_why()
    {
        await ShowAsync(WithChanges(OnGitHub with { RemoveWhenMergedOffered = false }));

        _harness.Ui.Run(() => (_panel.ShowsRemoveRow, _panel.ShowsRemoveToggle, _panel.RemoveCaption))
            .ShouldBe((true, false, "A My checkout thread has no worktree to remove"));
    }

    [Fact]
    public async Task Turning_the_remove_switch_on_asks_the_engine_and_shows_the_watch()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        await _harness.Ui.RunAsync(() => _panel.ToggleRemoveWhenMergedCommand.ExecuteAsync(null)).WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        await _harness.Ui.Until(() => _panel.MergeWatchText.Length > 0);

        (Listed(_harness.World.PullRequests.RemoveSwitches), _harness.Ui.Run(() => (_panel.RemoveOn, _panel.MergeWatchText))).ShouldBe(("True", (true, "Watching for the merge")));
    }

    [Theory]
    [InlineData(MergeWatchStatus.Watching, "Watching for the merge")]
    [InlineData(MergeWatchStatus.WaitsForShell, "Kept while your shell is open")]
    [InlineData(MergeWatchStatus.WaitsForProgram, "Kept while a program still works in it")]
    [InlineData(MergeWatchStatus.Removed, "Merged: the worktree was removed")]
    [InlineData(MergeWatchStatus.KeptBranchMoved, "Merged, but the branch moved since it was pushed: the worktree is kept")]
    [InlineData(MergeWatchStatus.KeptWorkTreeChanged, "Merged, but the worktree has changes: it is kept")]
    [InlineData(MergeWatchStatus.KeptClosedUnmerged, "Closed without merging: the worktree is kept")]
    [InlineData(MergeWatchStatus.KeptWatchExpired, "No merge in 14 days: Saffron stopped watching and kept the worktree")]
    [InlineData(MergeWatchStatus.KeptRemovalFailed, "Merged, but git couldn't remove the worktree: it is kept")]
    [InlineData(MergeWatchStatus.KeptHooksReachTree, "Merged, but a git hook (hook.<name>.command) is set in the project's folder or its repository's own settings, or runs something in the project's folder or the worktree: the worktree is kept")]
    [InlineData(MergeWatchStatus.KeptFiltersReachTree, "Merged, but a filter in your git configuration (filter.<name>.clean) is somewhere an agent could change it, so Saffron didn't check the worktree for changes: it is kept")]
    [InlineData(MergeWatchStatus.KeptSettingsInProject, "Merged, but your git settings file, or a file it includes, is in the project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/). So Saffron didn't check the worktree for changes: it is kept")]
    [InlineData(MergeWatchStatus.KeptHeadElsewhere, "Merged, but the worktree has commits that its branch doesn't: it is kept")]
    [InlineData(MergeWatchStatus.CouldNotCheck, "Saffron couldn't check the pull request")]
    public async Task The_merge_watch_line_says_where_the_watch_stands(MergeWatchStatus status, string text)
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { Watch = new MergeWatchLine(status), RemoveWhenMerged = true } }, somethingToPush: false));

        _harness.Ui.Run(() => (_panel.MergeWatchText, _panel.ShowsMergeWatchLine || _panel.RemoveCaption == text)).ShouldBe((text, true));
    }

    [Fact]
    public async Task Every_way_the_watch_ends_takes_the_remove_switch_away()
    {
        foreach (MergeWatchStatus status in Enum.GetValues<MergeWatchStatus>())
        {
            await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 with { Watch = new MergeWatchLine(status), RemoveWhenMerged = true } }, somethingToPush: false));

            _harness.Ui.Run(() => _panel.ShowsRemoveRow).ShouldBe(status is MergeWatchStatus.Off or MergeWatchStatus.Watching or MergeWatchStatus.WaitsForShell or MergeWatchStatus.WaitsForProgram
                or MergeWatchStatus.CouldNotCheck, status.ToString());
        }
    }

    [Fact]
    public async Task With_the_remove_switch_off_there_is_no_merge_watch_line()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        _harness.Ui.Run(() => _panel.ShowsMergeWatchLine).ShouldBeFalse();
    }

    // AC-17 (DQ-258): the GitHub Actions warning.

    [Fact]
    public async Task Changes_to_github_actions_files_are_warned_of_over_the_footer()
    {
        await ShowAsync(WithChanges(OnGitHub with { TouchesActions = true }));

        _harness.Ui.Run(() => (_panel.ActionsWarning, _panel.ShowsWarnings))
            .ShouldBe(("GitHub Actions files changed: once pushed, they run on GitHub with the repository's secrets.", true));
    }

    [Fact]
    public async Task Without_actions_files_there_is_no_actions_warning()
    {
        await ShowAsync(WithChanges(OnGitHub));

        _harness.Ui.Run(() => _panel.ShowsActionsWarning).ShouldBeFalse();
    }

    // AC-8: a pull request that changes while the panel shows.

    [Fact]
    public async Task A_pull_request_the_engine_reports_replaces_what_the_panel_shows()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));

        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { Checks = new ChecksLine(ChecksStatus.Passed, 2, 2, 0, 0, []) }));

        _harness.Ui.Run(() => (_panel.ChecksText, _panel.ChecksMark)).ShouldBe(("All 2 checks passed", StatusMarkKind.Done));
    }

    // --- Issue #53, code review: what a change, a read and a switch say, when they cross.

    private Task RunHeldAsync(Func<Task> act) => _harness.Ui.RunAsync(act);

    private static Task WithinAsync(Task task) => task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

    private TaskCompletionSource HoldTheNextRead()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Commits.ReadHold = hold;
        return hold;
    }

    private TaskCompletionSource HoldTheNextSwitch()
    {
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.PullRequests.SwitchHold = hold;
        return hold;
    }

    [Fact]
    public async Task The_remove_switch_ends_as_the_engine_has_it_when_an_older_change_crosses_the_read_after_it_is_turned()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));
        TaskCompletionSource read = HoldTheNextRead();
        Task turning = RunHeldAsync(() => _panel.ToggleRemoveWhenMergedCommand.ExecuteAsync(null));
        await WithinAsync(_harness.World.Commits.ReadHeld.Task);

        // The checks changed before the switch was kept, and the change arrives only now; the read, which has the switch on, ends after it.
        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { Checks = new ChecksLine(ChecksStatus.Running, 3, 1, 0, 2, []) }));
        read.SetResult();
        await WithinAsync(turning);
        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { RemoveWhenMerged = true, Watch = new MergeWatchLine(MergeWatchStatus.Watching) }));

        _harness.Ui.Run(() => _panel.RemoveOn).ShouldBeTrue();
    }

    [Fact]
    public async Task A_change_does_not_turn_back_the_remove_switch_while_it_is_being_kept()
    {
        await ShowAsync(NothingToCommit(OnGitHub with { Opened = Open12 }, somethingToPush: false));
        TaskCompletionSource keeping = HoldTheNextSwitch();
        Task turning = RunHeldAsync(() => _panel.ToggleRemoveWhenMergedCommand.ExecuteAsync(null));
        await WithinAsync(_harness.World.PullRequests.SwitchStarted.Task);

        _harness.Ui.Post(() => _panel.ShowPullRequest(Open12 with { Checks = new ChecksLine(ChecksStatus.Running, 3, 1, 0, 2, []) }));

        _harness.Ui.Run(() => _panel.RemoveOn).ShouldBeTrue();
        keeping.SetResult();
        await WithinAsync(turning);
        _harness.Ui.Run(() => _panel.RemoveOn).ShouldBeTrue();
    }

    [Fact]
    public async Task What_the_read_after_an_opening_says_is_shown_over_the_openings_own_result()
    {
        // The result is posted and the read begins without waiting for the post: counted as a change, the older result would win.
        await ShowAsync(NothingToCommit(OnGitHub with { RemoveWhenMerged = true }, somethingToPush: false));
        TaskCompletionSource read = HoldTheNextRead();
        Task opening;
        using (_harness.Ui.Hold())
        {
            opening = _panel.OpenPullRequestCommand.ExecuteAsync(null);
            await WithinAsync(_harness.World.Commits.ReadHeld.Task);
        }

        read.SetResult();
        await WithinAsync(opening);

        _harness.Ui.Run(() => (_panel.HasPullRequest, _panel.RemoveOn)).ShouldBe((true, true));
    }
}
