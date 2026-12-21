using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Commits;

/// <summary>A file a commit takes, as WsDone draws it: its mark, A in the ok colour, and its path.</summary>
public sealed record CommitFileRow(string Mark, string Path, bool IsAdded)
{
    /// <summary>What a screen reader says for the row: the change in words, then the path (reviewer, accessibility).</summary>
    public string AccessibleName => CommitSentences.FileRowName(Mark, Path);
}

/// <summary>One reviewer of the rule and where it stands, in plain words (AC-3).</summary>
public sealed record ReviewerLine(string Text, bool Passed);

/// <summary>
/// The Commit panel of one thread (feature 0020, AC-3 to AC-5, AC-12 and AC-13; frame WsDone): what a commit takes, where the
/// review rule stands for that very tree, the message drafted from the diff, Commit and "Commit without review", the hooks
/// question, a line for each refusal, the rule and the repository's suggestion, and saving the workflow's report. Every engine
/// call runs off the UI thread and what it gives back is applied in one post. The message is the user's text: never logged.
/// Feature 0035 (slice 5b) adds the push: the switch, remembered per project, "Commit and push", a Push offer with nothing to
/// commit, progress with Cancel, a sentence for each refusal with git's own reason under it (never logged), and the publish stop's
/// answers.
/// </summary>
public sealed partial class CommitViewModel : ObservableObject, IDisposable
{
    /// <summary>The most file rows drawn; the rest are counted under them, and View the whole diff lists every one (DQ-210).</summary>
    public const int MostFileRowsShown = 8;

    private readonly ICommitService? _commits;
    private readonly ICommitMessageDrafts? _drafts;
    private readonly IUiDispatcher _ui;
    private readonly DialogPresenter _dialogs;
    private readonly ThreadId _thread;
    private readonly CancellationTokenSource _life = new();
    private CommitState? _state;
    private bool _draftAsked;
    private bool _shown;
    private bool _disposed;
    private bool _savingReport;
    private CancellationTokenSource? _pushCancel;

    // A draft in flight belongs to this round; Withdraw or a new tree starts another, and the old draft is then dropped.
    private int _draftRound;
    private string? _draftTree;
    private bool _settingDraft;
    private bool _typed;

    public CommitViewModel(ICommitService? commits, ICommitMessageDrafts? drafts, IUiDispatcher ui, DialogPresenter dialogs, ThreadId thread)
    {
        _commits = commits;
        _drafts = drafts;
        _ui = ui;
        _dialogs = dialogs;
        _thread = thread;
    }

    /// <summary>The project's rule, read and changed in the panel's rule section; null: the section is not drawn.</summary>
    public IReviewRules? Rules { get; init; }

    /// <summary>Saves the workflow's report into the project; null: the report row is not drawn.</summary>
    public IThreadFiles? ThreadFiles { get; init; }

    /// <summary>View the whole diff: the thread shows the Changes view in the panel.</summary>
    public event Action? WholeDiffRequested;

    /// <summary>Raised on the UI thread when what the panel offers changed, so the thread can say Commit or Changes.</summary>
    public event Action? OfferChanged;

    /// <summary>A sentence for a screen reader: what a commit made, or why it was refused. On the UI thread.</summary>
    public event Action<string>? Announced;

    /// <summary>The first state has arrived.</summary>
    [ObservableProperty]
    public partial bool HasArrived { get; private set; }

    /// <summary>There is something to commit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsNothingToCommit), nameof(ShowsRuleLine), nameof(ShowsStatus), nameof(CommitButtonText),
        nameof(ShowsPushRow), nameof(ShowsPushToggle), nameof(ShowsPushOffToggle))]
    public partial bool HasChanges { get; private set; }

    /// <summary>The file name of the report the workflow wrote, in the thread's reports folder; set by the thread. Null: none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(IsOffered))]
    public partial string? ReportName { get; set; }

    public bool HasReport => ReportName is not null && ThreadFiles is not null && _state?.Unavailable is not (CommitUnavailable.Scratchpad or CommitUnavailable.NotARepository or CommitUnavailable.NotFound);

    /// <summary>
    /// The panel has something to show in place of the diff: changes to commit, a commit just made, or a report to save. A Scratchpad
    /// or non-git thread has none of these (AC-9).
    /// </summary>
    /// <remarks>Feature 0035: also a publish stop, which offers its answers with nothing to commit (AC-1), and a Push offer (AC-10).</remarks>
    public bool IsOffered => HasChanges || CommittedLine.Length > 0 || HasReport || IsPublishStop || CanOfferPush || PushedLine.Length > 0;

    public bool ShowsNothingToCommit => !HasChanges;

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileRow> FileRows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMoreFiles))]
    public partial string MoreFilesText { get; private set; } = string.Empty;

    public bool HasMoreFiles => MoreFilesText.Length > 0;

    [ObservableProperty]
    public partial IReadOnlyList<ReviewerLine> Reviewers { get; private set; } = [];

    /// <summary>Which steps ran on these changes (AC-7; proposal 0003, C); empty when none ran.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsStepsLine))]
    public partial string StepsLine { get; private set; } = string.Empty;

    public bool ShowsStepsLine => StepsLine.Length > 0;

    [ObservableProperty]
    public partial string RuleLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsRuleLine), nameof(ShowsStatus))]
    public partial bool RuleMet { get; private set; }

    /// <summary>The waiting sentence shows while there is something to commit and the rule is not met (DQ-211).</summary>
    public bool ShowsRuleLine => HasChanges && !RuleMet;

    /// <summary>The strip over the footer has something to say.</summary>
    public bool ShowsStatus => ShowsRuleLine || ShowsHooksLine || ShowsPrePushLine || ShowsAttributesWarning || ShowsCommandsWarning || ShowsRefusal
        || ShowsRefusalDetail || ShowsCommitted || ShowsPushed || IsPushing;

    /// <summary>The message box. What the user types is never replaced by a draft.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview))]
    public partial string Message { get; set; } = string.Empty;

    partial void OnMessageChanged(string value)
    {
        if (!_settingDraft)
        {
            _typed = value.Trim().Length > 0;
            if (_typed && DraftLine != CommitSentences.Drafting)
            {
                DraftLine = CommitSentences.OwnMessage;
            }
        }
    }

    [ObservableProperty]
    public partial bool IsDrafting { get; private set; }

    /// <summary>The line under the box: drafted, drafting, or why there is no draft.</summary>
    [ObservableProperty]
    public partial string DraftLine { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHooksLine), nameof(ShowsStatus))]
    public partial string HooksLine { get; private set; } = string.Empty;

    public bool ShowsHooksLine => HooksLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAttributesWarning), nameof(ShowsStatus))]
    public partial string AttributesWarning { get; private set; } = string.Empty;

    public bool ShowsAttributesWarning => AttributesWarning.Length > 0;

    /// <summary>Feature 0034, AC-10 (DQ-240): the project's <c>.saffron/commands.yml</c> is among the changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCommandsWarning), nameof(ShowsStatus))]
    public partial string CommandsWarning { get; private set; } = string.Empty;

    public bool ShowsCommandsWarning => CommandsWarning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRefusal), nameof(ShowsStatus))]
    public partial string RefusalLine { get; private set; } = string.Empty;

    public bool ShowsRefusal => RefusalLine.Length > 0;

    /// <summary>
    /// Git's own reason for a refused push, under its sentence (DQ-246): already stripped of any URL's user name and password and at
    /// most 300 characters by the engine. Shown, never logged.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRefusalDetail), nameof(ShowsStatus))]
    public partial string RefusalDetail { get; private set; } = string.Empty;

    public bool ShowsRefusalDetail => RefusalDetail.Length > 0;

    /// <summary>"Pushed to origin as saffron/…." once a push is made (DQ-245).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushed), nameof(ShowsStatus), nameof(IsOffered))]
    public partial string PushedLine { get; private set; } = string.Empty;

    public bool ShowsPushed => PushedLine.Length > 0;

    /// <summary>The branch has a push destination (AC-5): the push switch works. Otherwise its caption says why.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffSwitch), nameof(CommitButtonText), nameof(ShowsPushToggle), nameof(ShowsPushOffToggle))]
    public partial bool ShowsPushSwitch { get; private set; }

    /// <summary>No destination: the switch is drawn off and takes no press, as the other two (DQ-244).</summary>
    public bool ShowsPushOffSwitch => !ShowsPushSwitch;

    /// <summary>
    /// The push row (review of stream C, Major 1; ADR 0075 point 2): drawn with something to commit, and with the Push offer, so the
    /// destination is named before anything is sent.
    /// </summary>
    public bool ShowsPushRow => HasChanges || CanOfferPush;

    /// <summary>The working switch: only with something to commit, as it chooses Commit or Commit and push.</summary>
    public bool ShowsPushToggle => HasChanges && ShowsPushSwitch;

    /// <summary>The off switch, with the reason in its caption: something to commit and nowhere to push.</summary>
    public bool ShowsPushOffToggle => HasChanges && !ShowsPushSwitch;

    /// <summary>The push switch, as the user last left it in this project (AC-9); off the first time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitButtonText), nameof(PushSwitchName))]
    public partial bool PushOn { get; private set; }

    partial void OnPushOnChanged(bool value) => ShowPrePushLine();

    /// <summary>"To origin, as saffron/…", or why there is nowhere to push (DQ-244).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PushSwitchName))]
    public partial string PushCaption { get; private set; } = string.Empty;

    /// <summary>The push switch's accessible name: its words, whether it is on, and its caption.</summary>
    public string PushSwitchName => CommitSentences.PushSwitchName(PushOn && ShowsPushSwitch, PushCaption);

    /// <summary>WsDone's primary button: "Commit and push" with the switch on and something to commit; "Commit" otherwise (AC-9).</summary>
    public string CommitButtonText => HasChanges && PushOn && ShowsPushSwitch ? CommitSentences.CommitAndPush : CommitSentences.Commit;

    /// <summary>Nothing to commit, but commits the remote has not got (AC-10): the panel offers Push, at a publish stop or not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffer), nameof(ShowsCommitButton), nameof(IsOffered), nameof(ShowsPushRow))]
    public partial bool CanOfferPush { get; private set; }

    /// <summary>The Push button is drawn: offered and no push under way.</summary>
    public bool ShowsPushOffer => CanOfferPush && !IsPushing;

    /// <summary>The Commit button is drawn: always, but where Push takes its place or a push is under way.</summary>
    public bool ShowsCommitButton => !CanOfferPush && !IsPushing;

    /// <summary>A push is under way: the footer shows its progress and Cancel (DQ-246).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffer), nameof(ShowsCommitButton), nameof(ShowsStatus), nameof(CanAnswerPublish))]
    [NotifyCanExecuteChangedFor(nameof(CancelPushCommand))]
    public partial bool IsPushing { get; private set; }

    /// <summary>"Pushing to origin…" while a push is under way.</summary>
    [ObservableProperty]
    public partial string PushProgressLine { get; private set; } = string.Empty;

    /// <summary>When the user's pre-push hook will run on a push, and whether it runs (AC-8, DQ-247).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrePushLine), nameof(ShowsStatus))]
    public partial string PrePushLine { get; private set; } = string.Empty;

    public bool ShowsPrePushLine => PrePushLine.Length > 0;

    /// <summary>The Push button's accessible name: "Push to origin, as saffron/…" (review of stream C, Major 1).</summary>
    [ObservableProperty]
    public partial string PushOfferName { get; private set; } = CommitSentences.PushOffer;

    /// <summary>Stop and Finish without publishing take a press: at a stop, with nothing under way (review of stream C, minor 10).</summary>
    public bool CanAnswerPublish => IsPublishStop && !IsPushing && !IsBusy;

    /// <summary>Raised on the UI thread when a push starts: the view moves the keyboard to Cancel (review of stream C, minor 10).</summary>
    public event Action? CancelPushFocusRequested;

    /// <summary>The thread is held at a workflow's <c>publish</c> step (AC-1): Finish without publishing and Stop are offered (DQ-248).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(CanAnswerPublish))]
    public partial bool IsPublishStop { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCommitted), nameof(IsOffered), nameof(ShowsStatus))]
    public partial string CommittedLine { get; private set; } = string.Empty;

    public bool ShowsCommitted => CommittedLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(CanAnswerPublish))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Commit: the rule met for this very tree and a message to commit with (AC-3).</summary>
    public bool CanCommit => HasChanges && RuleMet && HasMessage && !IsBusy;

    /// <summary>"Commit without review": only while the rule is not met (AC-5).</summary>
    public bool CanCommitWithoutReview => HasChanges && !RuleMet && HasMessage && !IsBusy;

    private bool HasMessage => Message.Trim().Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRule))]
    public partial string RuleSummary { get; private set; } = string.Empty;

    public bool HasRule => RuleSummary.Length > 0;

    [ObservableProperty]
    public partial bool IsEditingRule { get; private set; }

    [ObservableProperty]
    public partial string RuleDraft { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRuleProblem))]
    public partial string RuleProblem { get; private set; } = string.Empty;

    public bool ShowsRuleProblem => RuleProblem.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSuggestion))]
    public partial string SuggestionLine { get; private set; } = string.Empty;

    public bool ShowsSuggestion => SuggestionLine.Length > 0;

    [ObservableProperty]
    public partial bool CanAcceptSuggestion { get; private set; }

    private string? _suggestionId;

    /// <summary>The report's folder, relative to the project; the user can change it (AC-13).</summary>
    [ObservableProperty]
    public partial string ReportFolder { get; set; } = ReportSaving.DefaultFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsReportLine))]
    public partial string ReportLine { get; private set; } = string.Empty;

    public bool ShowsReportLine => ReportLine.Length > 0;

    /// <summary>
    /// Reads the thread's commit state again, off the UI thread. Nothing leaves the machine here: the draft is asked for only while
    /// the panel is shown (<see cref="SetShown"/>; reviewer, Major 1).
    /// </summary>
    public async Task RefreshAsync()
    {
        if (_commits is null || _disposed)
        {
            return;
        }

        CommitState? state = null;
        ReviewRuleView? rule = null;
        try
        {
            CancellationToken stopped = _life.Token;
            state = await Task.Run(() => _commits.ReadStateAsync(_thread, stopped), stopped).ConfigureAwait(false);
            rule = Rules is not null && state.ProjectId is { } project
                ? await Task.Run(() => Rules.ReadAsync(project, stopped), stopped).ConfigureAwait(false)
                : null;
        }
#pragma warning disable CA1031 // Whatever the service throws, the panel outlives it: the type is logged by the head, and the panel says what it had.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
        }

        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (state is not null)
            {
                Apply(state);
            }

            ApplyRule(rule);
            HasArrived = true;
            StartDraftIfWanted();
        });
    }

    /// <summary>
    /// The thread shows the panel, or stops showing it (on the UI thread). The diff is sent for a draft only once the panel is shown
    /// with something to commit and an empty box, so opening a thread never sends it (reviewer, Major 1).
    /// </summary>
    public void SetShown(bool shown)
    {
        _shown = shown;
        StartDraftIfWanted();
    }

    /// <summary>The thread is working again: nothing is offered until it stops and the state is read again. On the UI thread.</summary>
    public void Withdraw()
    {
        CommittedLine = string.Empty;
        RefusalLine = string.Empty;
        RefusalDetail = string.Empty;
        PushedLine = string.Empty;
        DropDraft();
        Apply(CommitState.Without(_thread, CommitUnavailable.ThreadWorking));
    }

    /// <summary>
    /// A draft made for a tree that is gone goes with it: an untyped box is emptied and a new draft may be asked for (reviewer,
    /// Major 2). What the user typed stays.
    /// </summary>
    private void DropDraft()
    {
        _draftRound++;
        _draftAsked = false;
        _draftTree = null;
        IsDrafting = false;
        if (_typed)
        {
            return;
        }

        _settingDraft = true;
        Message = string.Empty;
        _settingDraft = false;
        DraftLine = string.Empty;
    }

    private void StartDraftIfWanted()
    {
        if (!_shown || _disposed || !HasChanges || _typed || _draftAsked || _drafts is null || _state?.Tree is not { } tree)
        {
            return;
        }

        _draftAsked = true;
        _draftTree = tree;
        IsDrafting = true;
        DraftLine = CommitSentences.Drafting;
        _ = DraftAsync(_drafts, ++_draftRound);
    }

    private async Task DraftAsync(ICommitMessageDrafts drafts, int round)
    {
        CommitDraft draft = new(Message: null);
        try
        {
            CancellationToken stopped = _life.Token;
            draft = await Task.Run(() => drafts.DraftAsync(_thread, stopped), stopped).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A draft that fails is a draft not made: the panel says so, and "Drafting…" never stays.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
        }
        finally
        {
            _ui.Post(() => ApplyDraft(round, draft));
        }
    }

    private static void Report(Exception failure)
    {
        if (failure is not OperationCanceledException and not ObjectDisposedException)
        {
            Subscription.Faulted?.Invoke(failure);
        }
    }

    private void Apply(CommitState state)
    {
        bool offered = IsOffered;
        if (_draftAsked && !string.Equals(state.Tree, _draftTree, StringComparison.Ordinal))
        {
            DropDraft();
        }

        _state = state;
        FileRows = [.. state.Files.Take(MostFileRowsShown).Select(file => new CommitFileRow(CommitSentences.Mark(file.Kind), file.Path, file.Kind == ChangeKind.Added))];
        int more = state.Files.Count - FileRows.Count + state.MoreFiles;
        MoreFilesText = more > 0 ? CommitSentences.MoreFiles(more) : string.Empty;
        Reviewers = [.. state.Review.Reviewers.Select(check => new ReviewerLine(CommitSentences.Reviewer(check), check.Status == ReviewerStatus.Passed))];
        RuleMet = state.Review.Met;
        StepsLine = CommitSentences.StepsRan(state.Steps);
        RuleLine = state.Review.RuleProblem ?? (state.Review.Met ? CommitSentences.RuleMet : CommitSentences.RuleNotMet);
        HooksLine = !state.HooksWillRun ? string.Empty : state.Hooks switch
        {
            HooksAnswer.Run => CommitSentences.HooksRunOutsideSandbox,
            HooksAnswer.Skip => CommitSentences.HooksSkipped,
            _ => string.Empty,
        };
        AttributesWarning = state.TouchesHooksOrAttributes ? CommitSentences.TouchesHooksOrAttributes : string.Empty;
        CommandsWarning = state.TouchesProjectCommands ? CommitSentences.TouchesProjectCommands : string.Empty;
        ApplyPush(state);
        HasChanges = state.HasChanges;
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(IsOffered));
        if (offered != IsOffered)
        {
            OfferChanged?.Invoke();
        }
    }

    /// <summary>Feature 0035: the switch, its caption, the Push offer, the pre-push line and the publish stop, from the state read.</summary>
    private void ApplyPush(CommitState state)
    {
        bool reachable = state.Unavailable == CommitUnavailable.None;
        ShowsPushSwitch = reachable && state.Push.Unavailable == PushUnavailable.None;
        PushOn = state.PushOn;
        PushCaption = reachable ? CommitSentences.PushCaption(state.Push) : string.Empty;
        CanOfferPush = reachable && !state.HasChanges && state.Push.CanPush && state.Push.Commit is not null;
        PushOfferName = ShowsPushSwitch ? CommitSentences.PushOfferName(state.Push) : CommitSentences.PushOffer;
        IsPublishStop = state.PublishStep is not null;
        ShowPrePushLine();
    }

    /// <summary>
    /// The pre-push line, only when a push would happen: the switch on with something to commit, or the Push offer (review of
    /// stream C, suggestion).
    /// </summary>
    private void ShowPrePushLine()
    {
        if (_state is not { } state || !ShowsPushSwitch || !state.Push.PrePushHookWillRun || !((PushOn && state.HasChanges) || CanOfferPush))
        {
            PrePushLine = string.Empty;
            return;
        }

        PrePushLine = state.Hooks switch
        {
            HooksAnswer.Run => CommitSentences.PrePushRuns,
            HooksAnswer.Skip => CommitSentences.PrePushSkipped,
            _ => CommitSentences.PrePushAsks,
        };
    }

    private void ApplyRule(ReviewRuleView? rule)
    {
        if (rule is null)
        {
            return;
        }

        RuleSummary = CommitSentences.RuleSummary(rule);
        RuleProblem = rule.Problem ?? string.Empty;
        _suggestionId = rule.Suggestion?.Id;
        SuggestionLine = rule.Suggestion is { } suggestion ? CommitSentences.Suggestion(suggestion) : string.Empty;
        CanAcceptSuggestion = rule.Suggestion is { Problem: null, Adds.Count: > 0 };
        if (IsEditingRule && rule.Problem is null)
        {
            IsEditingRule = false;
        }
    }

    private void ApplyDraft(int round, CommitDraft draft)
    {
        if (round != _draftRound || _disposed)
        {
            return;
        }

        IsDrafting = false;
        if (_typed)
        {
            DraftLine = CommitSentences.OwnMessage;
            return;
        }

        if (draft.Message is { Length: > 0 } message)
        {
            _settingDraft = true;
            Message = message;
            _settingDraft = false;
            DraftLine = CommitSentences.Drafted;
        }
        else
        {
            DraftLine = CommitSentences.NotDrafted;
        }
    }

    [RelayCommand]
    private void ViewWholeDiff() => WholeDiffRequested?.Invoke();

    /// <summary>Commit (AC-3): asks the hooks question first when it has not been answered.</summary>
    [RelayCommand]
    private Task CommitAsync() => CommitCoreAsync(withoutReview: false);

    /// <summary>"Commit without review" (AC-5): asks first, in the window's dialog, and says the thread records it.</summary>
    [RelayCommand]
    private Task CommitWithoutReviewAsync() => CommitCoreAsync(withoutReview: true);

    private async Task CommitCoreAsync(bool withoutReview)
    {
        if (_commits is null || _state is not { Tree: { } tree } state || IsBusy)
        {
            return;
        }

        string message = Message;
        // Decided on record (review of stream C, Major 2): Commit without review never pushes; the Push offer follows the commit.
        bool push = !withoutReview && PushOn && ShowsPushSwitch;
        IsBusy = true;
        ClearOutcome();
        CancellationTokenSource? cancel = null;
        try
        {
            if (await AnswerHooksIfAskedAsync(_commits, state, push) is not { } answered)
            {
                return;
            }

            state = answered;
            if (withoutReview && await _dialogs.ShowFromAnyThreadAsync(_ui, WithoutReviewDialog(state)).ConfigureAwait(false) != 1)
            {
                return;
            }

            // Commit and push (AC-9): the push's progress and Cancel show from the start, as the call is one; Cancel kills git.
            cancel = push ? StartPushing(state.Push.Remote) : null;
            CancellationToken token = cancel?.Token ?? CancellationToken.None;
            CommitRequest request = new(_thread, tree, message) { Push = push };
            CommitResult result = await Task.Run(() => withoutReview
                ? _commits.CommitWithoutReviewAsync(request, token)
                : _commits.CommitAsync(request, token)).ConfigureAwait(false);
            _ui.Post(() => ApplyResult(result));
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                StopPushing(cancel);
            });
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the hooks question first when a hook would run and the project has not answered (ADR 0063 point 9; ADR 0075 point 6):
    /// a commit's hooks, or the pre-push hook when the branch is pushed too. The state with the answer; null when the user cancelled.
    /// </summary>
    private async Task<CommitState?> AnswerHooksIfAskedAsync(ICommitService commits, CommitState state, bool push)
    {
        bool asks = (state.HooksWillRun || (push && state.Push.PrePushHookWillRun)) && state.Hooks == HooksAnswer.NotAsked;
        if (!asks)
        {
            return state;
        }

        int hooks = await _dialogs.ShowFromAnyThreadAsync(_ui, HooksDialog()).ConfigureAwait(false);
        if (hooks is not (1 or 2))
        {
            return null;
        }

        HooksAnswer answer = await Task.Run(() => commits.SetHooksAnswerAsync(_thread, runHooks: hooks == 2, CancellationToken.None)).ConfigureAwait(false);
        CommitState answered = state with { Hooks = answer };
        _ui.Post(() => _state = answered);
        return answered;
    }

    /// <summary>Clears the last action's lines before another (on the UI thread).</summary>
    private void ClearOutcome()
    {
        RefusalLine = string.Empty;
        RefusalDetail = string.Empty;
        PushedLine = string.Empty;
    }

    /// <summary>Shows "Pushing to origin…" and Cancel (on the UI thread); the token source is the call's.</summary>
    private CancellationTokenSource StartPushing(string? remote)
    {
        CancellationTokenSource cancel = new();
        _ui.Post(() =>
        {
            _pushCancel = cancel;
            PushProgressLine = CommitSentences.Pushing(remote ?? string.Empty);
            IsPushing = true;
            CancelPushFocusRequested?.Invoke();
        });
        return cancel;
    }

    /// <summary>The push is over (on the UI thread): Cancel goes, and its token source with it.</summary>
    private void StopPushing(CancellationTokenSource? cancel)
    {
        if (cancel is null)
        {
            return;
        }

        if (ReferenceEquals(_pushCancel, cancel))
        {
            _pushCancel = null;
            IsPushing = false;
            PushProgressLine = string.Empty;
        }

        cancel.Dispose();
    }

    /// <summary>The push switch (AC-9): turned at once, then kept for the project, which says what it kept.</summary>
    [RelayCommand]
    private async Task TogglePushAsync()
    {
        if (_commits is null || !ShowsPushSwitch)
        {
            return;
        }

        bool wanted = !PushOn;
        PushOn = wanted;
        bool kept = await Task.Run(() => _commits.SetPushSwitchAsync(_thread, wanted, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            PushOn = kept;
            if (_state is { } state)
            {
                _state = state with { PushOn = kept };
            }
        });
    }

    /// <summary>
    /// Push (AC-10): the branch as the panel showed it, with nothing to commit first. Asks the hooks question first when the user's
    /// pre-push hook would run and the project has not answered. Cancel cancels the call's token, which kills git.
    /// </summary>
    [RelayCommand]
    private async Task PushAsync()
    {
        if (_commits is null || _state is not { Push: { CanPush: true, Commit: { } head } } state || IsBusy || IsPushing)
        {
            return;
        }

        IsBusy = true;
        ClearOutcome();
        CancellationTokenSource? cancel = null;
        try
        {
            if (await AnswerHooksIfAskedAsync(_commits, state, push: true) is null)
            {
                return;
            }

            cancel = StartPushing(state.Push.Remote);
            CancellationToken token = cancel.Token;
            PushRequest request = new(_thread, head);
            PushResult result = await Task.Run(() => _commits.PushAsync(request, token)).ConfigureAwait(false);
            _ui.Post(() => ApplyPushResult(result));
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                StopPushing(cancel);
            });
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>Cancel while a push is under way (DQ-246): git is killed and the push is refused as cancelled.</summary>
    [RelayCommand(CanExecute = nameof(IsPushing))]
    private void CancelPush() => _pushCancel?.Cancel();

    /// <summary>"Finish without publishing" at a publish stop (AC-2): the step completes with nothing sent.</summary>
    [RelayCommand]
    private Task FinishWithoutPublishingAsync() => AnswerPublishAsync(stop: false);

    /// <summary>Stop at a publish stop (AC-2): the thread stops, as a gate's Stop stops it, with no question first.</summary>
    [RelayCommand]
    private Task StopAtPublishAsync() => AnswerPublishAsync(stop: true);

    private async Task AnswerPublishAsync(bool stop)
    {
        if (_commits is null || !IsPublishStop || IsBusy || IsPushing)
        {
            return;
        }

        IsBusy = true;
        ClearOutcome();
        SendBlock block = SendBlock.None;
        try
        {
            block = await Task.Run(() => stop
                ? _commits.StopAtPublishAsync(_thread, CancellationToken.None)
                : _commits.FinishWithoutPublishingAsync(_thread, CancellationToken.None)).ConfigureAwait(false);
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                if (block != SendBlock.None)
                {
                    RefusalLine = CommitSentences.PublishAnswerRefused(block);
                    Announced?.Invoke(RefusalLine);
                }
            });
        }

        // Taken: the thread's header moves it on and the panel is read again then. Not taken: look again now.
        if (block != SendBlock.None)
        {
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    private void ApplyPushResult(PushResult result)
    {
        switch (result)
        {
            case BranchPushed pushed:
                RefusalLine = string.Empty;
                RefusalDetail = string.Empty;
                PushedLine = CommitSentences.Pushed(pushed.Push);
                Announced?.Invoke(PushedLine);
                break;
            case PushRefused refused:
                RefusalLine = CommitSentences.RefusedPush(refused);
                RefusalDetail = refused.GitReason ?? string.Empty;
                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    private void ApplyResult(CommitResult result)
    {
        switch (result)
        {
            case Committed committed:
                RefusalLine = string.Empty;
                CommittedLine = CommitSentences.Committed(committed.Commit);
                Announced?.Invoke(CommittedLine);
                _settingDraft = true;
                Message = string.Empty;
                _settingDraft = false;
                _typed = false;
                _draftAsked = false;
                _draftTree = null;
                DraftLine = string.Empty;
                if (committed.Push is { } push)
                {
                    // A push refused after the commit leaves the commit made: both lines show (AC-9).
                    ApplyPushResult(push);
                }

                break;
            case CommitRefused refused:
                RefusalLine = CommitSentences.Refusal(refused);
                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    private static DialogRequest HooksDialog() => new(
        CommitSentences.HooksQuestion,
        [new DialogRun(CommitSentences.HooksQuestionBody)],
        [],
        [
            new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost),
            new DialogButton(CommitSentences.SkipHooks, DialogButtonKind.Raised),
            new DialogButton(CommitSentences.RunHooks, DialogButtonKind.Raised),
        ],
        FocusedButton: 0,
        CancelButton: 0,
        DialogWidth.Wide);

    private static DialogRequest WithoutReviewDialog(CommitState state) => new(
        CommitSentences.WithoutReviewTitle,
        [new DialogRun(CommitSentences.WithoutReviewBody)],
        state.HooksWillRun && state.Hooks == HooksAnswer.Run ? [[new DialogRun(CommitSentences.HooksRunOutsideSandbox)]] : [],
        [new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(CommitSentences.CommitWithoutReview, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0);

    /// <summary>The rule section's Change: the box holds the rule as text (DQ-218).</summary>
    [RelayCommand]
    private async Task EditRuleAsync()
    {
        if (Rules is null || _state?.ProjectId is not { } project)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => Rules.ReadAsync(project, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            RuleDraft = CommitSentences.RuleText(view.Reviewers);
            RuleProblem = string.Empty;
            IsEditingRule = true;
        });
    }

    [RelayCommand]
    private void CancelRule()
    {
        IsEditingRule = false;
        RuleProblem = string.Empty;
    }

    /// <summary>Sets the rule from the box; a refusal leaves the box open with the engine's reason.</summary>
    [RelayCommand]
    private async Task SaveRuleAsync()
    {
        if (Rules is null || _state?.ProjectId is not { } project)
        {
            return;
        }

        if (CommitSentences.ParseRule(RuleDraft) is not { Count: > 0 } reviewers)
        {
            RuleProblem = CommitSentences.RuleHint;
            return;
        }

        ReviewRuleView view = await Task.Run(() => Rules.SetAsync(project, reviewers, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRule(view));
        if (view.Problem is null)
        {
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task AcceptSuggestionAsync() => AnswerSuggestionAsync(accept: true);

    [RelayCommand]
    private Task RefuseSuggestionAsync() => AnswerSuggestionAsync(accept: false);

    private async Task AnswerSuggestionAsync(bool accept)
    {
        if (Rules is null || _state?.ProjectId is not { } project || _suggestionId is not { } id)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => accept
            ? Rules.AcceptSuggestionAsync(project, id, CancellationToken.None)
            : Rules.RefuseSuggestionAsync(project, id, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRule(view));
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the report into the folder named (AC-13); the file is new, and the panel then shows it as a change to commit. One save
    /// at a time: a second click while one is under way does nothing (reviewer, minor).
    /// </summary>
    [RelayCommand]
    private async Task SaveReportAsync()
    {
        if (ThreadFiles is null || ReportName is not { } report || _savingReport)
        {
            return;
        }

        _savingReport = true;
        string folder = ReportFolder.Trim();
        try
        {
            ReportSaveResult result = await Task.Run(() => ThreadFiles.SaveReportToProjectAsync(_thread, report, folder, CancellationToken.None)).ConfigureAwait(false);
            _ui.Post(() => ReportLine = CommitSentences.ReportSave(result));
        }
        finally
        {
            _ui.Post(() => _savingReport = false);
        }

        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>Stops a read or a draft in flight: the diff is not sent for a thread no longer shown.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pushCancel?.Cancel();
        _life.Cancel();
        _life.Dispose();
    }
}
