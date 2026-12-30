using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// The approval card (WsApproval lines 94 to 103; feature 0003, section 6.2): the last row of the transcript while a
/// call waits for the user. Not an item, like the failure card (D-18): it has no sequence number of its own and always
/// sorts last. It takes one answer: once a button is pressed, or Send denies from the composer, every button is
/// disabled until the engine moves the card to the next request or removes it.
/// </summary>
public sealed partial class ApprovalCardRow : TranscriptRow
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => CardTexts.Of(this);

    internal override bool Follows(TextRow before) => before is ApprovalCardRow card && card.Card.RequestSeq == Card.RequestSeq;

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
        Title = card.Connection is { } ask ? RunSentences.ConnectionApprovalTitle(ask) : card.Workflow is string workflow ? RunSentences.WorkflowApprovalTitle(workflow, card.Lines.Count) : RunSentences.ApprovalTitle;
        _answer = answer;
        AllowOnceCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowOnce), () => IsPending);
        AlwaysAllowCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AlwaysAllow), () => IsPending && (OffersAlwaysAllow || OffersAcceptTool));
        DenyCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.Deny), () => IsPending);
        AllowWithNetworkCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowWithNetwork), () => IsPending && OffersNetwork);
        AllowForThreadCommand = new AsyncRelayCommand(() => PressAsync(ApprovalAnswer.AllowForThread), () => IsPending && (OffersAllowance || OffersToolInThread));
        IsPending = true;
        Presses = presses;
        ToggleAllowedBeforeCommand = new RelayCommand(() => ShowsAllowedBefore = !ShowsAllowedBefore, () => Card.LinesAllowedBefore.Count > 0);
    }

    /// <summary>A check of several projects: it shows its lines by their folders, and no command of its own (feature 0051, AC-13).</summary>
    public bool HasLines => Card.Lines.Count > 0;

    /// <summary>What runs with them because it was allowed before; empty when nothing does.</summary>
    public string AllowedBeforeSentence => Card.LinesAllowedBefore.Count > 0 ? RunSentences.RunsToo(Card.LinesAllowedBefore.Count) : string.Empty;

    /// <summary>What was allowed before is shown too.</summary>
    [ObservableProperty]
    public partial bool ShowsAllowedBefore { get; private set; }

    public IRelayCommand ToggleAllowedBeforeCommand { get; }

    /// <summary>A folder as the card heads its line.</summary>
    internal static string FolderOf(CheckLine line) => line.Folder.Length == 0 ? Settings.ProjectSentences.TopFolder : line.Folder;

    /// <summary>Where a line came from, when they don't all come from one place, which <see cref="SourceSentence"/> says.</summary>
    internal string SourceOf(CheckLine line) => HasSource ? string.Empty : RunSentences.CommandSource(line.Origin);

    /// <summary>Where the user last saw the card's buttons (feature 0044, L-4): the thread's own for the request, so that it outlives this row.</summary>
    public CardSight Sight { get; init; } = new();

    /// <summary>What <see cref="Sight"/> is of: everything the card asks about that isn't Saffron's own.</summary>
    internal static string ContentOf(ApprovalCard card) => string.Join(
        '\0', card.Input, card.Reason, card.StartFolder, card.Offer, card.ReachesAbstractSockets, card.Allowance, card.Source, card.Connection?.Agent, card.Connection?.Connection, card.Connection?.Project,
        card.Connection?.Tool, card.Connection?.Description, card.Connection?.Takes,
        string.Join('\0', card.Lines.Concat(card.LinesAllowedBefore).Select(line => line.Folder + '\0' + line.Kind + '\0' + line.Line + '\0' + line.Origin)), card.Lines.Count,
        card.Checker?.Why, card.Checker?.Reason, string.Join('\0', card.Checker?.Refused.Select(refused => refused.Command + '\0' + refused.Reason) ?? []));

    internal IPressTiming Presses { get; }

    /// <summary>The view changed its height by itself; the thread has it measured again.</summary>
    internal Action? HeightChanged { get; set; }

    public ApprovalCard Card { get; }

    public string Title { get; }

    /// <summary>The card is a group named by its title (section 6.3).</summary>
    public string AccessibleName => Card.Connection is ConnectionAsk ask ? $"{Title}: {ask.Tool}" : Title;

    /// <summary>Feature 0039, AC-7: the connection's tool that is asked for, as the server names it; empty for any other call.</summary>
    public string ToolName => Card.Connection?.Tool ?? string.Empty;

    /// <summary>The whole of a project's name that the title has only the beginning of; empty otherwise (review 0003, row 27).</summary>
    public string WholeProject => Card.Connection?.Project is { Length: > ConnectionWords.LongestProjectName } project ? RunSentences.WholeProject(project) : string.Empty;

    /// <summary>
    /// A connection's call with nothing about it to read first (review 0003, answer 2): not cut off before, not changed, and its input so short that no box of it
    /// scrolls. Known from the request alone, so before the first paint. Only then is "Allow once" filled, and only then has the input no box with a heading. A command's
    /// card always is: it has the buttons and fills it had, however long the command (infosec M-2).
    /// </summary>
    public bool IsPlain => Card.Connection is null
        || ((Card.Connection is { AfterCutOff: false, Change: ConnectionAskChange.None, OffersAccept: false }) && !IsLongAt(OrdinaryWidth, Card.Input));

    /// <summary>A connection's card with something to read: each text from outside in a box of its own.</summary>
    public bool HasBoxes => Card.Connection is not null && !IsPlain;

    public MarkedText Input => new(Card.Input, Card.Connection?.InputMarks ?? []);

    /// <summary>The command exactly as it will run; Core has already escaped control and bidirectional characters.</summary>
    public string Command => Card.Input;

    public string CommandName => Card.Connection is null ? RunSentences.CommandName(Card.Input) : RunSentences.InputName(Card.Input.Length);

    /// <summary>
    /// The agent's own words, as Core cleaned them, or empty when it gave none (DQ-36: the rule has a line of its own). On a
    /// network card they are marked as the agent's ("The agent says: …"), apart from Saffron's <see cref="Lead"/> (feature
    /// 0024, infosec M-1; DQ-232).
    /// </summary>
    public string Body => string.IsNullOrWhiteSpace(Card.Reason) ? string.Empty
        : OffersNetwork ? RunSentences.AgentSays + Card.Reason.Trim()
        : Card.Reason.Trim();

    public bool HasBody => Body.Length > 0;

    /// <summary>DQ-232: what a network card says the network reaches, one thing a line; empty on any other. The last is Core's fact, never read from a sentence (feature 0047, D-S22).</summary>
    public IReadOnlyList<string> Reaches => OffersNetwork ? RunSentences.NetworkReaches(Card.ReachesAbstractSockets) : [];

    /// <summary>What stands over <see cref="Reaches"/>; empty on any other card.</summary>
    public string ReachesLead => OffersNetwork ? RunSentences.NetworkReachesLead : string.Empty;

    /// <summary>What stands under <see cref="Reaches"/>: the hidden folders stay hidden; empty on any other card.</summary>
    public string ReachesEnd => OffersNetwork ? RunSentences.HiddenFoldersStayHidden : string.Empty;

    /// <summary>Saffron's own sentence that leads a network card, in a label of its own (feature 0024, AC-3, infosec M-1); empty on any other.</summary>
    public string Lead => OffersNetwork ? RunSentences.NetworkAsk : string.Empty;

    public bool HasLead => Lead.Length > 0;

    /// <summary>For a workflow's run step: where its command came from, on its own line (infosec L-1; DQ-187). Empty otherwise.</summary>
    public string SourceSentence => Card.Source is RunCommandSource source && !HasLinesOfSeveralOrigins ? RunSentences.RunSource(source) : string.Empty;

    private bool HasLinesOfSeveralOrigins => Card.Lines.Concat(Card.LinesAllowedBefore).Select(line => line.Origin).Distinct().Count() > 1;

    public bool HasSource => SourceSentence.Length > 0;

    /// <summary>Which rule caught the call, on its own 12px line with the shield (DQ-36); empty for a connection's tool, which says why it asks in lines of its own.</summary>
    public string RuleSentence => Card.Connection is null && !OffersNetwork ? Card.RuleSentence : string.Empty;

    /// <summary>On a network card, which has no rule to name: what its line has to say, that the last commit doesn't list it, in the line under the command (DQ-513).</summary>
    public string CommitNote => OffersNetwork ? Card.RuleSentence : string.Empty;

    /// <summary>Feature 0046: why this wasn't answered for the user in a thread where a model answers; empty for any other.</summary>
    public string AnswerSentence => Card.Checker is { } note ? AnswerSentences.CardSentence(note) : string.Empty;

    /// <summary>The model's own words, marked as its: "The model says: …"; empty without any.</summary>
    public string AnswerReason => Card.Checker is { } note ? AnswerSentences.CardReason(note) : string.Empty;

    /// <summary>What was refused for the user before this, each with why, oldest first.</summary>
    public IReadOnlyList<(string Command, string Reason)> Refusals => Card.Checker is { } note ? AnswerSentences.CardRefusals(note) : [];

    /// <summary>What to read before anything of it is allowed, each with the warn mark: an earlier call that was cut off, and how the tool changed (DQ-296, DQ-305).</summary>
    public IReadOnlyList<string> Warnings => Card.Connection is not ConnectionAsk ask ? []
        : [.. new[] { ask.AfterCutOff ? RunSentences.ToolCutOff : null, RunSentences.ToolChanged(ask.Change) }.OfType<string>()];

    /// <summary>Why it asks, when no warning says so; and always that something of the project's asks, whose agent can have the name of one of the user's (row 27).</summary>
    public string Why => Card.Connection is not ConnectionAsk ask ? string.Empty
        : ask.Origin != ConnectionAskOrigin.None ? RunSentences.AsksForProject(ask.Origin)
        : Warnings.Count == 0 ? RunSentences.ToolAsks : string.Empty;

    /// <summary>
    /// How long the command or the input is, as it is drawn, over the buttons; null where all of the card is on screen at once (feature 0049, AC-13; DQ-306, DQ-310).
    /// </summary>
    public string? Length => MayNotFit ? LengthOfText : null;

    /// <summary>Not all of it may be on screen at once: the card is higher than the thread's view, or a box of it scrolls. So until the view has found out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Length))]
    internal partial bool MayNotFit { get; set; } = true;

    internal string LengthOfText => HasLines
        ? RunSentences.LongLines(Card.Lines.Count, Card.Lines.Sum(line => line.Folder.Length + line.Line.Length), Card.Lines.Sum(line => Lines(line.Line)))
        : Card.Connection is null
        ? RunSentences.LongCommand(Card.Input.Length, Lines(Card.Input))
        : RunSentences.LongInput(Card.Input.Length, Lines(Card.Input));

    /// <summary>The same of the server's text: always on a card that accepts a tool (security, L-3; row 28).</summary>
    public string? ServerLength => Card.Connection is ConnectionAsk ask ? ServerTextLength(ask) : null;

    /// <summary>
    /// Always allow is drawn for an exact rule, never for a command no rule can safely cover (section 4.3); and, named "Allow
    /// for this thread", for a project's named command (feature 0023, AC-11).
    /// </summary>
    public bool OffersAlwaysAllow => Card.Offer is ApprovalOfferKind.Exact or ApprovalOfferKind.Prefix or ApprovalOfferKind.ForThread;

    /// <summary>
    /// Feature 0024, AC-3: a command that asks for the network: "Run without network" (the Allow once answer), "Allow with
    /// network" and "Deny", and nothing to keep (DQ-232).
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
    public string StartFolderLine => Card.StartFolder is not string folder ? string.Empty : OffersNetwork ? RunSentences.In + folder.TrimEnd('/') + "/" : RunSentences.StartsIn(folder);

    /// <summary>Feature 0031, AC-3: which allowance "Allow for this thread" gives, as a sentence; empty when none is offered.</summary>
    public string AllowanceSentence => Card.Allowance is ThreadAllowance allowance ? RunSentences.AllowanceGives(allowance) : string.Empty;

    /// <summary>Feature 0039, AC-8: "Allow this tool in this thread".</summary>
    public bool OffersToolInThread => Card.Connection is { OffersThread: true };

    /// <summary>Feature 0039, AC-10: "Allow from now on", for a tool on Allow that has changed.</summary>
    public bool OffersAcceptTool => Card.Connection is { OffersAccept: true };

    /// <summary>Security, M-1: how the server describes a tool that is accepted here, in its own words; null when nothing is accepted.</summary>
    public MarkedText? Description => Card.Connection is { Description: { } text } ask ? new(text, ask.DescriptionMarks) : null;

    /// <summary>Security, M-1: what a tool that is accepted here takes now; null when that is known not to have changed.</summary>
    public MarkedText? Takes => Card.Connection is { Takes: { } text } ask ? new(text, ask.TakesMarks) : null;

    /// <summary>Puts what a box shows on the clipboard; null without one.</summary>
    internal Action<string>? CopyText { get; init; }

    public bool DescriptionIsCut => Card.Connection is { DescriptionIsCut: true };

    /// <summary>The characters on a line of a box in a thread at the smallest window with nothing beside it.</summary>
    private const int OrdinaryWidth = 60;

    /// <summary>The lines a box shows at once: with more it scrolls.</summary>
    private const int LinesOfBox = 15;

    /// <summary>Whether <paramref name="text"/> is longer than a box shows, wrapped after so many characters. Reckoned, as a card says it before anything of it is laid out.</summary>
    private static bool IsLongAt(int width, string text)
    {
        int lines = 0;
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            lines += Math.Max(1, (line.Length + width - 1) / width);
            if (lines > LinesOfBox)
            {
                return true;
            }
        }

        return false;
    }

    private static string? ServerTextLength(ConnectionAsk ask)
    {
        string[] texts = [.. new[] { ask.Description, ask.Takes }.OfType<string>().Where(text => text.Length > 0)];
        return texts.Length == 0 ? null : RunSentences.ServerTextLength(texts.Sum(text => text.Length), texts.Sum(Lines));
    }

    /// <summary>How many lines <paramref name="text"/> has, before any wraps.</summary>
    public static int Lines(string text) => text.Count(character => character == '\n') + 1;

    /// <summary>The buttons the card draws, in order.</summary>
    public IReadOnlyList<string> ButtonLabels => OffersNetwork ? [RunSentences.RunWithoutNetwork, RunSentences.AllowWithNetwork, RunSentences.Deny]
        : [RunSentences.AllowOnce, .. OffersAlwaysAllow ? [AlwaysAllowLabel] : Array.Empty<string>(), .. OffersAcceptTool ? [RunSentences.AllowToolFromNowOn] : Array.Empty<string>(),
            .. OffersToolInThread ? [RunSentences.AllowToolInThread] : Array.Empty<string>(), .. OffersAllowance ? [RunSentences.AllowForThread] : Array.Empty<string>(), RunSentences.Deny];

    /// <summary>At the right of the buttons: "1 more waiting" when requests wait behind this one, else "The agent is paused" (DQ-38).</summary>
    public string FillerText => Card.MoreWaiting > 0 ? RunSentences.MoreWaiting(Card.MoreWaiting) : Card.Connection is { } ask ? RunSentences.NamedAgentPaused(ask.Agent) : RunSentences.AgentPaused;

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
            MayNotFit = previous.MayNotFit;
            ShowsAllowedBefore = previous.ShowsAllowedBefore;
        }
    }

    /// <summary>False while the card has only just moved under the pointer.</summary>
    public bool AcceptsPointerPress() => !Sight.MayMove && _guard.AcceptsPointerPress();

    /// <summary>False for a key that is held, and while the card has only just moved or got the keyboard: it was pressed for something else.</summary>
    public bool AcceptsKeyPress() => !Sight.MayMove && _guard.AcceptsKeyPress();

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
