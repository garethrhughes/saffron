using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Commits;

/// <summary>A file a commit takes, as WsDone draws it: its mark, A in the ok colour, and its path.</summary>
public sealed record CommitFileRow(string Mark, string Path, bool IsAdded)
{
    /// <summary>What a screen reader says for the row: the change in words, then the path (reviewer, accessibility).</summary>
    public string AccessibleName => CommitSentences.FileRowName(Mark, Path);
}

/// <summary>Why no commit message is being drafted (feature 0049, AC-16): the whole set, as the log says it.</summary>
public enum DraftHeldBack { NotShown, AwaitingRead, NoChanges, Typed, Held }

public static class DraftHeldBackCodes
{
    /// <summary>The reason as the log says it.</summary>
    public static string Code(this DraftHeldBack why) => why switch
    {
        DraftHeldBack.NotShown => "not_shown",
        DraftHeldBack.AwaitingRead => "awaiting_read",
        DraftHeldBack.NoChanges => "no_changes",
        DraftHeldBack.Typed => "typed",
        DraftHeldBack.Held => "held",
        _ => throw new ArgumentOutOfRangeException(nameof(why)),
    };
}

/// <summary>One reviewer of the rule and where it stands, in plain words (AC-3).</summary>
public sealed record ReviewerLine(string Text, bool Passed)
{
    /// <summary>The ok tick once it passed these very changes, the warn triangle until then.</summary>
    public StatusMarkKind Mark => Passed ? StatusMarkKind.Done : StatusMarkKind.Caution;
}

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
    private bool _offerTold;
    private DraftHeldBack? _heldBack;
    private bool _draftsHeld;
    private bool _disposed;
    private bool _savingReport;
    private CancellationTokenSource? _pushCancel;

    // Feature 0036: the thread's pull request as last shown, whether a pasted token is saved, and the editor's draft round.
    private PullRequestView? _opened;

    // Issues #53 and #64: what can change while the state is read, so a read that ends late does not bring back what was.
    private PullRequestView? _changedPullRequest;
    private readonly ReadGuard _pullRequestChanges = new();
    private readonly ReadGuard _pushTurns = new();
    private readonly ReadGuard _pullRequestTurns = new();

    // The saves of the push and the PR switch, one after another as they were turned, so the last one turned is the one kept; and
    // whether the last save of each failed: the store may still say on, and only the user turns it on again (issue #64, infosec L-3).
    private Task _switchSaves = Task.CompletedTask;

    /// <summary>The last save of the push or the PR switch begun, its result posted when it has ended. For tests.</summary>
    internal Task SwitchSaves => _switchSaves;

    private bool _pushUnsaved;
    private bool _pullRequestUnsaved;
    private readonly ReadGuard _draftTurns = new();
    private readonly ReadGuard _removeTurns = new();
    private readonly ReadGuard _hooksAnswers = new();
    private readonly ReadGuard _tokenChanges = new();
    private readonly ReadGuard _ruleChanges = new();

    // Reads are numbered as they begin: the newest one shown, and the last one begun before the thread last worked or committed.
    private int _reads;
    private int _newestShown;
    private int _outdatedRead;

    // What the thread wants done once the panel has what this read, or a newer one, says (RefreshAsync).
    private (int Read, Action Then)? _whenApplied;

    // A commit was made and no read begun since has ended well: what the panel has is from before it, so it offers no commit and drafts nothing.
    private bool _awaitsRead;

    // The last read to end that could say how things are now failed, so what the panel has may be old: it reads again when next opened.
    private bool _readFailed;

    private bool _open;

    /// <summary>The last read begun because the panel was opened. For tests.</summary>
    internal Task ReadAgain { get; private set; } = Task.CompletedTask;

    /// <summary>What a read notes before it begins: its number, and how often each thing had changed.</summary>
    private readonly record struct ReadMark(int Read, int PullRequest, int Push, int PullRequestSwitch, int Draft, int Remove, int Hooks, int Token, int Rule);

    private ReadMark BeginRead() => new(
        Interlocked.Increment(ref _reads), _pullRequestChanges.Count, _pushTurns.Count, _pullRequestTurns.Count, _draftTurns.Count, _removeTurns.Count,
        _hooksAnswers.Count, _tokenChanges.Count, _ruleChanges.Count);

    private bool _tokenSaved;
    private int _pullRequestDraftRound;
    private bool _pullRequestDraftAsked;
    private string? _pullRequestDraftMessage;
    private bool _settingPullRequestText;
    private bool _pullRequestTyped;

    // A draft in flight belongs to this round; Withdraw or a new tree starts another, and the old draft is then dropped.
    private int _draftRound;

    // The draft under way, cancelled when what it is made from is gone (on the UI thread; issue #64, infosec L-1).
    private CancellationTokenSource? _draftCancel;
    private string? _draftTree;
    private bool _settingDraft;

    private readonly CardPointerGuard _primary;
    private (int Kind, string Text) _primaryShown;
    private bool _typed;

    public CommitViewModel(ICommitService? commits, ICommitMessageDrafts? drafts, IUiDispatcher ui, DialogPresenter dialogs, ThreadId thread, CardPointerGuard primary)
    {
        _primary = primary;
        _commits = commits;
        _drafts = drafts;
        _ui = ui;
        _dialogs = dialogs;
        _thread = thread;
    }

    /// <summary>The project's rule, read and changed in the panel's rule section; null: the section is not drawn.</summary>
    public IReviewRules? Rules { get; init; }

    /// <summary>The thread's pull request (feature 0036); null: the PR switch is drawn off.</summary>
    public IPullRequestService? PullRequests { get; init; }

    /// <summary>The title and body are being drafted (DQ-250): nothing can be sent until the draft is in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendPullRequest), nameof(CanCommit))]
    public partial bool IsDraftingPullRequest { get; private set; }

    // Review of stream C, minor: the editor's problem is said once the draft is in, and never while it is coming.
    partial void OnIsDraftingPullRequestChanged(bool value) => PullRequestProblem = WantsPullRequest ? ProblemOfEditor() : string.Empty;

    /// <summary>The PR switch's row is drawn: with something to commit or to push, and no pull request yet (AC-7).</summary>
    [ObservableProperty]
    public partial bool ShowsPullRequestRow { get; private set; }

    /// <summary>The working PR switch: the branch's push destination is a repository on a host Saffron opens pull requests on (AC-1).</summary>
    [ObservableProperty]
    public partial bool ShowsPullRequestToggle { get; private set; }

    /// <summary>The PR switch, as the project last left it, or on at a publish step that asks for one (AC-7, AC-9).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PullRequestSwitchName))]
    public partial bool PullRequestOn { get; private set; }

    /// <summary>"In owner/repo on GitHub", or why there is no PR switch (DQ-249).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PullRequestSwitchName))]
    public partial string PullRequestCaption { get; private set; } = string.Empty;

    public string PullRequestSwitchName => CommitSentences.PullRequestSwitchName(PullRequestOn && ShowsPullRequestToggle, PullRequestCaption);

    /// <summary>
    /// The primary button opens a pull request: the PR switch on with a commit and push to make, or a push to make, or everything pushed
    /// and the Open offer (AC-7). The editor and the draft switch show while it does.
    /// </summary>
    [ObservableProperty]
    public partial bool WantsPullRequest { get; private set; }

    public bool ShowsPullRequestEditor => WantsPullRequest;

    public bool ShowsDraftRow => WantsPullRequest;

    /// <summary>Everything is pushed, the thread committed, and it has no pull request: the panel offers "Open a pull request" (AC-7).</summary>
    [ObservableProperty]
    public partial bool CanOfferOpen { get; private set; }

    /// <summary>The Open offer is drawn: offered and nothing under way.</summary>
    public bool ShowsOpenOffer => CanOfferOpen && !IsPushing;

    /// <summary>The Push button's words: "Push and open PR" with the PR switch on (DQ-252), else "Push".</summary>
    public string PushButtonText => WantsPullRequest && CanOfferPush ? CommitSentences.PushAndOpen : CommitSentences.PushOffer;

    /// <summary>The Push button's accessible name: "Push and open PR, …" with the PR switch on, else the push's own name.</summary>
    public string PushPrimaryName => WantsPullRequest && CanOfferPush ? $"{CommitSentences.PushAndOpen}. {PushOfferName}" : PushOfferName;

    /// <summary>Push and Open take a press: no pull request text to send, or text that can be sent.</summary>
    public bool CanSendPullRequest => !WantsPullRequest || (PullRequestProblem.Length == 0 && !IsDraftingPullRequest);

    /// <summary>The editor's title: drafted, then the user's. Sent exactly as it is (AC-5).</summary>
    [ObservableProperty]
    public partial string PullRequestTitle { get; set; } = string.Empty;

    /// <summary>The editor's body: drafted, then the user's. Sent exactly as it is (AC-5).</summary>
    [ObservableProperty]
    public partial string PullRequestBody { get; set; } = string.Empty;

    partial void OnPullRequestTitleChanged(string value) => PullRequestEdited();

    partial void OnPullRequestBodyChanged(string value) => PullRequestEdited();

    /// <summary>"Drafted from the commit message…", or "Drafting…" (DQ-250).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPullRequestProblem), nameof(ShowsPullRequestDraftOffer), nameof(ShowsPullRequestHint))]
    public partial string PullRequestHint { get; private set; } = string.Empty;

    /// <summary>Why the editor's text cannot be sent as it is: an empty or long title, a long body (AC-5); empty when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPullRequestProblem), nameof(CanSendPullRequest), nameof(CanCommit))]
    public partial string PullRequestProblem { get; private set; } = string.Empty;

    /// <summary>Not beside "Not drafted yet.", which says why there is no title (DQ-437).</summary>
    public bool ShowsPullRequestProblem => PullRequestProblem.Length > 0 && PullRequestHint != CommitSentences.DraftWaits;

    /// <summary>
    /// "Not drafted yet." has "Draft it" beside it (DQ-533). Only with nothing to commit: the text is drafted from the commit's message otherwise, so
    /// "Draft a message" starts both.
    /// </summary>
    public bool ShowsPullRequestDraftOffer => !HasChanges && PullRequestHint == CommitSentences.DraftWaits;

    public bool ShowsPullRequestHint => !ShowsPullRequestDraftOffer;

    /// <summary>Draft it: the user's press, which lets the held draft go as any other act in the window does.</summary>
    [RelayCommand]
    private void DraftPullRequest() => AllowDrafts();

    /// <summary>"Open as a draft", as the project last left it (AC-6).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DraftSwitchName))]
    public partial bool DraftOn { get; private set; }

    public string DraftSwitchName => CommitSentences.DraftSwitchName(DraftOn);

    /// <summary>"Opened pull request #12", or "A pull request is already open: #12", once an opening from this panel succeeded (DQ-255).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAlreadyOpenLine))]
    public partial string OpenedLine { get; private set; } = string.Empty;

    /// <summary>The thread has a pull request: its link, checks and merge watch show in the list of what was done (AC-8, AC-10, AC-11).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBranchList))]
    public partial bool HasPullRequest { get; private set; }

    /// <summary>"#12 on GitHub" (DQ-255).</summary>
    [ObservableProperty]
    public partial string PullRequestLinkText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string PullRequestLinkName { get; private set; } = string.Empty;

    /// <summary>The pull request was opened as a draft: "draft" beside its link.</summary>
    [ObservableProperty]
    public partial bool IsDraftPullRequest { get; private set; }

    /// <summary>"A pull request is already open: #12" (DQ-254).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAlreadyOpenLine))]
    public partial string AlreadyOpenLine { get; private set; } = string.Empty;

    /// <summary>Drawn unless this panel's own opening already said it (<see cref="OpenedLine"/>).</summary>
    public bool ShowsAlreadyOpenLine => AlreadyOpenLine.Length > 0 && OpenedLine.Length == 0;

    /// <summary>The checks line (DQ-256).</summary>
    [ObservableProperty]
    public partial string ChecksText { get; private set; } = string.Empty;

    public bool ShowsChecksLine => HasPullRequest;

    /// <summary>Where the checks stand as a mark (DQ-256).</summary>
    [ObservableProperty]
    public partial StatusMarkKind ChecksMark { get; private set; }

    /// <summary>"Wait again": Saffron stopped waiting after 60 minutes (AC-10).</summary>
    [ObservableProperty]
    public partial bool CanWaitAgain { get; private set; }

    /// <summary>The remove switch's row: offered with the PR switch, the Open offer or the pull request, until the watch has ended (AC-11).</summary>
    [ObservableProperty]
    public partial bool ShowsRemoveRow { get; private set; }

    [ObservableProperty]
    public partial bool ShowsRemoveToggle { get; private set; }

    /// <summary>WsDone's "The thread and its history stay", or why the switch is not offered (DQ-257).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveSwitchName))]
    public partial string RemoveCaption { get; private set; } = string.Empty;

    /// <summary>"Remove the worktree once merged", for this thread only; never remembered (AC-11).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveSwitchName))]
    public partial bool RemoveOn { get; private set; }

    public string RemoveSwitchName => CommitSentences.RemoveSwitchName(RemoveOn && ShowsRemoveToggle, RemoveCaption);

    /// <summary>The merge watch's line (DQ-257); empty when nothing is watched.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeWatchLineText))]
    public partial string MergeWatchText { get; private set; } = string.Empty;

    /// <summary>How the merge ended, or that it could not be checked, has a line of its own; while it is watched for, the switch's caption says so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeWatchLineText))]
    public partial bool ShowsMergeWatchLine { get; private set; }

    public string MergeWatchLineText => ShowsMergeWatchLine && MergeKept is null ? MergeWatchText : string.Empty;

    /// <summary>A worktree kept for the user's git settings, with the reason behind Why (DQ-285); null when <see cref="MergeWatchLineText"/> says it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MergeWatchLineText))]
    public partial RefusalText? MergeKept { get; private set; }

    /// <summary>DQ-257: ok when the worktree was removed, warn when it was kept after a merge, the open ring when closed or timed out.</summary>
    [ObservableProperty]
    public partial StatusMarkKind MergeWatchMark { get; private set; }

    /// <summary>The changes touch GitHub Actions files (AC-17; DQ-258).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsActionsWarning), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string ActionsWarning { get; private set; } = string.Empty;

    public bool ShowsActionsWarning => ActionsWarning.Length > 0;

    /// <summary>The changed Actions files are on the remote already, as the repository has it (feature 0057): a fact, with no mark.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string ActionsNote { get; private set; } = string.Empty;

    /// <summary>The changed files that aren't in the commit, as Saffron keeps no copy of them (feature 0057, AC-1): a fact, with no mark. Null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial IReadOnlyList<DialogRun>? NoCopyRuns { get; private set; }

    /// <summary>A pasted token is saved for the host, and the pull request part shows: its line, Replace and Remove (DQ-253).</summary>
    [ObservableProperty]
    public partial bool ShowsTokenLine { get; private set; }

    /// <summary>With nothing to commit and nothing to send the line stands in the footer, which is then free (CommitPanel, "Everything is committed").</summary>
    public bool ShowsTokenInFooter => ShowsTokenLine && !HasChanges && !CanOfferPush && !CanOfferOpen && !IsPushing;

    /// <summary>Otherwise it stands under the pull request's fields.</summary>
    public bool ShowsTokenInBody => ShowsTokenLine && !ShowsTokenInFooter;

    /// <summary>Cancel's accessible name: the push's, or the opening's (DQ-252).</summary>
    [ObservableProperty]
    public partial string CancelName { get; private set; } = CommitSentences.CancelPushName;

    /// <summary>
    /// The thread's pull request changed (on the UI thread): opened, its checks, its merge watch (feature 0036; the thread's
    /// <see cref="PullRequestChanged"/>). The panel shows it at once, without reading the state again, and a read of the state that
    /// had already begun does not take it away (issue #53).
    /// </summary>
    public void ShowPullRequest(PullRequestView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _changedPullRequest = view;
        _pullRequestChanges.Changed();
        ShowOpened(view);
    }

    private void ShowOpened(PullRequestView view)
    {
        _opened = view;
        if (!_removeTurns.IsUnderWay)
        {
            // The switch follows the engine's word too: a change can be the last thing said of it, after the read that knew more.
            RemoveOn = view.RemoveWhenMerged;
        }

        if (_state is { } state)
        {
            _state = state with { PullRequest = state.PullRequest with { Opened = view, RemoveWhenMerged = view.RemoveWhenMerged } };
        }

        ShowPullRequestPart();
        TellOffer();
    }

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
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsNothingToCommit), nameof(ShowsRuleLine), nameof(ShowsStrips), nameof(CommitButtonText),
        nameof(ShowsPushRow), nameof(ShowsPushToggle), nameof(ShowsCommitButton), nameof(ShowsRuleOverSwitches), nameof(ShowsRuleUnderSwitches), nameof(ShowsPullRequestDraftOffer), nameof(ShowsPullRequestHint))]
    public partial bool HasChanges { get; private set; }

    /// <summary>The file name of the report the workflow wrote, in the thread's reports folder; set by the thread. Null: none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport), nameof(IsOffered))]
    public partial string? ReportName { get; set; }

    partial void OnReportNameChanged(string? value)
    {
        // Before the first read nothing is known of the thread's folder: a Scratchpad thread offers no commit panel (feature 0020, AC-9).
        if (_state is not null)
        {
            TellOffer();
        }
    }

    public bool HasReport => ReportName is not null && ThreadFiles is not null && _state?.Unavailable is not (CommitUnavailable.Scratchpad or CommitUnavailable.NotARepository or CommitUnavailable.NotFound);

    /// <summary>
    /// The panel has something to show in place of the diff: changes to commit, a commit just made, or a report to save. A Scratchpad
    /// or non-git thread has none of these (AC-9).
    /// </summary>
    /// <remarks>Feature 0035: also a publish stop, which offers its answers with nothing to commit (AC-1), and a Push offer (AC-10).</remarks>
    /// <remarks>Feature 0036: also the Open offer (AC-7), and a thread's pull request, whose lines the panel shows (AC-8).</remarks>
    public bool IsOffered => HasChanges || CommittedLine.Length > 0 || HasReport || IsPublishStop || CanOfferPush || PushedLine.Length > 0
        || CanOfferOpen || HasPullRequest || OpenedLine.Length > 0;

    public bool ShowsNothingToCommit => !HasChanges && !IsPushing;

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
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(ShowsRuleLine), nameof(ShowsStrips), nameof(ShowsRuleOverSwitches), nameof(ShowsRuleUnderSwitches))]
    public partial bool RuleMet { get; private set; }

    /// <summary>The waiting sentence shows while there is something to commit and the rule is not met (DQ-211).</summary>
    public bool ShowsRuleLine => HasChanges && !RuleMet;

    /// <summary>
    /// The review rule's section stands over the switches while a review is what the commit waits for (CommitPanel, "Waiting for a review"), and under them once the rule is
    /// met (WsDone, "Ready, with a pull request"). It is about a commit: with nothing to commit it is not drawn.
    /// </summary>
    public bool ShowsRuleOverSwitches => HasChanges && HasRule && !RuleMet;

    public bool ShowsRuleUnderSwitches => HasChanges && HasRule && RuleMet;

    /// <summary>The strip of warnings over the footer has something to say.</summary>
    public bool ShowsWarnings => NoCopyRuns is { Count: > 0 } || ActionsNote.Length > 0 || ShowsOutsideLine || ShowsHooksLine || ShowsPrePushLine || ShowsAttributesWarning || ShowsCommandsWarning || ShowsActionsWarning;

    /// <summary>The strip with why the last thing asked for was not done, or what can't be read.</summary>
    public bool ShowsRefusals => ShowsRefusal || ShowsRefusalDetail || ShowsReadFailed;

    /// <summary>Any of the strips that scroll together over the footer; a publish step's answers stand under them.</summary>
    public bool ShowsStrips => ShowsWarnings || ShowsRuleLine || ShowsRefusals;

    /// <summary>The message box. What the user types is never replaced by a draft.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(CanGoWithoutHooks))]
    public partial string Message { get; set; } = string.Empty;

    partial void OnMessageChanged(string value)
    {
        if (!_settingDraft)
        {
            // Text put in the box is the user's act too; as below, it starts nothing by itself.
            _draftsHeld = false;
            DraftsAllowed?.Invoke();
            _typed = value.Trim().Length > 0;
            ShowsDraftOffer = false;
            if (_typed && DraftLine != CommitSentences.Drafting)
            {
                DraftLine = CommitSentences.OwnMessage;
            }

            MessageTyped?.Invoke();

            // Review of stream C (UI): a keystroke asks for no new draft, which would turn the primary button off and on as the user
            // types. What was typed is drafted from when the box loses the keyboard or the editor takes it (MessageBoxLeft,
            // PullRequestEditorEntered). What is sent is always the editor's text as shown.
            return;
        }

        // Review of stream C, Major 2 (AC-5): the pull request's draft follows the message in the box, drafted or typed, until the
        // user edits the title or the body.
        StartPullRequestDraftIfWanted();
    }

    [ObservableProperty]
    public partial bool IsDrafting { get; private set; }

    /// <summary>The line under the box: drafted, drafting, or why there is no draft.</summary>
    [ObservableProperty]
    public partial string DraftLine { get; private set; } = string.Empty;

    /// <summary>A draft would be asked for, but it is held until the user acts (feature 0037, AC-15): the box is empty, and the panel says so (DQ-268).</summary>
    [ObservableProperty]
    public partial bool ShowsDraftOffer { get; private set; }

    /// <summary>Draft a message: the user's press, which lets the held draft go as any other act in the window does.</summary>
    [RelayCommand]
    private void DraftMessage() => AllowDrafts();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHooksLine), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string HooksLine { get; private set; } = string.Empty;

    public bool ShowsHooksLine => HooksLine.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsAttributesWarning), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string AttributesWarning { get; private set; } = string.Empty;

    public bool ShowsAttributesWarning => AttributesWarning.Length > 0;

    /// <summary>Feature 0034, AC-10 (DQ-240): the project's <c>.saffron/commands.yml</c> is among the changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsCommandsWarning), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string CommandsWarning { get; private set; } = string.Empty;

    public bool ShowsCommandsWarning => CommandsWarning.Length > 0;

    /// <summary>Why the last thing asked for was not done, in its parts (DQ-277); null: nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RefusalLine), nameof(ShowsRefusal), nameof(ShowsRefusals), nameof(ShowsStrips))]
    public partial RefusalText? Refusal { get; private set; }

    /// <summary><see cref="Refusal"/> as it is said to a screen reader; empty: nothing to say.</summary>
    public string RefusalLine => Refusal?.Line ?? string.Empty;

    public bool ShowsRefusal => Refusal is not null;

    /// <summary>
    /// The commit or push refused for hooks that changed, which the user may press through without them (ADR 0075, amendment 8). It lives as long as its refusal does and is
    /// kept nowhere else: whatever is asked for next is judged afresh.
    /// </summary>
    private sealed record Refused(string Tree, string? Listed, bool WithoutReview, string? PushHead);

    private Refused? _refusedForHooks;

    /// <summary>The refusal shown when there was nothing to leave out (H-S10): it names the button to press again, as that is called now, and goes with it.</summary>
    /// <param name="Button">The button's name, or null once there is no such button.</param>
    /// <param name="Said">The refusal with that name in it; for null, without what to press.</param>
    private sealed record PressAgain(Func<string?> Button, Func<string?, RefusalText> Said);

    private PressAgain? _pressAgain;

    private void RefuseAgain(PressAgain again)
    {
        string? button = again.Button();
        Refusal = again.Said(button);
        _pressAgain = button is null ? null : again;
    }

    /// <summary>The button has another name now, or, once a read says so, it is gone: a sentence that names it would send the user looking for it.</summary>
    private void FollowPressAgain(bool isRead = false)
    {
        if (_pressAgain is not { } again)
        {
            return;
        }

        if (again.Button() is not { } button)
        {
            if (isRead)
            {
                Refusal = null;
            }
        }
        else if (again.Said(button).Line != RefusalLine)
        {
            RefuseAgain(again);
        }
    }

    partial void OnRefusalChanged(RefusalText? value)
    {
        _pressAgain = null;
        OfferWithoutHooks(null);
        FollowRefusedHooks();
    }

    // The refusal shown when it says that Saffron won't run hooks that changed; and whether the lines that say hooks run are held back for it.
    private RefusalText? _hooksRefusal;
    private bool _holdsHookLines;

    /// <summary>
    /// "Your git hooks will run" is not said beside "Saffron won't run them" (infosec, L-1). Once the refusal is another or none the lines come back and are said again, but
    /// not while something is under way or its state not read yet: that may be the very commit that leaves the hooks out.
    /// </summary>
    private void FollowRefusedHooks()
    {
        bool holds = Refusal is { } refusal && ReferenceEquals(refusal, _hooksRefusal);
        if (holds == _holdsHookLines || (!holds && (IsBusy || _awaitsRead)))
        {
            return;
        }

        _holdsHookLines = holds;
        ShowHooksLine();
        ShowPrePushLine();
        foreach (string line in new[] { _state?.HasChanges == true ? HooksLine : string.Empty, PrePushLine }.Where(line => line.Length > 0))
        {
            Announced?.Invoke(line);
        }
    }

    partial void OnIsBusyChanged(bool value) => FollowRefusedHooks();

    private void OfferWithoutHooks(Refused? refused)
    {
        _refusedForHooks = refused;
        WithoutHooksText = refused is null ? string.Empty : refused.PushHead is null ? CommitRefusals.CommitWithoutHooks : CommitRefusals.PushWithoutHooks;
        if (refused is not null)
        {
            // It takes the place of something else over the footer: a press begun before it was drawn is not for it.
            WatchPrimary(isNew: true);
        }
    }

    /// <summary>"Commit without hooks" or "Push without hooks", on the refusal that offers it and no other; empty: not offered.</summary>
    [ObservableProperty]
    public partial string WithoutHooksText { get; private set; } = string.Empty;

    /// <summary>It takes a press: nothing under way, a commit has a message and a state to go by, and a push something to push, as the state was read last.</summary>
    public bool CanGoWithoutHooks => !IsBusy && !IsPushing
        && (_refusedForHooks is { PushHead: not null } ? _state?.Push.CanPush == true : HasMessage && !_awaitsRead && _state?.Tree is not null);

    /// <summary>
    /// Git's own reason for a refused push, under its sentence (DQ-246): already stripped of any URL's user name and password and at
    /// most 300 characters by the engine. Shown, never logged.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRefusalDetail), nameof(ShowsRefusals), nameof(ShowsStrips))]
    public partial string RefusalDetail { get; private set; } = string.Empty;

    public bool ShowsRefusalDetail => RefusalDetail.Length > 0;

    /// <summary>"Pushed to origin as saffron/…." once a push is made (DQ-245).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered))]
    public partial string PushedLine { get; private set; } = string.Empty;

    /// <summary>The branch has a push destination (AC-5): the push switch works. Otherwise its caption says why.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffSwitch), nameof(CommitButtonText), nameof(ShowsPushToggle))]
    public partial bool ShowsPushSwitch { get; private set; }

    /// <summary>No destination: no switch is drawn, and the caption says why (DQ-244).</summary>
    public bool ShowsPushOffSwitch => !ShowsPushSwitch;

    /// <summary>
    /// The push row (review of stream C, Major 1; ADR 0075 point 2): drawn with something to commit, and with the Push offer, so the
    /// destination is named before anything is sent.
    /// </summary>
    public bool ShowsPushRow => HasChanges || CanOfferPush;

    /// <summary>The working switch: only with something to commit, as it chooses Commit or Commit and push; not while the push is a press of its own (feature 0057, AC-2).</summary>
    public bool ShowsPushToggle => HasChanges && ShowsPushSwitch && !PushIsItsOwnPress;

    /// <summary>The push switch, as the user last left it in this project (AC-9); off the first time.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitButtonText), nameof(PushSwitchName))]
    public partial bool PushOn { get; private set; }

    partial void OnPushOnChanged(bool value) => ShowPrePushLine();

    /// <summary>"To origin, as saffron/…", or why there is nowhere to push (DQ-244).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PushSwitchName), nameof(PushCaptionRuns))]
    public partial string PushCaption { get; private set; } = string.Empty;

    public IReadOnlyList<DialogRun> PushCaptionRuns => CommitSentences.CaptionRuns(PushCaption);

    /// <summary>The push switch's accessible name: its words, whether it is on, and its caption.</summary>
    public string PushSwitchName => CommitSentences.PushSwitchName(PushOn && ShowsPushSwitch, PushCaption);

    /// <summary>
    /// WsDone's primary button: "Commit and push" with the switch on and something to commit; "Commit" otherwise (AC-9). Feature 0036
    /// (AC-7): "Commit, push and open PR" with the PR switch on too.
    /// </summary>
    public string CommitButtonText => !PushesWithCommit ? CommitSentences.Commit
        : WantsPullRequest ? CommitSentences.CommitPushAndOpen : CommitSentences.CommitAndPush;

    /// <summary>Nothing to commit, but commits the remote has not got (AC-10): the panel offers Push, at a publish stop or not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffer), nameof(IsOffered), nameof(ShowsPushRow))]
    public partial bool CanOfferPush { get; private set; }

    /// <summary>The Push button is drawn: offered and no push under way.</summary>
    public bool ShowsPushOffer => CanOfferPush && !IsPushing;

    /// <summary>The Commit button is drawn: with something to commit, and no push under way.</summary>
    public bool ShowsCommitButton => HasChanges && !IsPushing;

    /// <summary>"Commit without review" is drawn left of Commit, only while the rule isn't met (DQ-213).</summary>
    public bool ShowsCommitWithoutReview => HasChanges && !RuleMet && !IsPushing;

    /// <summary>"Saffron runs git here, not the agent": the footer's line, which makes room for whatever else the footer has to hold.</summary>
    public bool ShowsGitLine => !ShowsCommitWithoutReview && !IsPushing && !ShowsTokenInFooter;

    /// <summary>
    /// Asked before a pointer press on the footer's primary button. Commit, Push and Open a pull request take turns there, so the second click of one would press the next,
    /// which sends the branch off the computer. A key is never held back.
    /// </summary>
    public bool AcceptsPrimaryPress() => _primary.AcceptsPointerPress();

    /// <summary>As <see cref="AcceptsPrimaryPress"/>, for Space or Enter on the button of a refusal: a key held since it was pressed on something else never counts (infosec of 0047 round B, L-3).</summary>
    public bool AcceptsRefusalKey() => _primary.AcceptsKeyPress();

    /// <summary>The keyboard came to the button of a refusal without the user moving it there: the wait starts again, as a key may have been typed ahead.</summary>
    public void RefusalFocusGiven() => _primary.Restart();

    /// <summary>What the primary button does, as it is drawn; a change of it is another button in the same place.</summary>
    private (int Kind, string Text) Primary =>
        ShowsPushOffer ? (1, PushButtonText) : ShowsOpenOffer ? (2, string.Empty) : ShowsCommitButton ? (3, CommitButtonText) : (0, string.Empty);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowsPushOffer) or nameof(ShowsOpenOffer) or nameof(ShowsCommitButton) or nameof(PushButtonText) or nameof(CommitButtonText))
        {
            WatchPrimary();
            FollowPressAgain();
        }

        if (e.PropertyName is nameof(HasChanges) or nameof(RuleMet) or nameof(IsPushing) or nameof(CanOfferPush) or nameof(CanOfferOpen) or nameof(ShowsTokenLine))
        {
            OnPropertyChanged(nameof(ShowsCommitWithoutReview));
            OnPropertyChanged(nameof(ShowsTokenInFooter));
            OnPropertyChanged(nameof(ShowsTokenInBody));
            OnPropertyChanged(nameof(ShowsGitLine));
        }
    }

    private void WatchPrimary(bool isNew = false)
    {
        (int, string) primary = Primary;
        if (isNew || primary != _primaryShown)
        {
            _primaryShown = primary;
            _primary.Arm(0);
            _primary.Restart();
        }
    }

    /// <summary>A push is under way: the footer shows its progress and Cancel (DQ-246).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPushOffer), nameof(ShowsCommitButton), nameof(ShowsNothingToCommit), nameof(CanAnswerPublish), nameof(ShowsOpenOffer), nameof(CanGoWithoutHooks))]
    [NotifyCanExecuteChangedFor(nameof(CancelPushCommand))]
    public partial bool IsPushing { get; private set; }

    /// <summary>"Pushing to origin…" while a push is under way.</summary>
    [ObservableProperty]
    public partial string PushProgressLine { get; private set; } = string.Empty;

    /// <summary>Feature 0057, AC-2: how many of the commits a push would send Saffron didn't make; empty when there are none, or nothing to push or commit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsOutsideLine), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string OutsideLine { get; private set; } = string.Empty;

    public bool ShowsOutsideLine => OutsideLine.Length > 0;

    /// <summary>The line opens the list of those since the thread started: not when there is none, or Saffron couldn't tell which they are.</summary>
    [ObservableProperty]
    public partial bool ShowsOutsideList { get; private set; }

    [RelayCommand]
    private async Task ShowOutsideCommitsAsync()
    {
        AllowDrafts();
        if (_state?.Push.Outside is { IsUnread: false } outside)
        {
            await _dialogs.ShowFromAnyThreadAsync(_ui, OutsideCommitSentences.List(outside)).ConfigureAwait(false);
        }
    }

    /// <summary>Feature 0057, AC-2: while a commit since the thread started isn't Saffron's, Commit and Push are two presses, whatever the switches say.</summary>
    private bool PushIsItsOwnPress => _state?.Push.Outside is { NeedsItsOwnPress: true };

    /// <summary>The primary button pushes what it commits.</summary>
    private bool PushesWithCommit => HasChanges && PushOn && ShowsPushSwitch && !PushIsItsOwnPress;

    /// <summary>When the user's pre-push hook will run on a push, and whether it runs (AC-8, DQ-247).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPrePushLine), nameof(ShowsWarnings), nameof(ShowsStrips))]
    public partial string PrePushLine { get; private set; } = string.Empty;

    public bool ShowsPrePushLine => PrePushLine.Length > 0;

    /// <summary>The Push button's accessible name: "Push to origin, as saffron/…" (review of stream C, Major 1).</summary>
    [ObservableProperty]
    public partial string PushOfferName { get; private set; } = CommitSentences.PushOffer;

    /// <summary>Stop and Finish without publishing take a press: at a stop, with nothing under way (review of stream C, minor 10).</summary>
    public bool CanAnswerPublish => IsPublishStop && !IsPushing && !IsBusy;

    /// <summary>Raised on the UI thread when a push starts: the view moves the keyboard to Cancel (review of stream C, minor 10).</summary>
    public event Action? CancelPushFocusRequested;

    /// <summary>The user changed the message, not a draft: the view keeps its box in view.</summary>
    public event Action? MessageTyped;

    /// <summary>The thread is held at a workflow's <c>publish</c> step (AC-1): Finish without publishing and Stop are offered (DQ-248).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered), nameof(CanAnswerPublish))]
    public partial bool IsPublishStop { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffered))]
    public partial string CommittedLine { get; private set; } = string.Empty;

    /// <summary>The thread's last commit in the list under "This branch" (DQ-205); empty: it has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBranchList))]
    public partial IReadOnlyList<DialogRun> CommittedRuns { get; private set; } = [];

    /// <summary>"2 earlier commits" over the last one (DQ-445); empty: it is the thread's first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsEarlierCommits))]
    public partial string EarlierCommitsText { get; private set; } = string.Empty;

    public bool ShowsEarlierCommits => EarlierCommitsText.Length > 0;

    /// <summary>"Pushed to origin as …" in that list, once the remote has the branch as it is; empty: it hasn't.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBranchList))]
    public partial IReadOnlyList<DialogRun> PushedRuns { get; private set; } = [];

    /// <summary>What was done, oldest first: committed, pushed, the pull request. It stays, under the files and the message, when something changes again.</summary>
    public bool ShowsBranchList => CommittedRuns.Count > 0 || PushedRuns.Count > 0 || HasPullRequest;

    // The commit and the push just made, until a state read after them says so itself.
    private CommitMade? _committed;
    private PushMade? _pushed;

    private void ShowBranchList()
    {
        CommitMade? made = _committed ?? _state?.LastCommit;
        CommittedRuns = made is null ? [] : CommitSentences.CommittedRuns(made);

        // The commit just made isn't in the state yet: the one the state has as the last is an earlier one by now.
        bool isNewer = _committed is { } just && _state?.LastCommit is { } last && last.Commit != just.Commit;
        EarlierCommitsText = made is null ? string.Empty : CommitSentences.EarlierCommits((_state?.EarlierCommits ?? 0) + (isNewer ? 1 : 0));
        PushedRuns = PushedLine.Length > 0 && _pushed is { } push ? CommitSentences.PushedRuns(push.Remote, push.DestinationBranch, push.WithoutHooks)
            : made is not null && _state is { Unavailable: CommitUnavailable.None, Push: { Unavailable: PushUnavailable.None, SomethingToPush: false, Remote: { } remote, DestinationBranch: { } branch } }
                ? CommitSentences.PushedRuns(remote, branch, _state.PushedWithoutHooks) : [];
    }

    /// <summary>Why nothing can be committed after a commit: the read that would say what is left failed (issue #65). Empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadFailedLine), nameof(ShowsReadFailed), nameof(ShowsRefusals), nameof(ShowsStrips))]
    public partial RefusalText? ReadFailed { get; private set; }

    public string ReadFailedLine => ReadFailed?.Line ?? string.Empty;

    public bool ShowsReadFailed => ReadFailed is not null;

    /// <summary>"Read them again" (DQ-288): the read that failed after a commit, once more.</summary>
    [RelayCommand]
    private Task ReadChangesAgainAsync()
    {
        AllowDrafts();
        return RefreshAsync();
    }

    private void FollowReadFailed()
    {
        bool before = ShowsReadFailed;
        ReadFailed = _readFailed && _awaitsRead && HasChanges ? CommitSentences.ReadAfterCommitFailed : null;
        if (ShowsReadFailed && !before)
        {
            Announced?.Invoke(ReadFailedLine);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCommit), nameof(CanCommitWithoutReview), nameof(CanAnswerPublish), nameof(CanGoWithoutHooks))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Commit: the rule met for this very tree and a message to commit with (AC-3).</summary>
    /// <remarks>Feature 0036: and, when it opens a pull request, a title and body that can be sent (AC-5).</remarks>
    public bool CanCommit => HasChanges && !_awaitsRead && RuleMet && HasMessage && !IsBusy && CanSendPullRequest;

    /// <summary>"Commit without review": only while the rule is not met (AC-5).</summary>
    public bool CanCommitWithoutReview => HasChanges && !_awaitsRead && !RuleMet && HasMessage && !IsBusy;

    private bool HasMessage => Message.Trim().Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRule), nameof(ShowsRuleOverSwitches), nameof(ShowsRuleUnderSwitches))]
    public partial string RuleSummary { get; private set; } = string.Empty;

    public bool HasRule => RuleSummary.Length > 0;

    /// <summary>The rule's rows while it is being changed (DQ-218); null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingRule), nameof(ShowsSuggestion))]
    public partial ReviewRuleEditor? RuleEditor { get; private set; }

    public bool IsEditingRule => RuleEditor is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRuleProblem))]
    public partial string RuleProblem { get; private set; } = string.Empty;

    public bool ShowsRuleProblem => RuleProblem.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSuggestion))]
    public partial IReadOnlyList<DialogRun> SuggestionLine { get; private set; } = [];

    /// <summary>What the repository suggests stands where the rule is chosen, behind Change (DQ-501).</summary>
    public bool ShowsSuggestion => IsEditingRule && SuggestionLine.Count > 0;

    /// <summary>What the reviewers it adds must return; empty with nothing to add.</summary>
    [ObservableProperty]
    public partial string SuggestedConditions { get; private set; } = string.Empty;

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
    public Task RefreshAsync() => ReadAsync(BeginRead());

    /// <summary>The same for a new state of the thread, on the UI thread. What an earlier one wished done is dropped.</summary>
    /// <param name="applied">
    /// Called once, on the UI thread, when the panel has what a read says: this one, or one that overtook it. Never once this one has failed or
    /// the thread works again. Before a draft is started, so a panel that is opened for what was read asks for its draft at once.
    /// </param>
    internal Task RefreshAsync(Action? applied)
    {
        ReadMark mark = BeginRead();
        _whenApplied = applied is null ? null : (mark.Read, applied);
        return ReadAsync(mark);
    }

    /// <param name="mark">Noted before the read begins: what changed by then is in it, and what changes from here on may not be.</param>
    private async Task ReadAsync(ReadMark mark)
    {
        if (_commits is null || _disposed)
        {
            return;
        }

        CommitState? state = null;
        ReviewRuleView? rule = null;
        HostTokenState? tokenState = null;
        try
        {
            CancellationToken stopped = _life.Token;
            state = await Task.Run(() => _commits.ReadStateAsync(_thread, stopped), stopped).ConfigureAwait(false);
            rule = Rules is not null && state.ProjectId is { } project
                ? await Task.Run(() => Rules.ReadAsync(project, stopped), stopped).ConfigureAwait(false)
                : null;
            if (PullRequests is { } pullRequests && state.PullRequest.Unavailable == PullRequestUnavailable.None)
            {
                // Feature 0036, AC-3: whether a pasted token is saved, read without the keychain's own prompt and never its value.
                tokenState = await Task.Run(() => pullRequests.ReadTokenStateAsync(_thread, stopped), stopped).ConfigureAwait(false);
            }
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

            HasArrived = true;
            if (mark.Read < _newestShown)
            {
                // A read that began after it is shown already.
                return;
            }

            // A read from before the thread last worked or committed does not make up for a later one that failed (issue #65).
            _readFailed = state is null || (_readFailed && mark.Read <= _outdatedRead);
            FollowReadFailed();
            if (state is null)
            {
                if (_whenApplied?.Read == mark.Read)
                {
                    _whenApplied = null;
                }

                return;
            }

            _newestShown = mark.Read;
            if (tokenState is { } token && !_tokenChanges.Since(mark.Token))
            {
                _tokenSaved = token == HostTokenState.Saved;
            }

            if (mark.Read > _outdatedRead)
            {
                _awaitsRead = false;
                FollowReadFailed();
                NoteSwitchesSaved(state, mark);
                Apply(WithNewer(state, mark));
                if (_whenApplied is { } wish && mark.Read >= wish.Read)
                {
                    _whenApplied = null;
                    wish.Then();
                }
            }

            if (!_ruleChanges.Since(mark.Rule))
            {
                ApplyRule(rule);
            }

            StartDraftIfWanted();
            StartPullRequestDraftIfWanted();
        });
    }

    /// <summary>
    /// A switch whose save failed follows the project again once the store itself says off, as the panel does (on the UI thread): from a
    /// read of the store begun since the switch was last turned, never from what the panel put in its place.
    /// </summary>
    private void NoteSwitchesSaved(CommitState read, ReadMark mark)
    {
        if (read.Unavailable != CommitUnavailable.None)
        {
            return;
        }

        _pushUnsaved &= read.PushOn || _pushTurns.Since(mark.Push);
        _pullRequestUnsaved &= read.PullRequest.On || read.PullRequest.Unavailable != PullRequestUnavailable.None || _pullRequestTurns.Since(mark.PullRequestSwitch);
    }

    /// <summary>
    /// A state read with, in place of what it says of them, the pull request and the switches that changed after it began (on the UI
    /// thread; issues #53 and #64). Were the read the newer of the two after all, the pull request's own change is on its way, and a
    /// switch reads as the user left it.
    /// </summary>
    private CommitState WithNewer(CommitState read, ReadMark mark)
    {
        PullRequestFacts facts = read.PullRequest;
        if (_pullRequestChanges.Since(mark.PullRequest) && _changedPullRequest is { } changed)
        {
            facts = facts with { Opened = changed, RemoveWhenMerged = changed.RemoveWhenMerged };
        }

        if (_removeTurns.Since(mark.Remove))
        {
            facts = facts with { RemoveWhenMerged = RemoveOn, Opened = facts.Opened is { } opened ? opened with { RemoveWhenMerged = RemoveOn } : null };
        }

        return read with
        {
            PushOn = _pushTurns.Since(mark.Push) ? PushOn : read.PushOn,
            Hooks = _hooksAnswers.Since(mark.Hooks) && _state is { } shown ? shown.Hooks : read.Hooks,
            PullRequest = facts with
            {
                On = _pullRequestTurns.Since(mark.PullRequestSwitch) ? PullRequestOn : facts.On,
                Draft = _draftTurns.Since(mark.Draft) ? DraftOn : facts.Draft,
            },
        };
    }

    /// <summary>
    /// The thread shows the panel, or stops showing it (on the UI thread). The diff is sent for a draft only once the panel is shown
    /// with something to commit and an empty box, so opening a thread never sends it (reviewer, Major 1).
    /// </summary>
    /// <param name="open">
    /// The thread's panel is open on Changes, whether or not there is a commit to show there: opening it reads again after a read that
    /// failed (issue #65).
    /// </param>
    public void SetShown(bool shown, bool open)
    {
        if (_readFailed && ((shown && !_shown) || (open && !_open)))
        {
            _readFailed = false;
            FollowReadFailed();
            ReadAgain = RefreshAsync();
        }

        if (shown && !_shown)
        {
            WatchPrimary(isNew: true);
        }

        _open = open;
        _shown = shown;
        StartDraftIfWanted();
        StartPullRequestDraftIfWanted();
    }

    /// <summary>
    /// The thread was opened by something that may not be the user (feature 0037, AC-15): neither the diff nor the message is sent
    /// for a draft, even with the panel shown, until <see cref="AllowDrafts"/>. On the UI thread.
    /// </summary>
    public void HoldDrafts()
    {
        _draftsHeld = true;
        StartDraftIfWanted();
    }

    /// <summary>The user acted, held or not: the window holds no draft of a thread opened after this either. On the UI thread.</summary>
    public event Action? DraftsAllowed;

    /// <summary>
    /// The user acts in the window: a draft that was held starts. Each of the panel's own commands calls it too, for a tool that
    /// works through accessibility actions and presses no key and no pointer button. On the UI thread.
    /// </summary>
    public void AllowDrafts()
    {
        DraftsAllowed?.Invoke();
        if (!_draftsHeld)
        {
            return;
        }

        _draftsHeld = false;
        StartDraftIfWanted();
        StartPullRequestDraftIfWanted();
    }

    /// <summary>
    /// The thread is working again: nothing is offered until it stops and the state is read again, not even by a read that had already
    /// begun (issue #64). On the UI thread.
    /// </summary>
    public void Withdraw()
    {
        _outdatedRead = Volatile.Read(ref _reads);
        _whenApplied = null;
        CommittedLine = string.Empty;
        _committed = null;
        Refusal = null;
        RefusalDetail = string.Empty;
        PushedLine = string.Empty;
        OpenedLine = string.Empty;
        DropDraft();
        Apply(CommitState.Without(_thread, CommitUnavailable.ThreadWorking));
        FollowReadFailed();
    }

    /// <summary>
    /// A draft made for a tree that is gone goes with it: an untyped box is emptied and a new draft may be asked for (reviewer,
    /// Major 2). What the user typed stays.
    /// </summary>
    private void DropDraft()
    {
        _draftRound++;

        if (_draftCancel is { } underWay)
        {
            _draftCancel = null;
            _ = CancelDraftAsync(underWay);
        }

        _draftAsked = false;
        _draftTree = null;
        ShowsDraftOffer = false;
        IsDrafting = false;
        if (_typed)
        {
            // Its draft will not come to say so.
            DraftLine = DraftLine == CommitSentences.Drafting ? CommitSentences.OwnMessage : DraftLine;
            return;
        }

        _settingDraft = true;
        Message = string.Empty;
        _settingDraft = false;
        DraftLine = string.Empty;
    }

    /// <summary>Cancels a draft off the UI thread: what the provider does to stop its process runs on the cancelling one.</summary>
    private static async Task CancelDraftAsync(CancellationTokenSource draft)
    {
        await draft.CancelAsync().ConfigureAwait(false);
        draft.Dispose();
    }

    private void StartDraftIfWanted()
    {
        if (_disposed || _drafts is null)
        {
            ShowsDraftOffer = false;
            return;
        }

        if (_draftAsked)
        {
            // This tree's draft was started: nothing is held back.
            ShowsDraftOffer = false;
            _heldBack = null;
            return;
        }

        DraftHeldBack? why = !_shown ? DraftHeldBack.NotShown
            : _awaitsRead ? DraftHeldBack.AwaitingRead
            : !HasChanges || _state?.Tree is null ? DraftHeldBack.NoChanges
            : _typed ? DraftHeldBack.Typed
            : _draftsHeld ? DraftHeldBack.Held
            : null;
        ShowsDraftOffer = why == DraftHeldBack.Held;
        if (why != _heldBack && why is { } reason)
        {
            DraftNotStarted?.Invoke(reason);
        }

        _heldBack = why;
        if (why is not null || _state?.Tree is not { } tree)
        {
            return;
        }

        _draftAsked = true;
        _draftTree = tree;
        IsDrafting = true;
        DraftLine = CommitSentences.Drafting;
        _draftCancel = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        _ = DraftAsync(_drafts, ++_draftRound, _draftCancel.Token);
    }

    private async Task DraftAsync(ICommitMessageDrafts drafts, int round, CancellationToken stopped)
    {
        CommitDraft draft = new(Message: null);
        try
        {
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

    /// <summary>Told on the UI thread why no message is being drafted, once for each change of the reason, for the log (feature 0049, AC-16).</summary>
    public Action<DraftHeldBack>? DraftNotStarted { get; init; }

    private static void Report(Exception failure)
    {
        if (failure is not OperationCanceledException and not ObjectDisposedException)
        {
            Subscription.Faulted?.Invoke(failure);
        }
    }

    private void Apply(CommitState state)
    {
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
        RuleLine = state.Review.RuleProblem ?? (state.Review.Met ? CommitSentences.RuleMet : CommitSentences.WaitingFor(state.Review.Reviewers));
        ShowHooksLine();
        NoCopyRuns = CommitWarnings.NoCopy(state);
        AttributesWarning = state.TouchesHooksOrAttributes ? CommitWarnings.HooksOrAttributes : string.Empty;
        CommandsWarning = state.TouchesProjectCommands ? CommitWarnings.ProjectCommands : string.Empty;
        ApplyPush(state);
        HasChanges = state.HasChanges;
        ApplyPullRequest(state.PullRequest);
        ShowBranchList();
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(IsOffered));
        OnPropertyChanged(nameof(CanGoWithoutHooks));
        FollowPressAgain(isRead: true);
        FollowRefusedHooks();
        TellOffer();
    }

    /// <summary>
    /// Tells the thread when what it was last told of the offer no longer holds (on the UI thread). Compared with what was told, never with
    /// what was offered a moment before: a report that arrived in between made the offer true without a word, so the changes at the end of
    /// the run told nothing either, the panel was taken as not shown and no message was drafted (feature 0049, AC-15).
    /// </summary>
    private void TellOffer()
    {
        if (_offerTold == IsOffered)
        {
            return;
        }

        _offerTold = IsOffered;
        OfferChanged?.Invoke();
    }

    /// <summary>Feature 0035: the switch, its caption, the Push offer, the pre-push line and the publish stop, from the state read.</summary>
    private void ApplyPush(CommitState state)
    {
        bool reachable = state.Unavailable == CommitUnavailable.None;
        ShowsPushSwitch = reachable && state.Push.Unavailable == PushUnavailable.None;
        if (!_pushTurns.IsUnderWay)
        {
            PushOn = state.PushOn && !_pushUnsaved;
        }

        PushCaption = reachable ? CommitSentences.PushCaption(state.Push) : string.Empty;
        CanOfferPush = reachable && !state.HasChanges && state.Push.CanPush && state.Push.Commit is not null;
        PushOfferName = ShowsPushSwitch ? CommitSentences.PushOfferName(state.Push) : CommitSentences.PushOffer;
        IsPublishStop = state.PublishStep is not null;
        bool pushes = CanOfferPush || (state.HasChanges && ShowsPushSwitch);
        OutsideLine = pushes && state.Push.Outside is { } outside ? OutsideCommitSentences.Line(outside, commitsFirst: state.HasChanges) : string.Empty;
        ShowsOutsideList = OutsideLine.Length > 0 && state.Push.Outside is { IsUnread: false, Count: > 0 };
        OnPropertyChanged(nameof(ShowsPushToggle));
        OnPropertyChanged(nameof(CommitButtonText));
        ShowPrePushLine();
    }

    private void ShowHooksLine() => HooksLine = _holdsHookLines || _state is not { HooksWillRun: true } state ? string.Empty : state.Hooks switch
    {
        HooksAnswer.Run => CommitWarnings.HooksRun,
        HooksAnswer.Skip => CommitSentences.HooksSkipped,
        _ => string.Empty,
    };

    /// <summary>
    /// The pre-push line, only when a push would happen: the switch on with something to commit, or the Push offer (review of
    /// stream C, suggestion).
    /// </summary>
    private void ShowPrePushLine()
    {
        if (_holdsHookLines || _state is not { } state || !ShowsPushSwitch || !state.Push.PrePushHookWillRun || !((PushOn && state.HasChanges && !PushIsItsOwnPress) || CanOfferPush))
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
        if (!IsEditingRule)
        {
            RuleProblem = rule.Problem ?? string.Empty;
        }

        _suggestionId = rule.Suggestion?.Id;
        SuggestionLine = rule.Suggestion is { } suggestion ? CommitSentences.Suggestion(suggestion) : [];
        SuggestedConditions = rule.Suggestion is { Problem: null } readable ? CommitSentences.SuggestedConditions(readable) : string.Empty;
        CanAcceptSuggestion = rule.Suggestion is { Problem: null, Adds.Count: > 0 };
    }

    /// <summary>
    /// The engine's answer to the user's Save, Accept or Refuse (on the UI thread): a rule with no problem closes the box, and one with a
    /// problem says so in it. A read of the rule does neither, as the user may be writing in the box (issue #64).
    /// </summary>
    /// <param name="keepsRows">The rows are open and it was not they that were saved: they stay, with whoever the user accepted added to them.</param>
    private void ApplyRuleAnswer(ReviewRuleView rule, bool keepsRows = false)
    {
        _ruleChanges.Changed();
        ApplyRule(rule);
        RuleProblem = !IsEditingRule ? rule.Problem ?? string.Empty : string.Empty;
        if (rule.Problem is null && keepsRows)
        {
            RuleEditor?.TakeIn(rule.Reviewers);
        }
        else if (rule.Problem is null)
        {
            RuleEditor = null;
        }
        else
        {
            RuleEditor?.Refuse(rule.Problem);
        }
    }

    private void ApplyDraft(int round, CommitDraft draft)
    {
        if (round != _draftRound || _disposed)
        {
            return;
        }

        _draftCancel?.Dispose();
        _draftCancel = null;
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

        // Feature 0036, AC-5: the pull request's title and body follow the drafted message, until the user edits them.
        StartPullRequestDraftIfWanted();
    }

    [RelayCommand]
    private void ViewWholeDiff()
    {
        AllowDrafts();
        WholeDiffRequested?.Invoke();
    }

    /// <summary>Commit (AC-3): asks the hooks question first when it has not been answered.</summary>
    [RelayCommand]
    private Task CommitAsync()
    {
        AllowDrafts();
        return CommitCoreAsync(withoutReview: false);
    }

    /// <summary>
    /// "Commit without hooks" or "Push without hooks" (ADR 0075, amendment 8; issue #72): what was refused, once more and as it was, for this press alone. Without another
    /// question: the refusal is the question, and it runs less. A commit is not pushed and a push opens nothing: neither says so on its button, and each is offered next.
    /// </summary>
    [RelayCommand]
    private Task GoWithoutHooksAsync()
    {
        AllowDrafts();
        return _refusedForHooks is not { } refused || !CanGoWithoutHooks || !_primary.AcceptsPointerPress() ? Task.CompletedTask
            : refused.PushHead is { } head ? PushCoreAsync(head, withoutHooks: true)
            : CommitCoreAsync(refused.WithoutReview, refused);
    }

    /// <summary>"Commit without review" (AC-5): asks first, in the window's dialog, and says the thread records it.</summary>
    [RelayCommand]
    private Task CommitWithoutReviewAsync()
    {
        AllowDrafts();
        return CommitCoreAsync(withoutReview: true);
    }

    private async Task CommitCoreAsync(bool withoutReview, Refused? withoutHooks = null)
    {
        if (_commits is null || _state is not { Tree: { } tree } state || IsBusy || _awaitsRead)
        {
            return;
        }

        PullRequestRefused? refused = null;

        // Only the tree that was refused goes without hooks: the engine refuses it when the folder holds another by now.
        tree = withoutHooks?.Tree ?? tree;
        string? listed = withoutHooks is null ? state.Listed : withoutHooks.Listed;
        string message = Message;
        // Decided on record (review of stream C, Major 2): Commit without review never pushes; the Push offer follows the commit.
        bool push = !withoutReview && PushOn && ShowsPushSwitch && !PushIsItsOwnPress;
        bool pushesNow = push && withoutHooks is null;

        // Feature 0036, AC-7: so it never opens a pull request either. What is opened is exactly the editor's text (AC-5).
        PullRequestEdit? pullRequest = pushesNow && WantsPullRequest ? EditorText() : null;
        PushShown? shown = push ? state.Push.Shown : null;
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
            if (withoutReview && withoutHooks is null && await _dialogs.ShowFromAnyThreadAsync(_ui, WithoutReviewDialog(state)).ConfigureAwait(false) != 1)
            {
                return;
            }

            // Commit and push (AC-9): the push's progress and Cancel show from the start, as the call is one; Cancel kills git.
            cancel = pushesNow ? StartPushing(state.Push.Remote, opens: pullRequest is not null) : null;
            CancellationToken token = cancel?.Token ?? CancellationToken.None;
            CommitRequest request = new(_thread, tree, message) { Listed = listed, Push = push, PushShown = shown, PullRequest = pullRequest, WithoutHooks = withoutHooks is not null };
            CommitResult result = await Task.Run(() => withoutReview
                ? _commits.CommitWithoutReviewAsync(request, token)
                : _commits.CommitAsync(request, token)).ConfigureAwait(false);

            // Counted here and not in the post, which may run after the read that follows has begun.
            int begun = Volatile.Read(ref _reads);
            _ui.Post(() => ApplyResult(result, begun, tree, listed, withoutReview));
            refused = (result as Committed)?.PullRequest as PullRequestRefused;
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                StopPushing(cancel);
            });
        }

        await AskForTokenIfNeededAsync(refused).ConfigureAwait(false);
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
        _ui.Post(() =>
        {
            // Only the answer: the state may have been read again while the question was open.
            _hooksAnswers.Changed();
            _state = _state is { } shown ? shown with { Hooks = answer } : null;
        });
        return state with { Hooks = answer };
    }

    /// <summary>Clears the last action's lines before another (on the UI thread).</summary>
    private void ClearOutcome()
    {
        Refusal = null;
        RefusalDetail = string.Empty;
        PushedLine = string.Empty;
        OpenedLine = string.Empty;
    }

    /// <summary>
    /// Shows "Pushing to origin…" and Cancel (on the UI thread); the token source is the call's. With a pull request opened after the
    /// push (feature 0036), "Pushing to origin, then opening the pull request…" (DQ-252).
    /// </summary>
    private CancellationTokenSource StartPushing(string? remote, bool opens = false) => StartProgress(
        opens ? CommitSentences.PushingAndOpening(remote ?? string.Empty) : CommitSentences.Pushing(remote ?? string.Empty),
        CommitSentences.CancelPushName);

    /// <summary>Shows the progress line and Cancel, named <paramref name="cancelName"/> (on the UI thread); the token source is the call's.</summary>
    private CancellationTokenSource StartProgress(string line, string cancelName)
    {
        CancellationTokenSource cancel = new();
        _ui.Post(() =>
        {
            _pushCancel = cancel;
            PushProgressLine = line;
            CancelName = cancelName;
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
        AllowDrafts();
        if (_commits is null || !ShowsPushSwitch)
        {
            return;
        }

        // Feature 0036, AC-7: a pull request is opened only from a pushed branch, so turning push off turns the PR switch off.
        bool wanted = !PushOn;
        await TurnAsync(_commits, push: wanted, pullRequest: !wanted && PullRequestOn && PullRequests is not null ? false : null).ConfigureAwait(false);
    }

    /// <summary>
    /// Turns the push switch, the PR switch or both (null: not that one) on the UI thread, with everything the panel draws from them, so
    /// what a button says and sends is what the user has chosen, saved or not. Then keeps them for the project and shows what was kept. A
    /// save that fails leaves the switch off, and off it stays until a save succeeds: neither a push nor a pull request comes from a
    /// switch the user did not see turn on (issue #64, infosec L-2 and L-3).
    /// </summary>
    private async Task TurnAsync(ICommitService commits, bool? push, bool? pullRequest)
    {
        PushOn = push ?? PushOn;
        PullRequestOn = pullRequest ?? PullRequestOn;
        if (push is not null)
        {
            _pushTurns.Begin();
        }

        if (pullRequest is not null)
        {
            _pullRequestTurns.Begin();
        }

        ClearSwitchProblem();
        ShowPullRequestPart();
        bool? pushKept = null;
        bool? pullRequestKept = null;
        bool failed = false;

        // Posted within the save, so before the next one can begin: what each save came to is shown in the order they were turned.
        Task saved = _switchSaves = SaveAfterAsync(_switchSaves, async () =>
        {
            failed = !await SavedAsync(SaveAsync()).ConfigureAwait(false);
            _ui.Post(ShowKept);
        });
        await saved.ConfigureAwait(false);

        async Task SaveAsync()
        {
            try
            {
                if (pullRequest == false)
                {
                    pullRequestKept = await PullRequests!.SetPullRequestSwitchAsync(_thread, pullRequestOn: false, CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                // Off is kept for each that can be, even when the other could not be.
                if (push is { } pushOn)
                {
                    pushKept = await commits.SetPushSwitchAsync(_thread, pushOn, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (pullRequest == true)
            {
                pullRequestKept = await PullRequests!.SetPullRequestSwitchAsync(_thread, pullRequestOn: true, CancellationToken.None).ConfigureAwait(false);
            }
        }

        // An answer can turn a switch off, never on: the user turned it on or off last, and the panel has shown that since.
        void ShowKept()
        {
            if (push is not null)
            {
                _pushTurns.End();
                if (!_pushTurns.IsUnderWay)
                {
                    _pushUnsaved = pushKept is null;
                    PushOn &= pushKept ?? false;
                }
            }

            if (pullRequest is not null)
            {
                _pullRequestTurns.End();
                if (!_pullRequestTurns.IsUnderWay)
                {
                    _pullRequestUnsaved = pullRequestKept is null;
                    PullRequestOn &= pullRequestKept ?? false;
                }
            }

            if (_state is { } state)
            {
                _state = state with { PushOn = PushOn, PullRequest = state.PullRequest with { On = PullRequestOn } };
                ShowPullRequestPart();
            }

            if (failed)
            {
                ShowSwitchProblem(CommitSentences.SwitchNotSavedOff);
            }
        }
    }

    /// <summary>Whether a switch was saved: a save that fails is said in the panel, never thrown out of the switch's command.</summary>
    private static async Task<bool> SavedAsync(Task save)
    {
        try
        {
            await save.ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // Whatever the store throws, the panel outlives it: the type is logged by the head, and the panel says the switch was not saved.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
            return false;
        }
    }

    private void ShowSwitchProblem(string sentence)
    {
        Refusal = CommitRefusals.Switch(sentence);
        RefusalDetail = string.Empty;
        Announced?.Invoke(sentence);
    }

    /// <summary>A switch is turned again: the line of a save that failed goes; another refusal's stays.</summary>
    private void ClearSwitchProblem()
    {
        if (Refusal?.What is CommitSentences.SwitchNotSaved or CommitSentences.SwitchNotSavedOff)
        {
            Refusal = null;
        }
    }

    /// <summary>Runs a save off the UI thread once the one before it has ended, kept or not.</summary>
    private static async Task SaveAfterAsync(Task before, Func<Task> save)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await Task.Run(save).ConfigureAwait(false);
    }

    /// <summary>
    /// Push (AC-10): the branch as the panel showed it, with nothing to commit first. Asks the hooks question first when the user's
    /// pre-push hook would run and the project has not answered. Cancel cancels the call's token, which kills git.
    /// </summary>
    [RelayCommand]
    private Task PushAsync()
    {
        AllowDrafts();
        return _state?.Push.Commit is { } head && CanSendPullRequest ? PushCoreAsync(head, withoutHooks: false) : Task.CompletedTask;
    }

    private async Task PushCoreAsync(string head, bool withoutHooks)
    {
        if (_commits is null || _state is not { Push.CanPush: true } state || IsBusy || IsPushing)
        {
            return;
        }

        // Feature 0036, AC-7: "Push and open PR" opens from exactly the editor's text once pushed.
        PullRequestEdit? pullRequest = WantsPullRequest && !withoutHooks ? EditorText() : null;
        PushShown shown = state.Push.Shown;
        PullRequestRefused? refused = null;
        IsBusy = true;
        ClearOutcome();
        CancellationTokenSource? cancel = null;
        try
        {
            if (await AnswerHooksIfAskedAsync(_commits, state, push: true) is null)
            {
                return;
            }

            cancel = StartPushing(state.Push.Remote, opens: pullRequest is not null);
            CancellationToken token = cancel.Token;
            PushRequest request = new(_thread, head) { Shown = shown, PullRequest = pullRequest, WithoutHooks = withoutHooks };
            PushResult result = await Task.Run(() => _commits.PushAsync(request, token)).ConfigureAwait(false);
            _ui.Post(() => ApplyPushResult(result, head));
            refused = (result as BranchPushed)?.PullRequest as PullRequestRefused;
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                StopPushing(cancel);
            });
        }

        await AskForTokenIfNeededAsync(refused).ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>Cancel while a push is under way (DQ-246): git is killed and the push is refused as cancelled.</summary>
    [RelayCommand(CanExecute = nameof(IsPushing))]
    private void CancelPush()
    {
        AllowDrafts();
        _pushCancel?.Cancel();
    }

    /// <summary>"Finish without publishing" at a publish stop (AC-2): the step completes with nothing sent.</summary>
    [RelayCommand]
    private Task FinishWithoutPublishingAsync()
    {
        AllowDrafts();
        return AnswerPublishAsync(stop: false);
    }

    /// <summary>Stop at a publish stop (AC-2): the thread stops, as a gate's Stop stops it, with no question first.</summary>
    [RelayCommand]
    private Task StopAtPublishAsync()
    {
        AllowDrafts();
        return AnswerPublishAsync(stop: true);
    }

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
                    Refusal = new RefusalText(CommitSentences.PublishAnswerRefused(block));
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

    private void ApplyPushResult(PushResult result, string head)
    {
        switch (result)
        {
            case BranchPushed pushed:
                Refusal = null;
                RefusalDetail = string.Empty;
                _pushed = pushed.Push;
                PushedLine = CommitSentences.Pushed(pushed.Push);
                ShowBranchList();
                Announced?.Invoke(PushedLine);
                if (pushed.PullRequest is { } pullRequest)
                {
                    // Each part stands (AC-7): a failed opening leaves the push made, and its sentence shows under it.
                    ApplyPullRequestResult(pullRequest);
                }

                break;
            case PushRefused refused:
                if (refused.Reason is PushRefusal.HooksNotChanged or PushRefusal.HooksAnswerChanged)
                {
                    // Of a commit just made, whether there is something to push is not read yet.
                    RefuseAgain(new PressAgain(() => CanOfferPush || _awaitsRead ? PushButtonText : null, button => CommitRefusals.Of(refused, button)));
                }
                else
                {
                    Refusal = CommitRefusals.Of(refused, PushButtonText);
                }

                _hooksRefusal = refused.Reason == PushRefusal.HooksChanged ? Refusal : null;
                FollowRefusedHooks();
                if (refused is { Reason: PushRefusal.HooksChanged, OffersWithoutHooks: true })
                {
                    OfferWithoutHooks(new Refused(string.Empty, Listed: null, WithoutReview: false, head));
                }

                RefusalDetail = refused.GitReason ?? string.Empty;
                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    /// <summary>What a commit came to (on the UI thread); <paramref name="begun"/>: the reads begun before it was known, which may not know of it.</summary>
    private void ApplyResult(CommitResult result, int begun, string tree, string? listed, bool withoutReview)
    {
        switch (result)
        {
            case Committed committed:
                Refusal = null;
                CommittedLine = CommitSentences.Committed(committed.Commit);
                _committed = committed.Commit;
                ShowBranchList();
                Announced?.Invoke(CommittedLine);
                _outdatedRead = Math.Max(_outdatedRead, begun);
                _awaitsRead = true;
                _typed = false;
                DropDraft();
                OnPropertyChanged(nameof(CanCommit));
                OnPropertyChanged(nameof(CanCommitWithoutReview));
                if (committed.Push is { } push)
                {
                    // A push refused after the commit leaves the commit made: both lines show (AC-9).
                    ApplyPushResult(push, committed.Commit.Commit);
                }

                if (committed.PullRequest is { } pullRequest)
                {
                    // Feature 0036, AC-7: each part stands; a failed opening leaves the commit and the push made.
                    ApplyPullRequestResult(pullRequest);
                }

                break;
            case CommitRefused refused:
                string? Button() => !HasChanges || (withoutReview && RuleMet) ? null : withoutReview ? CommitSentences.CommitWithoutReview : CommitButtonText;
                if (refused.Reason is CommitRefusal.HooksNotChanged or CommitRefusal.HooksAnswerChanged)
                {
                    RefuseAgain(new PressAgain(Button, button => CommitRefusals.Of(refused, button)));
                }
                else
                {
                    Refusal = CommitRefusals.Of(refused, Button());
                }

                _hooksRefusal = refused.Reason == CommitRefusal.HooksChanged ? Refusal : null;
                FollowRefusedHooks();
                if (refused is { Reason: CommitRefusal.HooksChanged, OffersWithoutHooks: true })
                {
                    OfferWithoutHooks(new Refused(tree, listed, withoutReview, PushHead: null));
                }

                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    /// <summary>Feature 0036: the pull request part of a state read (on the UI thread).</summary>
    private void ApplyPullRequest(PullRequestFacts facts)
    {
        _opened = facts.Opened;
        if (!_pullRequestTurns.IsUnderWay)
        {
            PullRequestOn = facts.On && !_pullRequestUnsaved;
        }

        if (!_draftTurns.IsUnderWay)
        {
            DraftOn = facts.Draft;
        }

        if (!_removeTurns.IsUnderWay)
        {
            RemoveOn = facts.Opened?.RemoveWhenMerged ?? facts.RemoveWhenMerged;
        }

        ActionsWarning = facts.TouchesActions ? CommitWarnings.Actions : string.Empty;
        ActionsNote = facts is { ActionsAlreadyThere: true, TouchesActions: false } ? CommitWarnings.ActionsThere : string.Empty;
        ShowPullRequestPart();
    }

    /// <summary>
    /// What the pull request part draws, from the state and the pull request last shown (on the UI thread; AC-1, AC-7, AC-11): the PR
    /// switch or its reason, the editor and the draft switch while the primary button opens one, the Open offer, the remove switch,
    /// and the pull request's link, checks and merge watch once it has one.
    /// </summary>
    private void ShowPullRequestPart()
    {
        CommitState? state = _state;
        PullRequestFacts facts = state?.PullRequest ?? PullRequestFacts.None;
        bool reachable = state?.Unavailable == CommitUnavailable.None;
        bool available = reachable && PullRequests is not null && facts.Unavailable == PullRequestUnavailable.None;
        PullRequestView? opened = _opened;
        string reason = PullRequests is null ? CommitSentences.ComesLater : CommitSentences.NoPullRequest(facts.Unavailable, state?.Push.Unavailable ?? PushUnavailable.NoCommitPlace);

        HasPullRequest = opened is not null;
        CanOfferOpen = available && opened is null && state is { HasChanges: false, Push: { Unavailable: PushUnavailable.None, CanPush: false, Commit: not null } } pushed
            && (pushed.LastCommit is not null || pushed.HasPushed || facts.StepAsks);
        ShowsPullRequestRow = reachable && (HasChanges || CanOfferPush) && opened is null;
        ShowsPullRequestToggle = ShowsPullRequestRow && available && !(HasChanges && PushIsItsOwnPress);
        PullRequestCaption = !reachable ? string.Empty : available ? CommitSentences.PullRequestCaption(facts.Host ?? string.Empty, facts.Repository) : reason;
        WantsPullRequest = available && opened is null
            && ((PullRequestOn && (PushesWithCommit || CanOfferPush)) || CanOfferOpen);
        PullRequestProblem = WantsPullRequest ? ProblemOfEditor() : string.Empty;

        bool ended = opened?.Watch.Status is MergeWatchStatus.Removed or MergeWatchStatus.KeptBranchMoved or MergeWatchStatus.KeptWorkTreeChanged
            or MergeWatchStatus.KeptClosedUnmerged or MergeWatchStatus.KeptWatchExpired or MergeWatchStatus.KeptRemovalFailed
            or MergeWatchStatus.KeptHooksReachTree or MergeWatchStatus.KeptFiltersReachTree or MergeWatchStatus.KeptSettingsInProject
            or MergeWatchStatus.KeptHeadElsewhere;
        // With nowhere to push, the push's own row says why, once (DQ-249; CommitPanel, "No push here").
        bool nowhere = PullRequests is not null && opened is null && facts.Unavailable == PullRequestUnavailable.NoPushDestination;
        ShowsRemoveRow = reachable && (ShowsPullRequestRow || CanOfferOpen || opened is not null) && !ended && !nowhere;
        ShowsRemoveToggle = ShowsRemoveRow && facts.RemoveWhenMergedOffered && (available || opened is not null);
        MergeWatchStatus watch = opened?.Watch.Status ?? MergeWatchStatus.Off;
        MergeWatchText = opened is null ? string.Empty : CommitSentences.MergeWatch(opened.Watch);
        ShowsMergeWatchLine = ended || watch == MergeWatchStatus.CouldNotCheck;
        MergeKept = WorktreeRefusals.KeptAfterMerge(watch);
        MergeWatchMark = watch switch
        {
            MergeWatchStatus.Removed => StatusMarkKind.Done,
            MergeWatchStatus.KeptClosedUnmerged or MergeWatchStatus.KeptWatchExpired => StatusMarkKind.Waiting,
            _ => StatusMarkKind.Caution,
        };
        RemoveCaption = ShowsRemoveToggle ? (MergeWatchText.Length > 0 && !ShowsMergeWatchLine ? MergeWatchText : CommitSentences.RemoveCaption) : !facts.RemoveWhenMergedOffered && PullRequests is not null ? CommitSentences.RemoveNotOffered : reason;
        ShowsTokenLine = _tokenSaved && (WantsPullRequest || opened is not null);

        PullRequestLinkText = opened is null ? string.Empty : CommitSentences.PullRequestLink(opened.Number, opened.Host);
        PullRequestLinkName = opened is null ? string.Empty : CommitSentences.PullRequestLinkName(opened.Number, opened.Host);
        IsDraftPullRequest = opened?.Draft == true;
        AlreadyOpenLine = opened is { AlreadyOpen: true } found ? CommitSentences.AlreadyOpen(found.Number) : string.Empty;
        ChecksText = opened is null ? string.Empty : CommitSentences.Checks(opened.Checks);
        ChecksMark = opened?.Checks.Status switch
        {
            ChecksStatus.Passed => StatusMarkKind.Done,
            ChecksStatus.Failed => StatusMarkKind.Stopped,
            ChecksStatus.NoChecks or ChecksStatus.StoppedWaiting => StatusMarkKind.Waiting,
            ChecksStatus.CouldNotCheck => StatusMarkKind.Caution,
            _ => StatusMarkKind.Working,
        };
        CanWaitAgain = opened?.Checks.Status == ChecksStatus.StoppedWaiting;
        OnPropertyChanged(nameof(ShowsPullRequestEditor));
        OnPropertyChanged(nameof(ShowsDraftRow));
        OnPropertyChanged(nameof(ShowsChecksLine));
        OnPropertyChanged(nameof(CommitButtonText));
        OnPropertyChanged(nameof(PushButtonText));
        OnPropertyChanged(nameof(PushPrimaryName));
        OnPropertyChanged(nameof(CanSendPullRequest));
        OnPropertyChanged(nameof(CanCommit));
        OnPropertyChanged(nameof(CanCommitWithoutReview));
        OnPropertyChanged(nameof(ShowsOpenOffer));
        OnPropertyChanged(nameof(PullRequestSwitchName));
        OnPropertyChanged(nameof(RemoveSwitchName));
        OnPropertyChanged(nameof(IsOffered));
        StartPullRequestDraftIfWanted();
    }

    /// <summary>
    /// The commit message box lost the keyboard (review of stream C, UI): the title and body are drafted again from what was typed, unless
    /// the user has edited them. No timer: the view calls this from the box's Unfocused.
    /// </summary>
    public void MessageBoxLeft() => StartPullRequestDraftIfWanted();

    /// <summary>The pull request's title or body took the keyboard: as <see cref="MessageBoxLeft"/>, so the editor shows the typed message's draft.</summary>
    public void PullRequestEditorEntered() => StartPullRequestDraftIfWanted();

    /// <summary>The editor's text exactly as it is, with the draft switch (AC-5, AC-6).</summary>
    private PullRequestEdit EditorText() => new(PullRequestTitle, PullRequestBody, DraftOn) { Host = _state?.PullRequest.Host, Repository = _state?.PullRequest.Repository };

    /// <summary>The limits the panel can tell before sending (AC-5); a hidden character is the engine's to refuse.</summary>
    private string ProblemOfEditor()
    {
        PullRequestRefusal? problem = string.IsNullOrWhiteSpace(PullRequestTitle) ? PullRequestRefusal.TitleEmpty
            : PullRequestTitle.Length > PullRequestText.MostTitleCharacters ? PullRequestRefusal.TitleTooLong
            : PullRequestBody.Length > PullRequestText.MostBodyCharacters ? PullRequestRefusal.BodyTooLong
            : null;
        return problem is { } reason && !IsDraftingPullRequest ? CommitSentences.RefusedPullRequest(new PullRequestRefused(reason)) : string.Empty;
    }

    /// <summary>The user changed the title or the body: a later draft never replaces it, and the limits are checked again.</summary>
    private void PullRequestEdited()
    {
        if (!_settingPullRequestText)
        {
            _pullRequestTyped = true;
            PullRequestHint = PullRequestHint == CommitSentences.DraftWaits ? string.Empty : PullRequestHint;
        }

        PullRequestProblem = WantsPullRequest ? ProblemOfEditor() : string.Empty;
        OnPropertyChanged(nameof(CommitButtonText));
    }

    /// <summary>
    /// Drafts the title and body once the editor shows (AC-5), from the message in the box when committing and the engine's own
    /// choice otherwise; never over what the user typed, and not while the commit message is still being drafted.
    /// </summary>
    private void StartPullRequestDraftIfWanted()
    {
        if (!_shown || _disposed || !WantsPullRequest || _pullRequestTyped || PullRequests is not { } pullRequests)
        {
            return;
        }

        if (_draftsHeld)
        {
            // DQ-437: with something to commit the link under the message starts both; without, "Draft it" stands beside this (DQ-533).
            PullRequestHint = _pullRequestDraftAsked ? PullRequestHint : CommitSentences.DraftWaits;
            return;
        }

        // With something to commit the draft comes only from the message in the box (AC-5; review of stream C, Major 2): none is
        // asked for while the box is empty or its own draft is coming. With nothing to commit, the engine drafts from the branch.
        string? message = HasChanges ? Message : null;
        if (HasChanges && (IsDrafting || Message.Trim().Length == 0))
        {
            PullRequestHint = IsDrafting ? CommitSentences.DraftingPullRequest : CommitSentences.PullRequestWaitsForMessage;
            return;
        }

        if (_pullRequestDraftAsked && string.Equals(message, _pullRequestDraftMessage, StringComparison.Ordinal))
        {
            return;
        }

        _pullRequestDraftAsked = true;
        _pullRequestDraftMessage = message;
        IsDraftingPullRequest = true;
        PullRequestHint = CommitSentences.DraftingPullRequest;
        _ = DraftPullRequestAsync(pullRequests, message, ++_pullRequestDraftRound);
    }

    private async Task DraftPullRequestAsync(IPullRequestService pullRequests, string? message, int round)
    {
        PullRequestText? drafted = null;
        try
        {
            CancellationToken stopped = _life.Token;
            drafted = await Task.Run(() => pullRequests.DraftAsync(_thread, message, stopped), stopped).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A draft that fails leaves the editor empty, to be written: "Drafting…" never stays.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            Report(failure);
        }
        finally
        {
            _ui.Post(() => ApplyPullRequestDraft(round, drafted));
        }
    }

    private void ApplyPullRequestDraft(int round, PullRequestText? drafted)
    {
        if (round != _pullRequestDraftRound || _disposed)
        {
            return;
        }

        IsDraftingPullRequest = false;
        if (drafted is not null && !_pullRequestTyped)
        {
            _settingPullRequestText = true;
            PullRequestTitle = drafted.Title;
            PullRequestBody = drafted.Body;
            _settingPullRequestText = false;
        }

        PullRequestHint = CommitSentences.PullRequestDrafted(drafted?.BodyFrom, drafted?.BodyFromLines ?? 0, drafted?.BodyFromCharacters ?? 0);
        PullRequestProblem = WantsPullRequest ? ProblemOfEditor() : string.Empty;
    }

    /// <summary>What an opening came to (on the UI thread): its line and the pull request, or its sentence (DQ-252, DQ-255).</summary>
    private void ApplyPullRequestResult(PullRequestResult result)
    {
        switch (result)
        {
            case PullRequestOpened opened:
                OpenedLine = opened.PullRequest.AlreadyOpen ? CommitSentences.AlreadyOpen(opened.PullRequest.Number) : CommitSentences.OpenedPullRequest(opened.PullRequest.Number);

                // Not counted as a change (issue #53): the read that follows an opening may begin before this post runs, and knows more
                // than the result does. Counted, the older result would win over it. Nor is it shown over a change of the same pull
                // request, which the engine sends from the opening on, so it is never the older of the two (issue #64).
                if (_changedPullRequest?.Number != opened.PullRequest.Number)
                {
                    ShowOpened(opened.PullRequest);
                }

                Announced?.Invoke(OpenedLine);
                break;
            case PullRequestRefused refused:
                Refusal = CommitRefusals.Of(refused, _state?.Push.Unavailable ?? PushUnavailable.None);
                Announced?.Invoke(RefusalLine);
                break;
            default:
                break;
        }
    }

    /// <summary>The PR switch (AC-7): turned at once, then kept for the project. Turning it on turns push on, and keeps that too.</summary>
    [RelayCommand]
    private async Task TogglePullRequestAsync()
    {
        AllowDrafts();
        if (_commits is null || PullRequests is null || !ShowsPullRequestToggle)
        {
            return;
        }

        bool wanted = !PullRequestOn;
        await TurnAsync(_commits, push: wanted && !PushOn && ShowsPushSwitch ? true : null, pullRequest: wanted).ConfigureAwait(false);
    }

    /// <summary>"Open as a draft" (AC-6): turned at once, then kept for the project.</summary>
    [RelayCommand]
    private async Task ToggleDraftAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests || !WantsPullRequest)
        {
            return;
        }

        bool wanted = !DraftOn;
        DraftOn = wanted;
        _draftTurns.Begin();
        ClearSwitchProblem();
        bool kept = !wanted;
        bool saved = await SavedAsync(Task.Run(async () => kept = await pullRequests.SetDraftSwitchAsync(_thread, wanted, CancellationToken.None).ConfigureAwait(false))).ConfigureAwait(false);
        _ui.Post(() =>
        {
            _draftTurns.End();
            if (!_draftTurns.IsUnderWay)
            {
                // Not over a turn the user made since, before this answer was shown.
                DraftOn = kept;
            }

            if (_state is { } state)
            {
                _state = state with { PullRequest = state.PullRequest with { Draft = DraftOn } };
            }

            if (!saved)
            {
                ShowSwitchProblem(CommitSentences.SwitchNotSaved);
            }
        });
    }

    /// <summary>"Remove the worktree once merged" (AC-11): for this thread only. The engine says what it holds, and the panel reads it again.</summary>
    [RelayCommand]
    private async Task ToggleRemoveWhenMergedAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests || !ShowsRemoveToggle)
        {
            return;
        }

        bool wanted = !RemoveOn;
        RemoveOn = wanted;
        _removeTurns.Begin();
        ClearSwitchProblem();
        TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool kept = !wanted;
        bool saved = await SavedAsync(Task.Run(async () => kept = await pullRequests.SetRemoveWhenMergedAsync(_thread, wanted, CancellationToken.None).ConfigureAwait(false))).ConfigureAwait(false);
        _ui.Post(() =>
        {
            _removeTurns.End();
            RemoveOn = kept;
            if (_state is { } state)
            {
                PullRequestView? opened = state.PullRequest.Opened is { } view ? view with { RemoveWhenMerged = kept } : null;
                _state = state with { PullRequest = state.PullRequest with { RemoveWhenMerged = kept, Opened = opened } };
            }

            if (!saved)
            {
                ShowSwitchProblem(CommitSentences.SwitchNotSaved);
            }

            shown.SetResult();
        });

        // The engine answers off when it could not keep the switch, whatever it holds: the read begins after the answer is shown, so what
        // it says of the switch is shown over it.
        await shown.Task.ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>"Open a pull request" (AC-7, AC-8): everything is pushed; the pull request is opened from exactly the editor's text.</summary>
    [RelayCommand]
    private async Task OpenPullRequestAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests || !CanOfferOpen || !CanSendPullRequest || IsBusy || IsPushing)
        {
            return;
        }

        PullRequestEdit edit = EditorText();
        PullRequestRefused? refused = null;
        IsBusy = true;
        ClearOutcome();
        CancellationTokenSource cancel = StartProgress(CommitSentences.OpeningPullRequest, CommitSentences.CancelOpeningName);
        try
        {
            CancellationToken token = cancel.Token;
            PullRequestResult result = await Task.Run(() => pullRequests.OpenAsync(new OpenPullRequestRequest(_thread, edit), token)).ConfigureAwait(false);
            _ui.Post(() => ApplyPullRequestResult(result));
            refused = result as PullRequestRefused;
        }
        finally
        {
            _ui.Post(() =>
            {
                IsBusy = false;
                StopPushing(cancel);
            });
        }

        await AskForTokenIfNeededAsync(refused).ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>The link (AC-14): the engine opens the address it built, through the platform's launcher. The UI starts no process.</summary>
    [RelayCommand]
    private async Task OpenLinkAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests || !HasPullRequest)
        {
            return;
        }

        LinkOpening opening = await Task.Run(() => pullRequests.OpenLinkAsync(_thread, CancellationToken.None)).ConfigureAwait(false);
        if (opening != LinkOpening.Opened)
        {
            _ui.Post(() =>
            {
                Refusal = new RefusalText(CommitSentences.LinkNotOpened);
                Announced?.Invoke(RefusalLine);
            });
        }
    }

    /// <summary>"Wait again" (AC-10): another 60 minutes of waiting for the checks.</summary>
    [RelayCommand]
    private async Task WaitAgainAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests || !CanWaitAgain)
        {
            return;
        }

        CanWaitAgain = false;
        await Task.Run(() => pullRequests.WaitForChecksAgainAsync(_thread, CancellationToken.None)).ConfigureAwait(false);
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>The saved token's Replace (AC-3): the same dialog as a paste.</summary>
    [RelayCommand]
    private Task ReplaceTokenAsync()
    {
        AllowDrafts();
        return AskForTokenAsync(CommitSentences.ReplaceTokenTitle, null);
    }

    /// <summary>The saved token's Remove (AC-3).</summary>
    [RelayCommand]
    private async Task RemoveTokenAsync()
    {
        AllowDrafts();
        if (PullRequests is not { } pullRequests)
        {
            return;
        }

        TokenSaveResult result = await Task.Run(() => pullRequests.RemoveTokenAsync(_thread, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (result == TokenSaveResult.Removed)
            {
                _tokenChanges.Changed();
                _tokenSaved = false;
                ShowsTokenLine = false;
                Announced?.Invoke(CommitSentences.TokenRemoved);
            }
            else
            {
                Refusal = new RefusalText(CommitSentences.TokenNotSaved(result));
                Announced?.Invoke(RefusalLine);
            }
        });
    }

    /// <summary>An opening refused for want of a token (AC-3): the paste is asked for, saying first when the host refused the one Saffron had.</summary>
    private Task AskForTokenIfNeededAsync(PullRequestRefused? refused) => refused is { NeedsToken: true }
        ? AskForTokenAsync(CommitSentences.TokenTitle, refused.Reason == PullRequestRefusal.TokenRefused ? CommitSentences.TokenAskedAgain : null)
        : Task.CompletedTask;

    /// <summary>
    /// The token dialog (AC-3; DQ-253): a password field, Save and Cancel. A token not kept asks again with the reason, the field empty;
    /// the token is never shown back, and is handed only to the engine.
    /// </summary>
    private async Task AskForTokenAsync(string title, string? problem)
    {
        if (PullRequests is not { } pullRequests)
        {
            return;
        }

        string? said = problem;
        while (!_disposed)
        {
            DialogAnswer answer = await _dialogs.AskFromAnyThreadAsync(_ui, TokenDialog(title, said)).ConfigureAwait(false);
            if (answer.Button != TokenSaveButton || answer.Field is not { } token)
            {
                return;
            }

            TokenSaveResult result = await Task.Run(() => pullRequests.SaveTokenAsync(_thread, token, CancellationToken.None)).ConfigureAwait(false);
            if (result == TokenSaveResult.Saved)
            {
                _ui.Post(() =>
                {
                    _tokenChanges.Changed();
                    _tokenSaved = true;
                    ShowsTokenLine = WantsPullRequest || HasPullRequest;
                    Announced?.Invoke(CommitSentences.TokenKept);
                });
                return;
            }

            said = CommitSentences.TokenNotSaved(result);
        }
    }

    private const int TokenSaveButton = 1;

    private static DialogRequest TokenDialog(string title, string? problem) => new(
        title,
        [new DialogRun(CommitSentences.TokenBody)],
        [],
        [new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(CommitSentences.SaveToken, DialogButtonKind.Filled)],
        FocusedButton: 0,
        CancelButton: 0,
        DialogWidth.Medium,
        Field: new DialogField(CommitSentences.TokenField, IsPassword: true, SubmitButton: TokenSaveButton, CommitSentences.TokenHint, problem),
        Facts: CommitSentences.TokenAllows);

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
        state.HooksWillRun && state.Hooks == HooksAnswer.Run ? [[new DialogRun(CommitWarnings.HooksRun)]] : [],
        [new DialogButton(CommitSentences.Cancel, DialogButtonKind.Ghost), new DialogButton(CommitSentences.CommitWithoutReview, DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0,
        DialogWidth.Review);

    /// <summary>The agents of a project, for the rule's list of them (DQ-218); null: only those the rule names.</summary>
    public Func<string, CancellationToken, Task<IReadOnlyList<AgentChoice>>>? Agents { get; init; }

    /// <summary>The rule section's Change: the rule in rows (DQ-218).</summary>
    [RelayCommand]
    private async Task EditRuleAsync()
    {
        AllowDrafts();
        if (BringRowsOpen() || Rules is not { } rules || _state?.ProjectId is not { } project)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => rules.ReadAsync(project, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            if (BringRowsOpen())
            {
                return;
            }

            RuleProblem = string.Empty;
            RuleEditor = new ReviewRuleEditor(
                rules, _ui, view.Reviewers, stop => Agents?.Invoke(project, stop) ?? Task.FromResult<IReadOnlyList<AgentChoice>>([]),
                reviewers => SaveRuleAsync(rules, project, reviewers), CancelRule, AllowDrafts);
        });
    }

    /// <summary>The rows are open already: they may hold what the user has not saved, so they stay and come into view.</summary>
    private bool BringRowsOpen()
    {
        if (IsEditingRule)
        {
            OnPropertyChanged(nameof(RuleEditor));
        }

        return IsEditingRule;
    }

    private void CancelRule()
    {
        AllowDrafts();
        RuleEditor = null;
        RuleProblem = string.Empty;
    }

    /// <summary>Sets the rule from the rows; a refusal leaves them open with the engine's reason.</summary>
    private async Task SaveRuleAsync(IReviewRules rules, string project, IReadOnlyList<ReviewRequirement> reviewers)
    {
        AllowDrafts();
        ReviewRuleView view = await Task.Run(() => rules.SetAsync(project, reviewers, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRuleAnswer(view));
        if (view.Problem is null)
        {
            await RefreshAsync().ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private Task AcceptSuggestionAsync()
    {
        AllowDrafts();
        return AnswerSuggestionAsync(accept: true);
    }

    [RelayCommand]
    private Task RefuseSuggestionAsync()
    {
        AllowDrafts();
        return AnswerSuggestionAsync(accept: false);
    }

    private async Task AnswerSuggestionAsync(bool accept)
    {
        if (Rules is null || _state?.ProjectId is not { } project || _suggestionId is not { } id)
        {
            return;
        }

        ReviewRuleView view = await Task.Run(() => accept
            ? Rules.AcceptSuggestionAsync(project, id, CancellationToken.None)
            : Rules.RefuseSuggestionAsync(project, id, CancellationToken.None)).ConfigureAwait(false);
        _ui.Post(() => ApplyRuleAnswer(view, keepsRows: true));
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the report into the folder named (AC-13); the file is new, and the panel then shows it as a change to commit. One save
    /// at a time: a second click while one is under way does nothing (reviewer, minor).
    /// </summary>
    [RelayCommand]
    private async Task SaveReportAsync()
    {
        AllowDrafts();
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
