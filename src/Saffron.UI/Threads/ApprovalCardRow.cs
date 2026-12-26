using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// The approval card (WsApproval lines 94 to 103; feature 0003, section 6.2): the last row of the transcript while a
/// call waits for the user. Not an item, like the failure card (D-18): it has no sequence number of its own and always
/// sorts last. It takes one answer: once a button is pressed, or Send denies from the composer, every button is
/// disabled until the engine moves the card to the next request or removes it.
/// </summary>
public sealed partial class ApprovalCardRow : TranscriptRow
{
    private readonly Func<ApprovalCardRow, ApprovalAnswer, Task> _answer;
    private CardPointerGuard _guard;

    /// <param name="answer">What a button does: the thread reads the composer for a Deny's note and calls the engine.</param>
    /// <param name="time">The clock the pointer guard reads (round 2, infosec L-1); the system's when none is given.</param>
    /// <param name="presses">When the press now handled was made, and when the card was painted, for the same guard.</param>
    public ApprovalCardRow(ApprovalCard card, Func<ApprovalCardRow, ApprovalAnswer, Task> answer, IPressTiming presses, TimeProvider? time = null)
        : base(long.MaxValue)
    {
        _guard = new CardPointerGuard(time ?? TimeProvider.System, presses);
        Card = card;
        Title = card.Connection is not null ? RunSentences.ConnectionApprovalTitle : card.Workflow is string workflow ? RunSentences.WorkflowApprovalTitle(workflow) : RunSentences.ApprovalTitle;
        _answer = answer;
        AllowOnceCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowOnce), () => IsPending);
        AlwaysAllowCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AlwaysAllow), () => IsPending && (OffersAlwaysAllow || OffersAcceptTool));
        DenyCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.Deny), () => IsPending);
        AllowWithNetworkCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowWithNetwork), () => IsPending && OffersNetwork);
        AllowForThreadCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowForThread), () => IsPending && (OffersAllowance || OffersToolInThread));
        IsPending = true;
        Presses = presses;
        Time = time ?? TimeProvider.System;
    }

    /// <summary>What the user has had in view of the card (infosec M-4 over feature 0044): the thread's own for the request, so that it outlives this row.</summary>
    public CardSight Sight { get; init; } = new();

    /// <summary>What <see cref="Sight"/> is of: everything the card asks about that isn't Saffron's own.</summary>
    internal static string ContentOf(ApprovalCard card) => string.Join(
        '\0', card.Input, card.Reason, card.StartFolder, card.Offer, card.Allowance, card.Source, card.Connection?.Connection, card.Connection?.Tool, card.Connection?.Description, card.Connection?.Takes);

    /// <summary>Said while a part of it was never in view.</summary>
    public string OutOfView => Card.Connection is null && Card.Kind == ToolKind.Command ? RunSentences.CommandOutOfView : RunSentences.CallOutOfView;

    internal IPressTiming Presses { get; }

    internal TimeProvider Time { get; }

    /// <summary>The view changed its height by itself; the thread has it measured again.</summary>
    internal Action? HeightChanged { get; set; }

    public ApprovalCard Card { get; }

    public string Title { get; }

    /// <summary>The card is a group named by its title (section 6.3).</summary>
    public string AccessibleName => Card.Connection is ConnectionAsk ask ? $"{Title}: {ask.Connection}, {ask.Tool}" : Title;

    /// <summary>Feature 0039, AC-7: for a connection's tool, the connection and the tool, a line each; empty for any other call.</summary>
    public string ConnectionNames => Card.Connection is ConnectionAsk ask ? RunSentences.ConnectionNames(ask) : string.Empty;

    /// <summary>The command exactly as it will run; Core has already escaped control and bidirectional characters.</summary>
    public string Command => Card.Input;

    public string CommandName => Card.Connection is null ? RunSentences.CommandName(Card.Input) : RunSentences.InputName(Card.Input.Length);

    /// <summary>
    /// The agent's own words, as Core cleaned them, or empty when it gave none (DQ-36: the rule has a line of its own). On a
    /// network card they are marked as the agent's ("The agent says: …"), apart from Saffron's <see cref="Lead"/> (feature
    /// 0024, infosec M-1; PLACEHOLDER, DQ-232).
    /// </summary>
    public string Body => string.IsNullOrWhiteSpace(Card.Reason) ? string.Empty
        : OffersNetwork ? RunSentences.AgentSays + Card.Reason.Trim()
        : Card.Reason.Trim();

    public bool HasBody => Body.Length > 0;

    /// <summary>Saffron's own sentence that leads a network card, in a label of its own (feature 0024, AC-3, infosec M-1); empty on any other.</summary>
    public string Lead => OffersNetwork ? RunSentences.NetworkAsk : string.Empty;

    public bool HasLead => Lead.Length > 0;

    /// <summary>For a workflow's run step: where its command came from, on its own line (infosec L-1; PLACEHOLDER, DQ-187). Empty otherwise.</summary>
    public string SourceSentence => Card.Source is RunCommandSource source ? RunSentences.RunSource(source) : string.Empty;

    public bool HasSource => Card.Source is not null;

    /// <summary>Which rule caught the call, on its own 12px line with the shield (DQ-36).</summary>
    public string RuleSentence => Card.RuleSentence;

    /// <summary>
    /// Always allow is drawn for an exact rule, never for a command no rule can safely cover (section 4.3); and, named "Allow
    /// for this thread", for a project's named command (feature 0023, AC-11).
    /// </summary>
    public bool OffersAlwaysAllow => Card.Offer is ApprovalOfferKind.Exact or ApprovalOfferKind.Prefix or ApprovalOfferKind.ForThread;

    /// <summary>
    /// Feature 0024, AC-3: a command that asks for the network: "Allow with network", "Run without network" (the Allow once
    /// answer) and "Deny", and nothing to keep.
    /// </summary>
    public bool OffersNetwork => Card.Offer == ApprovalOfferKind.Network;

    /// <summary>The answer is offered as "Allow for this thread", for a project's named command (feature 0023, AC-11).</summary>
    public bool OffersForThread => Card.Offer == ApprovalOfferKind.ForThread;

    /// <summary>The Always allow button's name, as drawn: the exact command (DQ-37/47), or for this thread (DQ-230).</summary>
    public string AlwaysAllowLabel => Card.Offer == ApprovalOfferKind.ForThread ? RunSentences.AllowForThread : RunSentences.AlwaysAllowExact;

    /// <summary>
    /// Feature 0031, AC-3: the card offers a thread allowance as "Allow for this thread": in place of Always allow for a command
    /// that is not plain, beside it for a plain one. Never on a project command's or a network card (Core offers none there).
    /// </summary>
    public bool OffersAllowance => Card.Allowance is not null;

    /// <summary>Feature 0031, round 2 (infosec L-4): the folder the command starts in, when it is not the working folder; empty otherwise.</summary>
    public string StartFolderLine => Card.StartFolder is string folder ? RunSentences.StartsIn(folder) : string.Empty;

    /// <summary>Feature 0031, AC-3: which allowance "Allow for this thread" gives, as a sentence; empty when none is offered.</summary>
    public string AllowanceSentence => Card.Allowance is ThreadAllowance allowance ? RunSentences.AllowanceGives(allowance) : string.Empty;

    /// <summary>Feature 0039, AC-8: "Allow this tool in this thread".</summary>
    public bool OffersToolInThread => Card.Connection is { OffersThread: true };

    /// <summary>Feature 0039, AC-10: "Allow from now on", for a tool on Allow that has changed.</summary>
    public bool OffersAcceptTool => Card.Connection is { OffersAccept: true };

    /// <summary>Security, M-1: how the server describes a tool that is accepted here, in its own words; null when nothing is accepted.</summary>
    public string? Description => Card.Connection?.Description;

    /// <summary>Security, M-1: what a tool that is accepted here takes now; null when that is known not to have changed.</summary>
    public string? Takes => Card.Connection?.Takes;

    public bool DescriptionIsCut => Card.Connection is { DescriptionIsCut: true };

    /// <summary>From here on a text may start above the window, so the lines by the buttons say how long it is.</summary>
    private const int LongCharacters = 2_000;

    /// <summary>The lines over the buttons: how long a long input and the server's own text are, and what each lasting answer gives. Empty when there is nothing to say.</summary>
    public string Note => Card.Connection is not ConnectionAsk ask ? AllowanceSentence : string.Join('\n', new[]
    {
        Card.Input.Length > LongCharacters ? RunSentences.LongInput(ask, Card.Input.Length, Lines(Card.Input)) : null,
        ServerTextLength(ask),
        OffersAcceptTool ? RunSentences.ToolFromNowOnGives : null,
        OffersToolInThread ? RunSentences.ToolInThreadGives : null,
    }.OfType<string>());

    /// <summary>Security, L-3: always said on a card that accepts a tool, as the start of the text can be above the window.</summary>
    private static string? ServerTextLength(ConnectionAsk ask)
    {
        string[] texts = [.. new[] { ask.Description, ask.Takes }.OfType<string>().Where(text => text.Length > 0)];
        return texts.Length == 0 ? null : RunSentences.ServerTextLength(ask, texts.Sum(text => text.Length), texts.Sum(Lines));
    }

    /// <summary>How many lines <paramref name="text"/> has, before any wraps.</summary>
    public static int Lines(string text) => text.Count(character => character == '\n') + 1;

    /// <summary>The buttons the card draws, in order.</summary>
    public IReadOnlyList<string> ButtonLabels => OffersNetwork ? [RunSentences.AllowWithNetwork, RunSentences.RunWithoutNetwork, RunSentences.Deny]
        : [RunSentences.AllowOnce, .. OffersAlwaysAllow ? [AlwaysAllowLabel] : Array.Empty<string>(), .. OffersAcceptTool ? [RunSentences.AllowToolFromNowOn] : Array.Empty<string>(),
            .. OffersToolInThread ? [RunSentences.AllowToolInThread] : Array.Empty<string>(), .. OffersAllowance ? [RunSentences.AllowForThread] : Array.Empty<string>(), RunSentences.Deny];

    /// <summary>At the right of the buttons: "1 more waiting" when requests wait behind this one, else "The agent is paused" (DQ-38).</summary>
    public string FillerText => Card.MoreWaiting > 0 ? RunSentences.MoreWaiting(Card.MoreWaiting) : RunSentences.AgentPaused;

    /// <summary>True until one answer has been sent for this request.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AllowOnceCommand), nameof(AlwaysAllowCommand), nameof(DenyCommand), nameof(AllowWithNetworkCommand), nameof(AllowForThreadCommand))]
    public partial bool IsPending { get; private set; }

    /// <summary>The answer sent, whose button shows a spinner before its label until the card goes (DQ-46); null before.</summary>
    [ObservableProperty]
    public partial ApprovalAnswer? Pressed { get; private set; }

    public IAsyncRelayCommand AllowOnceCommand { get; }

    public IAsyncRelayCommand AlwaysAllowCommand { get; }

    public IAsyncRelayCommand DenyCommand { get; }

    /// <summary>Feature 0024, AC-3: "Allow with network", on a network card only. "Run without network" is <see cref="AllowOnceCommand"/>.</summary>
    public IAsyncRelayCommand AllowWithNetworkCommand { get; }

    /// <summary>Feature 0031, AC-4: "Allow for this thread" when the card offers a thread allowance.</summary>
    public IAsyncRelayCommand AllowForThreadCommand { get; }

    /// <summary>The card's view was bound: a pointer press is ignored for a while, once per request (infosec L-1).</summary>
    public void Arm() => _guard.Arm(Card.RequestSeq);

    /// <summary>The card was brought into view, moving it under the pointer: the guard starts again (round 4, infosec R3-1).</summary>
    public void Restart() => _guard.Restart();

    /// <summary>
    /// This row replaces <paramref name="previous"/>: for the same request (its "more waiting" count changed) the card did not
    /// move, so its pointer guard carries on rather than starting again (round 3).
    /// </summary>
    public void KeepGuardOf(ApprovalCardRow previous)
    {
        if (previous.Card.RequestSeq == Card.RequestSeq)
        {
            _guard = previous._guard;
        }
    }

    /// <summary>False while the card has only just moved under the pointer.</summary>
    public bool AcceptsPointerPress() => !Sight.IsSettling && _guard.AcceptsPointerPress();

    /// <summary>False for a key that is held, and while the card has only just moved or got the keyboard: it was pressed for something else.</summary>
    public bool AcceptsKeyPress() => !Sight.IsSettling && _guard.AcceptsKeyPress();

    /// <summary>As <see cref="AcceptsPointerPress"/>, for a button that allows: nothing does before the user has had all of it in view (infosec M-4).</summary>
    public bool AllowsPointerPress() => Sight.IsWhole && AcceptsPointerPress();

    /// <summary>As <see cref="AcceptsKeyPress"/>, for a button that allows.</summary>
    public bool AllowsKeyPress() => Sight.IsWhole && AcceptsKeyPress();

    /// <summary>Takes the card's one answer. Returns false, and changes nothing, when an answer was already sent.</summary>
    public bool TryTakeAnswer(ApprovalAnswer answer)
    {
        if (!IsPending)
        {
            return false;
        }

        IsPending = false;
        Pressed = answer;
        return true;
    }

    private Task PressAsync(ApprovalAnswer answer) => TryTakeAnswer(answer) ? _answer(this, answer) : Task.CompletedTask;
}
