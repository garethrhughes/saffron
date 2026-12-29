using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>How a question card's button is drawn (WsRounds; ThreadCards, DQ-10).</summary>
public enum QuestionButtonLook
{
    /// <summary>The primary fill, padding 7 by 12, 13px semibold: the rounds card's One more round.</summary>
    Primary,

    /// <summary>The primary fill behind a 1px clear border, padding 6 by 12, 13px medium: the gate card's Approve.</summary>
    PrimaryBordered,

    /// <summary>The raised surface with a 1px border, padding 6 by 12, 13px medium.</summary>
    Raised,

    /// <summary>No fill and no border, title ink, padding 6 by 12, 13px medium: the gate card's Stop.</summary>
    Ghost,
}

/// <summary>One button of a question card: the word its answer is written with, the label drawn, and its look.</summary>
public sealed record QuestionButton(string Word, string Label, QuestionButtonLook Look, IAsyncRelayCommand Command);

/// <summary>
/// A card that asks the user how a workflow goes on (feature 0016): the rounds card (section 4) and the sign-off card
/// (section 5). The last row of the transcript, like the approval card: no sequence number of its own. It takes one
/// answer: once a button is pressed every button is disabled, and the pressed one spins, until the engine takes the card
/// away. An answer the engine did not take gives the buttons back, with a line saying why (DQ-167, DQ-172).
/// </summary>
public abstract partial class QuestionCardRow : TranscriptRow
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => CardTexts.Of(this, width);

    internal override bool Follows(TextRow before) => before is QuestionCardRow card && card.GetType() == GetType() && card.RequestSeq == RequestSeq;

    private readonly Func<QuestionCardRow, string, Task> _answer;
    private CardPointerGuard _guard;

    /// <param name="answer">What a button does: the thread reads the composer, calls the engine, and says what it refused.</param>
    /// <param name="time">The clock the pointer guard reads (round 2, infosec L-1); the system's when none is given.</param>
    /// <param name="presses">When the press now handled was made, and when the card was painted, for the same guard.</param>
    protected QuestionCardRow(Func<QuestionCardRow, string, Task> answer, IPressTiming presses, TimeProvider? time = null)
        : base(long.MaxValue)
    {
        _guard = new CardPointerGuard(time ?? TimeProvider.System, presses);
        _answer = answer;
        IsPending = true;
        Presses = presses;
        Time = time ?? TimeProvider.System;
    }

    /// <summary>What the user has had in view of the card (infosec M-4 over feature 0044): the thread's own for the request, so that it outlives this row.</summary>
    public CardSight Sight { get; init; } = new();

    /// <summary>Said while a part of what the card asks to allow was never in view; null for a card that allows nothing a repository or an agent wrote.</summary>
    public virtual string? OutOfView => null;

    /// <summary>What the card says of it, over its buttons; null when all of it was in view.</summary>
    internal string? HeldSentence => Sight.IsHeld ? OutOfView : null;

    /// <summary>The view was told that <see cref="Sight"/> changed: what the card says did too. The sight outlives the row, so the row doesn't listen to it.</summary>
    internal void TellSight() => OnPropertyChanged(nameof(HeldSentence));

    /// <summary>What <see cref="Sight"/> is of.</summary>
    internal static string ContentOf(GateCard card) => string.Join('\0', card.Commands.Select(command => $"{command.Name}\0{command.Line}\0{command.Origin}\0{command.ShadowedBy}"));

    internal IPressTiming Presses { get; }

    internal TimeProvider Time { get; }

    /// <summary>The view changed its height by itself; the thread has it measured again.</summary>
    internal Action? HeightChanged { get; set; }

    /// <summary>Whether <paramref name="button"/> allows what <see cref="OutOfView"/> is about.</summary>
    internal bool Allows(QuestionButton button) => OutOfView is not null && button.Word == GateAnswers.Accept;

    /// <summary>Whether something goes on with <paramref name="button"/>: every answer but Stop and Not now. Taking over in the terminal is none.</summary>
    internal static bool GoesOn(QuestionButton button) => button.Word is not (GateAnswers.Stop or GateAnswers.NotNow or nameof(RoundsAnswer.Stop) or RoundsCardRow.TakeOverWord);

    public abstract string Title { get; }

    /// <summary>The engine's request this card answers: a new one is brought into view once (feature 0027).</summary>
    public abstract long RequestSeq { get; }

    /// <summary>The card is a group named by its title.</summary>
    public string AccessibleName => Title;

    /// <summary>The sentence under the title; empty when there is none.</summary>
    public virtual string Body => string.Empty;

    public bool HasBody => Body.Length > 0;

    /// <summary>The fields shown, as the returned block draws them; empty when there are none.</summary>
    public virtual IReadOnlyList<ReturnedFieldRow> Fields => [];

    /// <summary>At the right of the buttons; empty when nothing is drawn there.</summary>
    public virtual string FillerText => string.Empty;

    /// <summary>The buttons, in the order drawn.</summary>
    public IReadOnlyList<QuestionButton> Buttons { get; private set; } = [];

    /// <summary>True until one answer has been sent, or since the engine refused the last one.</summary>
    [ObservableProperty]
    public partial bool IsPending { get; private set; }

    /// <summary>The word of the answer sent, whose button spins until the card goes; null before.</summary>
    [ObservableProperty]
    public partial string? Pressed { get; private set; }

    /// <summary>Why the last answer was not taken (DQ-167, DQ-172), in the card's own line; null when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>The card's view was bound: a pointer press is ignored for a while, once per request (infosec L-1).</summary>
    public void Arm() => _guard.Arm(RequestSeq);

    /// <summary>The card was brought into view, moving it under the pointer: the guard starts again (round 4, infosec R3-1).</summary>
    public void Restart() => _guard.Restart();

    /// <summary>
    /// This row replaces <paramref name="previous"/>: for the same request the card did not move, so its pointer guard
    /// carries on rather than starting again (round 3).
    /// </summary>
    public void KeepGuardOf(QuestionCardRow previous)
    {
        if (previous.GetType() == GetType() && previous.RequestSeq == RequestSeq)
        {
            _guard = previous._guard;
        }
    }

    /// <summary>False while the card has only just moved under the pointer.</summary>
    public bool AcceptsPointerPress() => !Sight.MayMove && _guard.AcceptsPointerPress();

    /// <summary>False for a key that is held, and while the card has only just moved or got the keyboard: it was pressed for something else.</summary>
    public bool AcceptsKeyPress() => !Sight.MayMove && _guard.AcceptsKeyPress();

    /// <summary>As <see cref="AcceptsPointerPress"/>, for a button that allows: nothing does before the user has had all of it in view (infosec M-4).</summary>
    public bool AllowsPointerPress() => Sight.IsWhole && AcceptsPointerPress();

    /// <summary>As <see cref="AcceptsKeyPress"/>, for a button that allows.</summary>
    public bool AllowsKeyPress() => Sight.IsWhole && AcceptsKeyPress();

    /// <summary>Takes the card's one answer. Returns false, and changes nothing, when an answer is already on its way.</summary>
    public bool TryTakeAnswer(string word)
    {
        if (!IsPending)
        {
            return false;
        }

        IsPending = false;
        Pressed = word;
        Problem = null;
        return true;
    }

    /// <summary>The answer was not taken: the buttons come back, with <paramref name="problem"/> said in the card.</summary>
    public void GiveBack(string? problem)
    {
        IsPending = true;
        Pressed = null;
        Problem = problem;
    }

    protected void SetButtons(IEnumerable<(string Word, string Label, QuestionButtonLook Look)> buttons) =>
        Buttons = [.. buttons.Select(button => new QuestionButton(button.Word, button.Label, button.Look, Command(button.Word)))];

    /// <summary>A button that answers nothing.</summary>
    protected void AddButton(int at, QuestionButton button) => Buttons = [.. Buttons.Take(at), button, .. Buttons.Skip(at)];

    private AsyncRelayCommand Command(string word)
    {
        AsyncRelayCommand command = new(() => TryTakeAnswer(word) ? _answer(this, word) : Task.CompletedTask, () => IsPending);
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IsPending))
            {
                command.NotifyCanExecuteChanged();
            }
        };
        return command;
    }
}

/// <summary>The rounds card (feature 0016, section 4; WsRounds): One more round, Accept as it is, Stop.</summary>
public sealed partial class RoundsCardRow : QuestionCardRow
{
    /// <param name="takeOver">"Take over in the terminal" (feature 0045, AC-17; WsRounds): no answer, so the card waits on. Null where there are no shells: no button.</param>
    public RoundsCardRow(RoundsCard card, Func<QuestionCardRow, string, Task> answer, IPressTiming presses, TimeProvider? time = null, Action? takeOver = null)
        : base(answer, presses, time)
    {
        Card = card;
        SetButtons(
        [
            // DQ-235, DQ-236: filled only when the rounds ran out. After a round that changed nothing, or a blocked agent, another is not what Saffron suggests.
            (nameof(RoundsAnswer.OneMoreRound), NextRoundLabel, card.Reason == LoopEndReason.Rounds ? QuestionButtonLook.Primary : QuestionButtonLook.Raised),
            (nameof(RoundsAnswer.Accept), RunSentences.AcceptAsItIs, QuestionButtonLook.Raised),
            (nameof(RoundsAnswer.Stop), RunSentences.Stop, QuestionButtonLook.Raised),
        ]);
        if (takeOver is not null)
        {
            const int beforeStop = 2;
            AddButton(beforeStop, new QuestionButton(TakeOverWord, Terminal.ShellSentences.TakeOver, QuestionButtonLook.Raised, new AsyncRelayCommand(() =>
            {
                takeOver();
                return Task.CompletedTask;
            })));
        }
    }

    /// <summary>Under the buttons after "Take over in the terminal", while a shell of the thread runs (DQ-411); null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? TakenOver { get; internal set; }

    /// <summary>The button that isn't an answer.</summary>
    public const string TakeOverWord = "TakeOver";

    public RoundsCard Card { get; }

    /// <summary>The label of the button for another round, whose note the composer takes (issue #36).</summary>
    public string NextRoundLabel => Card.OutsideLoop ? RunSentences.TryAgain : RunSentences.OneMoreRound;

    public override long RequestSeq => Card.RequestSeq;

    public override string Title => Card.Reason switch
    {
        LoopEndReason.Unchanged => RunSentences.UnchangedTitle(Card.Rounds, Card.Checks),
        LoopEndReason.Blocked => RunSentences.BlockedTitle(Card.Agent),
        _ => RunSentences.RoundsTitle(Card.Rounds, Card.Agent, Card.Gate),
    };

    public override string Body => Card.Reason switch
    {
        LoopEndReason.Unchanged => RunSentences.UnchangedBodyFor(Card.Agent, Card.Gate),
        LoopEndReason.Blocked => Card.OutsideLoop ? RunSentences.BlockedOutsideLoopBody
            : Card.RoundRan ? Card.Met ? RunSentences.BlockedRoundMetBody : RunSentences.BlockedRoundRanBody
            : RunSentences.BlockedBody,
        _ => RunSentences.RoundsBody,
    };

    /// <summary>A blocked agent's own words (feature 0028, AC-6): drawn as data, never in a sentence of Saffron's.</summary>
    public MarkedText? Said => Card.Blocked;

    /// <summary>The answer a button's word stands for.</summary>
    public static RoundsAnswer AnswerOf(string word) => Enum.Parse<RoundsAnswer>(word);
}

/// <summary>A command to accept (DQ-237): its name and line as Core drew them safe, and why it isn't used when another of its name is.</summary>
public sealed record CommandToAcceptRow(string Name, string Line, string? Note)
{
    /// <inheritdoc cref="CommandToAccept.MayHoldCodes"/>
    public bool MayHoldCodes { get; init; } = true;

    /// <summary>Its name alone: a log or an exception must never hold a command.</summary>
    public override string ToString() => nameof(CommandToAcceptRow);
}

/// <summary>The commands to accept that came from one place.</summary>
public sealed record CommandGroup(string Source, IReadOnlyList<CommandToAcceptRow> Commands);

/// <summary>
/// The sign-off card (feature 0016, section 5; ThreadCards, DQ-10): "Your sign-off: " and the gate's id, each shown
/// field, then Approve, Request changes, any other word the gate lists (DQ-164), and Stop, which every gate takes.
/// </summary>
public sealed class GateCardRow : QuestionCardRow
{
    /// <param name="openPath">Opens a shown path in the file view (AC-7).</param>
    public GateCardRow(GateCard card, Func<QuestionCardRow, string, Task> answer, IPressTiming presses, Action<string, FileViewReason>? openPath = null, TimeProvider? time = null)
        : base(answer, presses, time)
    {
        Card = card;
        if (card.Kind == GateCardKind.ProjectCommands)
        {
            // Feature 0034, AC-7 (DQ-237): each command by name, its line a literal, under where it came from: a card can hold the
            // file's and an agent's (feature 0047). Accept or Not now, and no Stop: either answer goes on.
            Fields = [];
            Groups = [.. card.Commands.GroupBy(command => command.Origin).Select(group => new CommandGroup(
                RunSentences.CommandSource(group.Key),
                [.. group.Select(command => new CommandToAcceptRow(command.Name, command.Line, command.ShadowedBy is ProjectCommandOrigin by ? RunSentences.ShadowedNote(by) : null) { MayHoldCodes = command.MayHoldCodes })]))];
            SetButtons([(GateAnswers.Accept, RunSentences.AcceptCommands, QuestionButtonLook.Raised), (GateAnswers.NotNow, RunSentences.NotNow, QuestionButtonLook.Ghost)]);
            return;
        }

        bool isCheck = card.Kind == GateCardKind.CheckFailsBefore;
        LastLines = isCheck ? string.Join('\n', card.Shown.SelectMany(field => (string[])[.. field.Note is string note ? [note] : Array.Empty<string>(), .. field.Lines])) : string.Empty;
        Fields = isCheck ? [] : [.. card.Shown.Select(field => new ReturnedFieldRow(field, FileViewReason.ToJudge, openPath))];
        List<(string, string, QuestionButtonLook)> buttons = [];
        if (card.Answers.Contains(GateAnswers.Accept, StringComparer.Ordinal))
        {
            // Feature 0023, AC-9 (DQ-229): Saffron's own question says Carry on where a sign-off says Approve.
            buttons.Add((GateAnswers.Accept, isCheck ? RunSentences.CarryOn : RunSentences.Approve, QuestionButtonLook.PrimaryBordered));
        }

        if (card.Answers.Contains(GateAnswers.Revise, StringComparer.Ordinal))
        {
            buttons.Add((GateAnswers.Revise, RunSentences.RequestChanges, QuestionButtonLook.Raised));
        }

        // DQ-164 (placeholder): another word is a raised button with the word.
        buttons.AddRange(card.Answers
            .Where(word => word is not (GateAnswers.Accept or GateAnswers.Revise or GateAnswers.Stop))
            .Select(word => (word, word, QuestionButtonLook.Raised)));
        buttons.Add((GateAnswers.Stop, RunSentences.Stop, isCheck ? QuestionButtonLook.Raised : QuestionButtonLook.Ghost));
        SetButtons(buttons);
    }

    public GateCard Card { get; }

    public override string? OutOfView => Card.Kind == GateCardKind.ProjectCommands ? RunSentences.ListOutOfView : null;

    public override long RequestSeq => Card.RequestSeq;

    public override string Title => Card.Kind switch
    {
        GateCardKind.CheckFailsBefore => RunSentences.CheckFailsBefore,
        GateCardKind.ProjectCommands => RunSentences.AcceptCommandsTitle,
        _ => RunSentences.GateTitle(Card.Step),
    };

    /// <summary>
    /// The acceptance card's sentence (DQ-237); why Saffron asks about its own check (DQ-229); none on a sign-off.
    /// </summary>
    public override string Body => Card.Kind switch
    {
        GateCardKind.ProjectCommands => RunSentences.AcceptCommandsBody,
        GateCardKind.CheckFailsBefore => RunSentences.CheckFailsBeforeBody,
        _ => string.Empty,
    };

    public override IReadOnlyList<ReturnedFieldRow> Fields { get; }

    /// <summary>The commands to accept, under where they came from, in the order Core lists them (DQ-237); empty on any other card.</summary>
    public IReadOnlyList<CommandGroup> Groups { get; } = [];

    /// <summary>Where the check that failed came from (feature 0034, AC-9; DQ-238); empty on any other card.</summary>
    public string CheckSource => Card is { Kind: GateCardKind.CheckFailsBefore, CheckOrigin: ProjectCommandOrigin origin } ? RunSentences.CommandSource(origin, "check") : string.Empty;

    /// <summary>The line of the check that failed, cleaned by Core (DQ-229); empty on any other card.</summary>
    public string CheckLine => Card.CheckLine ?? string.Empty;

    /// <summary>What stands over <see cref="LastLines"/>; empty with none.</summary>
    public string LastLinesTitle => LastLines.Length > 0 ? RunSentences.ItsLastLines : string.Empty;

    /// <summary>The check's own last lines, cleaned by Core (DQ-229); empty on any other card.</summary>
    public string LastLines { get; } = string.Empty;

    /// <summary>It shows commands in a part of its own.</summary>
    public bool HasCommands => Card.Kind != GateCardKind.SignOff;

    public override string FillerText => Card.Kind switch
    {
        GateCardKind.ProjectCommands => RunSentences.CommandsWaiting,
        GateCardKind.CheckFailsBefore => RunSentences.WorkflowWaiting,
        _ => RunSentences.WorkflowPaused,
    };

    /// <summary>The 12px line under the fields (ThreadCards): where Request changes goes, in a loop; what Not now does, on the acceptance card (DQ-237); empty otherwise.</summary>
    public string Hint => Card.Kind == GateCardKind.ProjectCommands ? RunSentences.NotNowLeaves : TakesRevise && Card is { Agent: string agent, Round: int round } ? RunSentences.GateHint(agent, round, Card.MaxRounds) : string.Empty;

    public bool HasHint => Hint.Length > 0;

    /// <summary>True when Send from the composer is Request changes with its text.</summary>
    public bool TakesRevise => Card.Answers.Contains(GateAnswers.Revise, StringComparer.Ordinal);
}
