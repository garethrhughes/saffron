using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>The composer's two forms (docs/design/WsNew.dc.html and Main.dc.html).</summary>
public enum ComposerForm
{
    /// <summary>Starts a thread: a tall input with the return key cap beside Start thread.</summary>
    NewThread,

    /// <summary>Replies in a thread: one line that grows, no key cap.</summary>
    Reply,
}

/// <summary>
/// The composer: the text, the chips (static when they offer one choice, DQ-20), why it cannot send (the first-run
/// card, DQ-15), the send button's wait (DQ-54), and the keys. It makes no service call itself: the owner supplies what submitting does.
/// </summary>
public sealed partial class ComposerViewModel : ObservableObject
{
    public static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    public static readonly KeyChord PrimaryEnter = new(KeyModifiers.Primary, KeyNames.Enter);

    private readonly ProviderDirectory _providers;
    private readonly Func<string, Task> _submit;

    public ComposerViewModel(ComposerForm form, ProviderDirectory providers, Func<string, Task> submit, Action openProviders)
    {
        Form = form;
        _providers = providers;
        _submit = submit;
        _attachments.CollectionChanged += OnAttachmentsChanged;
        OpenProvidersCommand = new RelayCommand(openProviders);
        _providers.Changed += OnProvidersChanged;
    }

    public ComposerForm Form { get; }

    public bool IsNewThreadForm => Form == ComposerForm.NewThread;

    /// <summary>The input's accessible name, as the frames label it.</summary>
    public string InputLabel => IsNewThreadForm ? "Task" : "Message this thread";

    /// <summary>
    /// The designer's placeholders for a single-agent thread (DELTA-2026-12-01-design-answers.md, slice 1); a workflow
    /// thread will keep the frames' longer text. While a request waits for the user, WsApproval's (feature 0003, section 6.2).
    /// </summary>
    public string Placeholder => IsNewThreadForm ? "What should the agent do?"
        : IsAnswerFirst ? RunSentences.AnswerTheCardFirst
        : IsGateNote ? RunSentences.GateNotePlaceholder
        : RoundNoteFor is string round ? RunSentences.RoundNotePlaceholder(round)
        : IsAwaitingApproval ? RunSentences.ApprovalNotePlaceholder
        : IsRetryNote ? RunSentences.RetryNotePlaceholder
        : "Reply to the agent";

    /// <summary>
    /// True while a call waits for the user: the engine refuses a message, and submitting the text is a Deny with it
    /// as the note (feature 0003, section 6.2). The owner decides what submitting does.
    /// </summary>
    public bool IsAwaitingApproval => Block == SendBlock.AwaitingApproval;

    /// <summary>
    /// True while a failure card offers Retry: the text is a note for when the run resumes, and submitting it
    /// is a Retry (feature 0002, section 5.2). The owner decides what submitting does; this only changes the words.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder))]
    public partial bool IsRetryNote { get; set; }

    /// <summary>A gate waits and takes Request changes: sending is that answer with the text as its feedback (feature 0016, section 5).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool IsGateNote { get; set; }

    /// <summary>
    /// A rounds card waits (issue #36): the label of its button for another round, which sending is, with the text as its note.
    /// Null for none.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(BlockSentence), nameof(HasBlockSentence))]
    public partial string? RoundNoteFor { get; set; }

    /// <summary>
    /// A gate that takes no Request changes waits (review of stream B, M4): nothing the composer sends
    /// would answer it, so it cannot send until the card is answered (DQ-176).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(CanSubmit), nameof(BlockSentence), nameof(HasBlockSentence))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool IsAnswerFirst { get; set; }

    /// <summary>True while a usage limit has not reset: the note cannot be sent yet, as Retry cannot be pressed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool IsHeld { get; set; }

    /// <summary>The send button's accessible name, as the frames label it; while it spins, what it waits for (DQ-54).</summary>
    public string SubmitLabel => ProgressName ?? (IsNewThreadForm ? "Start thread" : "Send");

    /// <summary>
    /// What the send button waits for while it spins ("Making a worktree", DQ-54); null when it does not. Set by the
    /// owner, which knows what its submit does.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SubmitLabel), nameof(ShowsSpinner), nameof(IsInputLocked), nameof(CanSubmit), nameof(ShowsSendIcon))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string? ProgressName { get; private set; }

    /// <summary>A 14 px spinner in place of the send arrow (DQ-54).</summary>
    public bool ShowsSpinner => ProgressName is not null;

    public bool ShowsSendIcon => !ShowsSpinner;

    /// <summary>The text stays, read-only at 50 %, while the owner's submit is under way (DQ-54).</summary>
    public bool IsInputLocked => ShowsSpinner;

    /// <summary>Shows <paramref name="name"/>'s wait on the send button and locks the text; null ends it.</summary>
    public void ShowProgress(string? name) => ProgressName = name;

    /// <summary>
    /// DQ-15 (FirstRun.dc.html): the new-thread form with no credential shows a card above a disabled composer, in
    /// place of the line above it.
    /// </summary>
    public bool ShowsFirstRunCard => IsNewThreadForm && Block == SendBlock.CredentialMissing;

    /// <summary>False under the first-run card: the composer is drawn at 50 % and takes no input.</summary>
    public bool IsComposerEnabled => !ShowsFirstRunCard;

    public string FirstRunTitle => RunSentences.FirstRunTitle(_providers.Words);

    public string FirstRunSentence => RunSentences.FirstRunSentence(_providers.Words);

    public string OpenProvidersText { get; } = RunSentences.OpenProviders;

    /// <summary>
    /// The key cap beside Start thread: the return icon alone, as Enter sends on every platform
    /// (DELTA-2026-12-01-design-answers.md, item 3). The reply form draws none.
    /// </summary>
    public bool ShowsKeyCap => IsNewThreadForm;

    public IRelayCommand OpenProvidersCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(IsPlaceholderVisible), nameof(BlockSentence), nameof(HasBlockSentence))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial string Text { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ComposerChipView> Chips { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyPropertyChangedFor(nameof(BlockSentence))]
    [NotifyPropertyChangedFor(nameof(HasBlockSentence))]
    [NotifyPropertyChangedFor(nameof(OffersProviders), nameof(OffersRunAgain))]
    [NotifyPropertyChangedFor(nameof(IsAwaitingApproval))]
    [NotifyPropertyChangedFor(nameof(Placeholder))]
    [NotifyPropertyChangedFor(nameof(IsProjectMissing), nameof(ShowsInput), nameof(OffersDeleteThread))]
    [NotifyPropertyChangedFor(nameof(ShowsFirstRunCard), nameof(IsComposerEnabled))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial SendBlock Block { get; set; }

    /// <summary>The project's folder is missing: the sentence and Remove project take the composer's place (DQ-51).</summary>
    public bool IsProjectMissing => Block == SendBlock.ProjectMissing;

    /// <summary>The input, the chips and the send tile: everywhere but in place of a missing project's composer.</summary>
    public bool ShowsInput => !IsProjectMissing;

    /// <summary>Where the project's folder was, with the home folder as <c>~</c>; set by the form or the thread.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectMissingLead), nameof(ProjectMissingPath), nameof(ProjectMissingTail))]
    public partial string ProjectPath { get; set; } = string.Empty;

    /// <summary>The missing project's sentence, in three runs so the path is drawn in Geist Mono (Projects, DQ-51).</summary>
    public string ProjectMissingLead => PlaceSentences.ProjectMissingRuns(ProjectPath, inThread: !IsNewThreadForm).Lead;

    public string ProjectMissingPath => PlaceSentences.ProjectMissingRuns(ProjectPath, inThread: !IsNewThreadForm).Path;

    public string ProjectMissingTail => PlaceSentences.ProjectMissingRuns(ProjectPath, inThread: !IsNewThreadForm).Tail;

    /// <summary>Remove project, where the project can be removed (it has no threads, O-8); null where it never can.</summary>
    public IRelayCommand? RemoveProjectCommand { get; set; }

    [ObservableProperty]
    public partial bool OffersRemoveProject { get; set; }

    public string RemoveProjectText { get; } = PlaceSentences.RemoveProject;

    /// <summary>
    /// A thread's Delete this thread…, in place of the composer when its project's folder is missing (delta 2026-12-07,
    /// Projects): a project can't be removed while it has threads. Null in the new-thread form.
    /// </summary>
    public IRelayCommand? DeleteThreadCommand { get; init; }

    public bool OffersDeleteThread => IsProjectMissing && !IsNewThreadForm && DeleteThreadCommand is not null;

    public string DeleteThreadText { get; } = PlaceSentences.DeleteThisThread;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool IsSubmitting { get; private set; }

    public bool IsPlaceholderVisible => Text.Length == 0;

    public bool CanSubmit => Block is (SendBlock.None or SendBlock.AwaitingApproval or SendBlock.NotSaved) && !IsSubmitting && !IsHeld && !IsAnswerFirst && !IsInputLocked
        && (!string.IsNullOrWhiteSpace(Text) || (HasAttachments && TakesAttachments));

    private ObservableCollection<MessageAttachment> _attachments = [];

    /// <summary>The terminal lines that go with the message (feature 0044, AC-14), as chips above the text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttachments), nameof(CanSubmit), nameof(ShellNote), nameof(HasShellNote))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial IReadOnlyList<Terminal.AttachmentChip> Attachments { get; private set; } = [];

    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>Feature 0045, AC-18a: under the chips while one has lines of the user's shell, where they go. Empty otherwise.</summary>
    public string ShellNote => HasShellNote ? Terminal.ShellSentences.GoesTo(_providers.Words.Provider) : string.Empty;

    public bool HasShellNote => Attachments.Any(chip => chip.IsFromShell);

    /// <summary>Opens the text of a shell's lines; null: the chip is only read.</summary>
    public Action<MessageAttachment>? OpenAttachment { get; init; }

    /// <summary>Why the last lines weren't attached (AC-14); empty once anything about the attachments changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAttachmentProblem))]
    public partial string AttachmentProblem { get; private set; } = string.Empty;

    public bool HasAttachmentProblem => AttachmentProblem.Length > 0;

    /// <summary>
    /// AC-15: a Deny's note and Request changes are words alone, and a Retry of a workflow's own step reaches no agent, so attachments wait while one
    /// of them is what an answer does.
    /// </summary>
    private bool TakesAttachments => !IsAwaitingApproval && !IsGateNote && !RetriesOwnStep && Block is not (SendBlock.RetryOwnStep or SendBlock.RunOwnStepAgain);

    /// <summary>
    /// A Retry runs a step of Saffron's own again (<see cref="ComposerState.RetriesOwnStep"/>), and takes no lines, also while <see cref="Block"/> says something else, such as
    /// that the project's folder is gone. The engine's to say: the step a workflow is at is also the one its rounds ran out at, where the lines go to an agent.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    public partial bool RetriesOwnStep { get; private set; }

    /// <summary>What goes with the message now: none while they wait.</summary>
    public IReadOnlyList<MessageAttachment> AttachmentsToSend => TakesAttachments ? [.. _attachments] : [];

    /// <summary>Holds a pointer press on a chip's × back for a moment after the chips moved. Set by the thread.</summary>
    public CardPointerGuard? AttachmentsGuard { get; init; }

    /// <summary>The thread's attachments, kept with its draft while Saffron runs (AC-15): this list is changed as they are.</summary>
    public void HoldAttachments(ObservableCollection<MessageAttachment> held)
    {
        ArgumentNullException.ThrowIfNull(held);
        _attachments.CollectionChanged -= OnAttachmentsChanged;
        _attachments = held;
        _attachments.CollectionChanged += OnAttachmentsChanged;
        AttachmentsGuard?.Arm(0);
        ShowAttachments();
    }

    /// <summary>Attaches <paramref name="attachment"/>, or says why it can't be: nothing is ever cut to fit.</summary>
    public bool Attach(MessageAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        AttachmentRefusal refusal = MessageAttachments.Check([.. _attachments, attachment]);
        if (refusal != AttachmentRefusal.None)
        {
            AttachmentProblem = Terminal.TerminalSentences.Refusal(refusal)!;
            return false;
        }

        _attachments.Add(attachment);
        return true;
    }

    /// <summary>They were sent, or the user took one off: exactly these go; one attached meanwhile stays.</summary>
    public void RemoveAttachments(IReadOnlyList<MessageAttachment> sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        for (int index = _attachments.Count - 1; index >= 0; index--)
        {
            if (sent.Any(gone => ReferenceEquals(gone, _attachments[index])))
            {
                _attachments.RemoveAt(index);
            }
        }
    }

    /// <summary>The engine couldn't take what was sent, so nothing went: the text and the chips stay, and the line above them says so.</summary>
    public void ShowNotSent() => AttachmentProblem = Terminal.TerminalSentences.NotSent;

    // The list can change under this composer: a message sent before the user left the thread is taken once they are back.
    private void OnAttachmentsChanged(object? sender, NotifyCollectionChangedEventArgs args) => ShowAttachments();

    private void ShowAttachments()
    {
        AttachmentProblem = string.Empty;
        AttachmentsGuard?.Restart();
        Attachments = [.. _attachments.Select(attachment => new Terminal.AttachmentChip(attachment, new RelayCommand(() => RemoveAttachments([attachment])), OpenAttachment))];
    }

    /// <summary>The one line above a blocked composer, or empty. A missing project's sentence (DQ-51) and the first-run card (DQ-15) say it instead.</summary>
    /// <remarks>
    /// Re-review of stream B, Minor 4: while a card waits that a message cannot answer, a typed draft hides the placeholder
    /// that says so, so the line says it instead (empty without a draft, where the placeholder shows). Issue #36: so does a note
    /// typed at a rounds card, whose placeholder says which answer it goes with.
    /// </remarks>
    public string BlockSentence => IsProjectMissing || ShowsFirstRunCard ? string.Empty
        : IsAnswerFirst ? (string.IsNullOrWhiteSpace(Text) ? string.Empty : RunSentences.AnswerTheCardFirst)
        : RoundNoteFor is string round && !string.IsNullOrWhiteSpace(Text) ? RunSentences.RoundNoteTyped(round)
        : Block == SendBlock.Queued ? RunSentences.ForQueuedThread(QueueBlock, _providers.Words)
        : RunSentences.ForBlock(Block, _providers.Words) ?? string.Empty;

    public bool HasBlockSentence => BlockSentence.Length > 0;

    /// <summary>Resume queue (feature 0037, AC-18): lets every thread that was queued when Saffron last closed go; null in the new-thread form.</summary>
    public IAsyncRelayCommand? ResumeQueueCommand { get; init; }

    public string ResumeQueueText { get; } = RunSentences.ResumeQueue;

    /// <summary>For a queued thread: what holds the queue besides a free slot (feature 0037, AC-13).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BlockSentence), nameof(HasBlockSentence), nameof(OffersProviders), nameof(OffersResumeQueue))]
    public partial SendBlock QueueBlock { get; private set; }

    /// <summary>The thread is paused until the queue is resumed (AC-18; DQ-269).</summary>
    public bool OffersResumeQueue => IsQueued && QueueBlock == SendBlock.PausedSinceReopened && ResumeQueueCommand is not null;

    partial void OnQueueBlockChanged(SendBlock oldValue, SendBlock newValue)
    {
        if (oldValue == SendBlock.PausedSinceReopened || newValue == SendBlock.PausedSinceReopened)
        {
            // Resume queue came or went, and Start now beside it moved: neither takes the second click of a double click.
            StartNowGuard?.Restart();
        }
    }

    public bool OffersProviders => RunSentences.BlockLeadsToProviders(Block == SendBlock.Queued ? QueueBlock : Block);

    /// <summary>Run it again, on the line above a composer at a stopped run or report step (DQ-183): a Retry of that step. Set by the thread.</summary>
    public IAsyncRelayCommand? RunAgainCommand { get; init; }

    /// <summary>The line carries Run it again (owner, 2026-12-08): the workflow stopped at a step Saffron runs itself, which takes no message.</summary>
    public bool OffersRunAgain => Block == SendBlock.RunOwnStepAgain && RunAgainCommand is not null;

    public string RunAgainText { get; } = RunSentences.RunItAgain;

    /// <summary>Start now, on the same line of a queued thread (feature 0037, AC-13; DQ-264). Set by the thread.</summary>
    public IAsyncRelayCommand? StartNowCommand { get; init; }

    /// <summary>The thread waits in the queue. Its line keeps Start now whatever the block, so a refused one can be pressed again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersStartNow), nameof(OffersResumeQueue))]
    public partial bool IsQueued { get; set; }

    public bool OffersStartNow => IsQueued && StartNowCommand is not null;

    /// <summary>Holds pointer presses back for a moment from when Start now appears. Set by the thread.</summary>
    public CardPointerGuard? StartNowGuard { get; init; }

    /// <summary>
    /// Asked before a pointer press on Start now: the second click of a double click on the thread's row, or on whatever was under the
    /// pointer before, does not start it. A key is never held back.
    /// </summary>
    public bool AcceptsStartNowPress() => StartNowGuard?.AcceptsPointerPress() != false;

    partial void OnIsQueuedChanged(bool value)
    {
        if (value)
        {
            StartNowGuard?.Arm(0);
            StartNowGuard?.Restart();
        }
    }

    public string StartNowText { get; } = RunSentences.StartNow;

    private IReadOnlyList<ComposerChip> _chips = [];

    /// <summary>The form's own say over a chip as drawn: the new thread's chosen agent, its model and its menu (feature 0007, section 5).</summary>
    public Func<ComposerChipView, ComposerChipView>? ChipShaper { get; set; }

    public void Apply(ComposerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Block = state.Block;
        QueueBlock = state.QueueBlock;
        RetriesOwnStep = state.RetriesOwnStep;
        _chips = state.Chips;
        Allowances = state.Allowances;
        AllowancesNotSaved = state.AllowancesNotSaved;
        ConnectionAllowances = state.ConnectionAllowances;
        ConnectionAllowancesNotSaved = state.ConnectionAllowancesNotSaved;
        ApplyAnswers(state.Checker);
    }

    /// <summary>The switch as it is now, with the chip and the list that show it.</summary>
    internal void ApplyAnswers(CheckerSwitch? state)
    {
        _answers?.Apply(state);
        if (!HasPermissionList)
        {
            CloseAllowanceList();
        }
        else if (IsAllowanceListOpen)
        {
            ShowAllowanceList();
        }

        RefreshChips();
    }

    /// <summary>Draws the chips again from the engine's last state, through <see cref="ChipShaper"/>.</summary>
    public void RefreshChips() =>
        Chips = [.. _chips.Select(ComposerChipView.Of).Select(WithAllowances).Select(chip => ChipShaper?.Invoke(chip) ?? chip)];

    /// <summary>Feature 0031, AC-6: the thread allowances the thread holds; empty for none.</summary>
    public IReadOnlyList<ThreadAllowance> Allowances { get; private set; } = [];

    /// <summary>Feature 0031, round 2 (infosec L-6): allowances withdrawn whose withdrawal was not saved; empty for none.</summary>
    public IReadOnlyList<ThreadAllowance> AllowancesNotSaved { get; private set; } = [];

    /// <summary>Feature 0039, AC-8: the connections' tools allowed in the thread; empty for none.</summary>
    public IReadOnlyList<ConnectionAllowance> ConnectionAllowances { get; private set; } = [];

    /// <summary>As <see cref="AllowancesNotSaved"/>, for a connection's tool.</summary>
    public IReadOnlyList<ConnectionAllowance> ConnectionAllowancesNotSaved { get; private set; } = [];

    private bool HoldsAllowance => Allowances.Count > 0 || ConnectionAllowances.Count > 0;

    private bool HasAllowanceList => HoldsAllowance || AllowancesNotSaved.Count > 0 || ConnectionAllowancesNotSaved.Count > 0;

    private bool HasPermissionList => HasAllowanceList || _answers?.State is not null;

    private CheckerSwitchViewModel? _answers;

    /// <summary>Feature 0046: the switch in the permission chip's list. Set by the owner; it shows wherever the engine offers it.</summary>
    public CheckerSwitchViewModel? Answers
    {
        get => _answers;
        init
        {
            _answers = value;
            if (value is not null)
            {
                value.ProblemShown += OpenPermissionList;
                value.SavingEnded += () =>
                {
                    if (IsAllowanceListOpen)
                    {
                        ShowAllowanceList();
                    }
                };
            }
        }
    }

    /// <summary>Feature 0031, AC-6: the thread's allowances in one line, for the list's accessible name and its tooltip.</summary>
    public string AllowanceSummary => RunSentences.AllowanceSummary(Allowances, ConnectionAllowances);

    /// <summary>
    /// Feature 0031, AC-6 (placement PLACEHOLDER, a designer question): the permission chip's list while the thread holds an
    /// allowance: "Allowed for this thread", then each allowance with Remove.
    /// </summary>
    public Saffron.UI.Controls.PopoverList AllowanceList { get; } = new();

    [ObservableProperty]
    public partial bool IsAllowanceListOpen { get; private set; }

    /// <summary>What Remove does: the thread withdraws the allowance through the engine. Set by the thread.</summary>
    public Func<ThreadAllowance, Task>? WithdrawAllowance { get; set; }

    /// <summary>As <see cref="WithdrawAllowance"/>, for a connection's tool (feature 0039, AC-8).</summary>
    public Func<ConnectionAllowance, Task>? WithdrawConnectionAllowance { get; set; }

    /// <summary>The permission chip, while the thread holds an allowance, is a button that opens its list (feature 0031, AC-6).</summary>
    /// <remarks>So it is wherever a model can be asked to answer, and while one does, the chip says so (feature 0046, AC-2).</remarks>
    private ComposerChipView WithAllowances(ComposerChipView chip) =>
        chip.Id == ComposerChipIds.Permissions && HasPermissionList
            ? chip with { HasMenu = true, Command = ToggleAllowanceListCommand, Label = _answers?.ChipLabel ?? chip.Label, Tooltip = PermissionTooltip() }
            : chip;

    private string PermissionTooltip()
    {
        string allowances = HoldsAllowance ? AllowanceSummary : HasAllowanceList ? RunSentences.RemovalNotSaved : string.Empty;
        return string.Join('\n', new[] { _answers?.Tooltip ?? string.Empty, allowances }.Where(line => line.Length > 0));
    }

    [RelayCommand]
    private void ToggleAllowanceList()
    {
        if (IsAllowanceListOpen || !HasPermissionList)
        {
            CloseAllowanceList();
            return;
        }

        OpenPermissionList();
    }

    private void OpenPermissionList()
    {
        if (HasPermissionList && MayOpenPermissionList?.Invoke() != false)
        {
            ShowAllowanceList();
            IsAllowanceListOpen = true;
            _listEscape ??= RegisterEscape?.Invoke(() =>
            {
                if (!IsAllowanceListOpen)
                {
                    return false;
                }

                CloseAllowanceList();
                return true;
            });
        }
    }

    private IDisposable? _listEscape;

    /// <summary>Has Escape for as long as the list is open. Set by the owner, which has the keyboard.</summary>
    public Func<Func<bool>, IDisposable>? RegisterEscape { get; init; }

    /// <summary>Whether the list may open now; null for always. The new-thread form says no once the thread is starting.</summary>
    public Func<bool>? MayOpenPermissionList { get; init; }

    [RelayCommand]
    private void CloseAllowanceList()
    {
        IsAllowanceListOpen = false;
        AllowanceList.Clear();
        _answers?.Closed();
        _listEscape?.Dispose();
        _listEscape = null;
    }

    private void ShowAllowanceList()
    {
        List<Saffron.UI.Controls.PopoverItem> items = [.. _answers?.Items(CloseAllowanceList, () => OpenProvidersCommand.Execute(null)) ?? []];
        bool answers = items.Count > 0;
        if (answers && HasAllowanceList)
        {
            items.Add(Saffron.UI.Controls.PopoverItem.Separator());
        }

        if (HoldsAllowance)
        {
            items.Add(Saffron.UI.Controls.PopoverItem.Section(RunSentences.AllowedForThisThread));
            items.AddRange(Allowances.Select(allowance => Saffron.UI.Controls.PopoverItem.Option(
                RunSentences.AllowanceName(allowance), new AsyncRelayCommand(() => RemoveAsync(allowance)), trailing: RunSentences.RemoveAllowance)));
            items.AddRange(ConnectionAllowances.Select(allowance => ToolOption(allowance, RunSentences.RemoveAllowance)));
        }

        if (AllowancesNotSaved.Count > 0 || ConnectionAllowancesNotSaved.Count > 0)
        {
            // Round 2 (infosec L-6): withdrawn, but the store did not take it; it would come back after a restart.
            items.Add(Saffron.UI.Controls.PopoverItem.Section(RunSentences.RemovalNotSaved));
            items.AddRange(AllowancesNotSaved.Select(allowance => Saffron.UI.Controls.PopoverItem.Option(
                RunSentences.AllowanceName(allowance), new AsyncRelayCommand(() => RemoveAsync(allowance)), trailing: RunSentences.TryRemovalAgain)));
            items.AddRange(ConnectionAllowancesNotSaved.Select(allowance => ToolOption(allowance, RunSentences.TryRemovalAgain)));
        }

        AllowanceList.Show(ChipWords.AskBeforeCommands, items, width: answers ? Saffron.UI.Design.Metrics.Popover.AgentListWidth : null);
    }

    private Saffron.UI.Controls.PopoverItem ToolOption(ConnectionAllowance allowance, string trailing) => Saffron.UI.Controls.PopoverItem.Option(
        allowance.Shown,
        new AsyncRelayCommand(() =>
        {
            CloseAllowanceList();
            return WithdrawConnectionAllowance?.Invoke(allowance) ?? Task.CompletedTask;
        }),
        trailing: trailing);

    private Task RemoveAsync(ThreadAllowance allowance)
    {
        CloseAllowanceList();
        return WithdrawAllowance?.Invoke(allowance) ?? Task.CompletedTask;
    }

    /// <summary>Whether the key handled now is one held down. Set by the form's owner.</summary>
    public Func<bool>? IsKeyRepeat { get; init; }

    /// <summary>
    /// A key pressed in the input. Returns true when the composer used it, so the input must not also type it.
    /// In both forms Enter sends and the primary modifier with Enter sends too, so either habit works; Shift+Enter
    /// is left to the input, which inserts a line (DELTA-2026-12-01-design-answers.md, item 3 and DQ-21).
    /// </summary>
    public bool HandleKey(KeyChord chord)
    {
        bool submits = chord == Enter || chord == PrimaryEnter;
        if (!submits)
        {
            return false;
        }

        // A key held on the button that brought the keyboard here must not send what it only attached (feature 0044, infosec M-2).
        if (IsKeyRepeat?.Invoke() != true)
        {
            _ = SubmitAsync();
        }

        return true;
    }

    /// <summary>Hands the text to the owner, off the UI thread. Does nothing while the composer cannot send.</summary>
    [RelayCommand(CanExecute = nameof(CanSubmit))]
    public async Task SubmitAsync()
    {
        if (!CanSubmit)
        {
            return;
        }

        string text = Text;
        IsSubmitting = true;
        try
        {
            await _submit(text).ConfigureAwait(true);
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    public void Detach()
    {
        CloseAllowanceList();
        _providers.Changed -= OnProvidersChanged;
        _attachments.CollectionChanged -= OnAttachmentsChanged;
    }

    private void OnProvidersChanged()
    {
        OnPropertyChanged(nameof(BlockSentence));
        OnPropertyChanged(nameof(HasBlockSentence));
        OnPropertyChanged(nameof(FirstRunTitle));
        OnPropertyChanged(nameof(FirstRunSentence));
        OnPropertyChanged(nameof(ShellNote));
    }
}
