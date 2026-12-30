using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>Puts what a row says together, in the order it is read. What has no words isn't there.</summary>
internal sealed class SaidParts
{
    private const string Between = "\n\n";
    private const string Under = "\n";
    public const string Beside = "  ";

    private readonly List<RowPart> _parts = [];

    public IReadOnlyList<RowPart> All => _parts;

    /// <summary>After an empty line, as what stands by itself in a card.</summary>
    public SaidParts Add(int id, string? text) => Add(new RowPart(id, text ?? string.Empty, Between));

    /// <summary>What looks like a code in it is one: a name or a reason from outside.</summary>
    public SaidParts AddFromOutside(int id, string? text) => Add(new RowPart(id, text ?? string.Empty, Between) { MayHoldCodes = true, HasLines = true });

    public SaidParts AddUnder(int id, string? text) => Add(new RowPart(id, text ?? string.Empty, Under));

    /// <summary>On the line of the one before it.</summary>
    public SaidParts AddBeside(int id, string? text, bool isLiteral = false) => Add(new RowPart(id, text ?? string.Empty, Beside) { IsOfLine = true, IsLiteral = isLiteral });

    public SaidParts Add(RowPart part)
    {
        if (part.Text.Length > 0)
        {
            _parts.Add(part);
        }

        return this;
    }

    /// <summary>All of them, also one with no text: a line with nothing on it is a line.</summary>
    public void AddAll(IEnumerable<RowPart> parts) => _parts.AddRange(parts);
}

/// <summary>
/// The text of a card, as its view draws it (feature 0048, AC-14): every sentence, name and box in the order it is read, with who wrote it, and never a button's name, nor
/// anything that the card doesn't show. The views fill their labels from here.
/// </summary>
internal static class CardTexts
{
    public const int Title = 0;
    public const int Project = 1;
    public const int ToolLabel = 2;
    public const int Tool = 3;
    public const int CutOff = 4;
    public const int Changed = 5;
    public const int DescriptionHeading = 6;
    public const int Description = 7;
    public const int NoDescription = 8;
    public const int DescriptionCut = 9;
    public const int TakesHeading = 10;
    public const int Takes = 11;
    public const int PlainInputHeading = 12;
    public const int PlainInput = 13;
    public const int InputHeading = 14;
    public const int Input = 15;
    public const int Why = 18;
    public const int AcceptGives = 19;
    public const int ThreadGives = 20;
    public const int Source = 21;
    public const int Command = 22;

    /// <summary>
    /// For a check of several projects (feature 0051, AC-13), from <see cref="Lines"/> on, <see cref="OfLine"/> each: the folder, its kind, its source and its line. Then how many
    /// more run, and those, once they are shown.
    /// </summary>
    public const int Lines = 23;
    public const int OfLine = 4;
    private const int MostLines = 32;
    public const int AllowedBefore = Lines + (MostLines * OfLine);
    public const int LinesAllowedBefore = AllowedBefore + 1;
    public const int AfterLines = LinesAllowedBefore + (MostLines * OfLine);

    public const int StartFolder = AfterLines;
    public const int CommitNote = AfterLines + 1;
    public const int Lead = AfterLines + 2;
    public const int Reason = AfterLines + 3;
    public const int ReachesLead = AfterLines + 4;

    /// <summary>The first of what the network reaches, and the first place after them.</summary>
    public const int Reaches = AfterLines + 5;
    public const int ReachesEnd = AfterLines + 18;
    public const int Rule = AfterLines + 19;
    public const int Allowance = AfterLines + 20;
    public const int SaidLabel = AfterLines + 21;
    public const int Said = AfterLines + 22;
    public const int Body = AfterLines + 23;
    public const int CheckSource = AfterLines + 24;
    public const int CheckLine = AfterLines + 25;
    public const int LastLinesTitle = AfterLines + 26;
    public const int LastLines = AfterLines + 27;

    /// <summary>Why the card is the user's where a model answers for them, its words, and what it refused: a command and its reason each, from <see cref="Refusals"/> (feature 0046).</summary>
    public const int Answer = AfterLines + 28;
    public const int AnswerReason = AfterLines + 29;
    public const int RefusalsTitle = AfterLines + 30;
    public const int Refusals = AfterLines + 31;
    public const int RefusalsEnd = Refusals + (2 * AnswerSentences.MostRefused);

    /// <summary>The first of the shown fields' (<see cref="ReturnedTexts"/>), or of the commands to accept (<see cref="CommandTexts"/>); what is under them has its places after all there can be.</summary>
    public const int Fields = AfterLines + 41;

    // For the dot before each thing the network reaches, which is drawn as a shape: what other programs read as a list (DQ-496).
    private const string Point = "- ";

    private const int UnderFields = ReturnedTexts.Most;
    public const int Hint = UnderFields;
    public const int Problem = UnderFields + 1;
    public const int Length = UnderFields + 2;
    public const int ServerLength = UnderFields + 3;
    public const int Paused = UnderFields + 4;
    public const int TakenOver = UnderFields + 5;

    public static RowText Of(ApprovalCardRow row)
    {
        // What changes, as it is now; the rest is of the request, which never does.
        (string? length, bool showsAllowed) = (row.Length, row.ShowsAllowedBefore);
        return new RowText(RowShape.Block, () =>
        {
            SaidParts parts = new();
            parts.Add(new RowPart(Title, row.Title) { MayHoldCodes = true });
            if (row.Card.Connection is not null)
            {
                AddConnection(parts, row);
            }
            else if (row.HasLines)
            {
                parts.Add(Source, row.SourceSentence);
                AddLines(parts, Lines, row, row.Card.Lines, comesAndGoes: false);
                parts.Add(AllowedBefore, row.AllowedBeforeSentence);
                if (showsAllowed)
                {
                    AddLines(parts, LinesAllowedBefore, row, row.Card.LinesAllowedBefore, comesAndGoes: true);
                }
            }
            else
            {
                parts.AddFromOutside(Source, row.SourceSentence)
                    .Add(new RowPart(Command, row.Command, "\n\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = row.Card.InputMayHoldCodes });
            }

            parts.AddFromOutside(StartFolder, row.StartFolderLine)
                .Add(CommitNote, row.CommitNote)
                .Add(Lead, row.Lead)
                .AddFromOutside(Reason, row.Body)
                .Add(ReachesLead, row.ReachesLead);
            for (int index = 0; index < row.Reaches.Count; index++)
            {
                parts.Add(new RowPart(Reaches + index, row.Reaches[index], (index == 0 ? "\n\n" : "\n") + Point));
            }

            parts.Add(ReachesEnd, row.ReachesEnd)
                .Add(Rule, row.RuleSentence)
                .Add(Allowance, row.AllowanceSentence)
                .Add(Answer, row.AnswerSentence)
                .AddFromOutside(AnswerReason, row.AnswerReason)
                .Add(RefusalsTitle, row.Refusals.Count > 0 ? AnswerSentences.RefusedTitle : null);
            for (int index = 0; index < row.Refusals.Count; index++)
            {
                (string command, string reason) = row.Refusals[index];
                parts.AddAll(
                [
                    new RowPart(Refusals + (2 * index), command, "\n") { IsLiteral = true, IsCode = true, HasLines = true, MayHoldCodes = true },
                    new RowPart(Refusals + (2 * index) + 1, reason, "\n") { HasLines = true, MayHoldCodes = true },
                ]);
            }

            return parts.Add(new RowPart(Length, length ?? string.Empty, "\n\n") { ComesAndGoes = true })
                .Add(ServerLength, row.ServerLength)
                .AddFromOutside(Paused, row.FillerText).All;
        });
    }

    public static RowText Of(QuestionCardRow row, double width)
    {
        (string? problem, string? length, string? takenOver) = (row.Problem, row.Length, (row as RoundsCardRow)?.TakenOver);
        return new RowText(RowShape.Block, () =>
        {
            SaidParts parts = new();
            parts.Add(Title, row.Title);
            if (row is RoundsCardRow { Said: { } said })
            {
                parts.Add(SaidLabel, RunSentences.WhatItSaid);
                parts.Add(new RowPart(Said, said.Text, "\n") { HasLines = true, MayHoldCodes = true });
            }

            parts.Add(Body, row.Body);
            if (row is GateCardRow { HasCommands: true } gate)
            {
                CommandTexts.Add(parts, gate);
            }

            ReturnedTexts.Add(parts, row.Fields, Fields, FieldsRoom(width));
            return parts.Add(Hint, (row as GateCardRow)?.Hint)
                .Add(new RowPart(Problem, problem ?? string.Empty, "\n\n") { ComesAndGoes = true })
                .Add(new RowPart(Length, length ?? string.Empty, "\n\n") { ComesAndGoes = true })
                .Add(Paused, row.FillerText)
                .Add(new RowPart(TakenOver, takenOver ?? string.Empty, "\n\n") { ComesAndGoes = true }).All;
        });
    }

    public static RowText Of(FailureCardRow row)
    {
        string body = row.Body;
        return new RowText(RowShape.Block, () => new SaidParts().Add(Title, row.Title).Add(Body, body).All);
    }

    public static RowText Of(RunErrorRow row)
    {
        string sentence = row.Sentence;
        return new RowText(RowShape.Block, () => [new RowPart(Title, sentence)]);
    }

    /// <summary>The room for the box of a card's fields in a list so wide.</summary>
    private static double FieldsRoom(double width) => width <= 0 ? 0
        : width - (2 * (Metrics.Transcript.PaddingHorizontal + Metrics.ApprovalCard.Border + Metrics.ApprovalCard.Padding));

    private static void AddLines(SaidParts parts, int first, ApprovalCardRow row, IReadOnlyList<CheckLine> lines, bool comesAndGoes)
    {
        for (int index = 0; index < Math.Min(lines.Count, MostLines); index++)
        {
            CheckLine line = lines[index];
            int id = first + (index * OfLine);
            parts.Add(new RowPart(id, ApprovalCardRow.FolderOf(line), "\n\n") { IsLiteral = line.Folder.Length > 0, IsOfLine = true, MayHoldCodes = line.MayHoldCodes, ComesAndGoes = comesAndGoes })
                .Add(new RowPart(id + 1, line.Kind, SaidParts.Beside) { IsOfLine = true, ComesAndGoes = comesAndGoes })
                .Add(new RowPart(id + 2, row.SourceOf(line), SaidParts.Beside) { IsOfLine = true, ComesAndGoes = comesAndGoes })
                .Add(new RowPart(id + 3, line.Line, "\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = line.MayHoldCodes, ComesAndGoes = comesAndGoes });
        }
    }

    private static void AddConnection(SaidParts parts, ApprovalCardRow row)
    {
        parts.AddFromOutside(Project, row.WholeProject)
            .Add(ToolLabel, RunSentences.ToolLabel)
            .Add(new RowPart(Tool, row.ToolName, SaidParts.Beside) { IsLiteral = true, MayHoldCodes = true });
        foreach (string warning in row.Warnings)
        {
            parts.Add(warning == RunSentences.ToolCutOff ? CutOff : Changed, warning);
        }

        AddBox(DescriptionHeading, RunSentences.ServerDescribes, row.Description, isCode: false);
        parts.Add(NoDescription, row.Description is { Text.Length: 0 } ? RunSentences.ServerDescribesNothing : null)
            .Add(DescriptionCut, row.DescriptionIsCut ? RunSentences.DescriptionCut : null);
        AddBox(TakesHeading, RunSentences.ServerTakes, row.Takes, isCode: true);
        if (row.HasBoxes)
        {
            AddBox(InputHeading, RunSentences.InputHeading, row.Input, isCode: true);
        }
        else
        {
            parts.Add(PlainInputHeading, RunSentences.InputHeading).Add(new RowPart(PlainInput, row.Input.Text, "\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = true });
        }

        parts.Add(Why, row.Why)
            .Add(AcceptGives, row.OffersAcceptTool ? $"{RunSentences.AllowToolFromNowOn} {RunSentences.ToolFromNowOnGives}" : null)
            .Add(ThreadGives, row.OffersToolInThread ? $"{RunSentences.AllowToolInThread} {RunSentences.ToolInThreadGives}" : null);

        void AddBox(int heading, string says, MarkedText? text, bool isCode)
        {
            if (text is { Text.Length: > 0 })
            {
                parts.Add(heading, says).Add(new RowPart(heading + 1, text.Text, "\n") { IsLiteral = true, HasLines = true, IsCode = isCode, MayHoldCodes = true });
            }
        }
    }
}

/// <summary>The text of the commands a question's card shows (feature 0047, round D): the check that failed with its last lines, or the ones to accept, by where they came from.</summary>
internal static class CommandTexts
{
    private const string FurtherIn = "  ";

    public static void Add(SaidParts parts, GateCardRow row)
    {
        parts.Add(CardTexts.CheckSource, row.CheckSource)
            .Add(new RowPart(CardTexts.CheckLine, row.CheckLine, "\n\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = true })
            .Add(CardTexts.LastLinesTitle, row.LastLinesTitle)
            .Add(new RowPart(CardTexts.LastLines, row.LastLines, "\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = true })
            .AddAll(ToAccept(row));
    }

    // One place after the other from CardTexts.Fields: the view makes a label for each, in this order.
    private static List<RowPart> ToAccept(GateCardRow row)
    {
        List<RowPart> all = [];
        foreach (CommandGroup group in row.Groups)
        {
            Next(id => new RowPart(id, group.Source, "\n\n"));
            foreach (CommandToAcceptRow command in group.Commands)
            {
                Next(id => new RowPart(id, command.Name, "\n") { IsLiteral = true, IsCode = true, HasLines = true, MayHoldCodes = command.MayHoldCodes });
                Next(id => new RowPart(id, command.Line, SaidParts.Beside, FurtherIn) { IsLiteral = true, IsCode = true, HasLines = true, MayHoldCodes = command.MayHoldCodes });
                if (command.Note is { } note)
                {
                    Next(id => new RowPart(id, note, "\n", FurtherIn));
                }
            }
        }

        return all;

        void Next(Func<int, RowPart> part) => all.Add(part(CardTexts.Fields + all.Count));
    }
}

/// <summary>The text of what an agent returned (feature 0048, AC-18): the block's, and that of the fields a sign-off shows.</summary>
internal static class ReturnedTexts
{
    /// <summary>More parts than fields can have; a line of output's places begin far after it.</summary>
    public const int Most = 1 << 20;

    private const int Title = 0;
    private const int Count = 1;
    private const int Json = Most;

    /// <summary>The first field's.</summary>
    public const int Fields = 2;

    private const string FurtherIn = "  ";

    public static RowText Of(ReturnedRow row, double width)
    {
        bool json = row.ShowsJson;
        return new RowText(RowShape.Block, () =>
        {
            SaidParts parts = new();
            parts.Add(new RowPart(Title, row.Title.ToUpperInvariant()) { IsOfLine = true }).AddBeside(Count, row.CountText);
            if (json)
            {
                return parts.Add(new RowPart(Json, row.Json, "\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = row.MayHoldCodes }).All;
            }

            Add(parts, row.Fields, Fields, width <= 0 ? 0 : width - (2 * Metrics.Transcript.PaddingHorizontal));
            return parts.All;
        });
    }

    /// <summary>The place of the raw JSON.</summary>
    public static int JsonPart => Json;

    /// <summary>The header's, before the fields.</summary>
    public static int TitlePart => Title;

    /// <inheritdoc cref="TitlePart"/>
    public static int CountPart => Count;

    /// <summary>
    /// The fields' texts, a name and then its lines, one place after the other from <paramref name="first"/>. An empty line of a value is one too, so that each label the view
    /// makes for a field has its part.
    /// </summary>
    /// <param name="room">For the box the fields are in; a path that opens is cut to its column.</param>
    public static void Add(SaidParts parts, IReadOnlyList<ReturnedFieldRow> fields, int first, double room)
    {
        List<RowPart> all = [];
        double column = room <= 0 ? 0 : Math.Max(1, room - (2 * (Metrics.ReturnedBlock.Border + Metrics.ReturnedBlock.FieldPaddingHorizontal)) - Metrics.ReturnedBlock.NameColumn - Metrics.ReturnedBlock.ColumnGap);
        double cells = ToolTargets.CharactersThatFit(Math.Floor(column), Metrics.ReturnedBlock.MonoSize);
        foreach (ReturnedFieldRow field in fields)
        {
            all.Add(new RowPart(first + all.Count, field.Name, all.Count == 0 ? "\n\n" : "\n") { IsLiteral = true, IsCode = true, HasLines = true });
            bool isFirst = true;
            foreach ((string line, bool isLiteral) in LinesOf(field, cells))
            {
                all.Add(new RowPart(first + all.Count, line, isFirst ? SaidParts.Beside : "\n", FurtherIn) { IsLiteral = isLiteral, IsCode = true, HasLines = true, MayHoldCodes = field.MayHoldCodes });
                isFirst = false;
            }
        }

        parts.AddAll(all);
    }

    /// <summary>One object on a line: "severity: high · file: src/a.ts".</summary>
    public static string LineOf(IReadOnlyList<ReturnedPair> pairs) => string.Join(" · ", pairs.Select(pair => pair.Name.Length > 0 ? $"{pair.Name}: {pair.Value}" : pair.Value));

    // As the view draws them (ReturnedRowView.ValueView).
    private static IEnumerable<(string Line, bool IsLiteral)> LinesOf(ReturnedFieldRow field, double cells)
    {
        if (field.Placeholder is { } placeholder)
        {
            return [(placeholder, false)];
        }

        IEnumerable<(string, bool)> note = field.Note is { } said ? [(said, false)] : [];
        return field.Kind switch
        {
            ReturnedValueKind.Status => [(field.Lines.Count > 0 ? field.Lines[0] : string.Empty, true)],
            ReturnedValueKind.Objects when field.Objects is { } objects => objects.Select(pairs => (LineOf(pairs), false)),
            ReturnedValueKind.Paths when field.Links.Count > 0 => [.. field.Links.Select(link => (DrawnCells.CutMiddle(link.Path, cells), true)), .. field.LinesAfterLinks.Select(line => (line, false))],
            ReturnedValueKind.Paths => field.Lines.Select(line => (line, true)),
            _ => [.. note, .. field.Lines.Select(line => (line, field.Kind == ReturnedValueKind.Value))],
        };
    }
}

/// <summary>
/// The text of what stands between the messages (feature 0048, AC-18): a line with a time, a step's header. What is too long for its line is cut here, to the room that is
/// left when everything beside it is as wide as it can be.
/// </summary>
internal static class DividerTexts
{
    public const int Words = 0;
    public const int More = 1;
    public const int Third = 2;
    public const int Time = 3;
    public const int Note = 4;
    public const int NoteMore = 5;

    /// <summary>A step's: its number, its agent, the model, and how it ended or "Working".</summary>
    public const int Outcome = 3;
    public const int LoopEnd = 4;
    public const int Working = 5;

    /// <summary>What it means that a search for commands found none.</summary>
    public const int StepNote = 6;

    private const double WordsSize = 12;
    private const double MonoSize = 11;

    // A step's: "STEP 1" in its style, and somewhat more for the heavier font; its agent.
    private const double StepSize = 10;
    private const double StepTracking = 0.14;
    private const double AgentSize = 13;

    // What the agent and the model keep in the narrowest thread.
    private const double NamesLeast = 160;

    public static RowText Of(InterruptedRow row) => Line((Words, row.Text));

    public static RowText Of(ModelLineRow row)
    {
        string family = row.Family;
        return new RowText(RowShape.Block, () => [new RowPart(Words, family) { IsOfLine = true }, new RowPart(More, row.Model, " ") { IsOfLine = true, IsLiteral = true }]);
    }

    public static RowText Of(AskedAgainRow row) => Line((Words, row.Text), (Time, row.Time));

    public static RowText Of(ConnectionLeftOutRow row) => Line((Words, row.Text), (Time, row.Time));

    public static RowText Of(ChangesNotRecordedRow row) => Line((Words, row.Text), (Time, row.Time));

    public static RowText Of(RetriedRow row) => new(RowShape.Block, () => new SaidParts()
        .AddBeside(Words, row.Label).AddBeside(Time, row.Time)
        .Add(new RowPart(Note, row.HasNote ? row.Note : string.Empty, "\n") { HasLines = true }).All);

    /// <summary>How it ended is whole, and why its loop did while the names have some room; the model has half of that at most, and the agent what is left.</summary>
    public static RowText Of(StepHeaderRow row, double width)
    {
        string outcome = row.OutcomeWord, loopEnd = row.HasOutcome ? row.LoopEndText : string.Empty, working = row.ShowsWorking ? RunSentences.Working : string.Empty;
        (string label, string note) = (row.StepLabel, row.Note);
        return new RowText(RowShape.Block, () =>
        {
            // An agent's own word can be 64 characters long; Saffron's are short.
            outcome = CutEnd(outcome, width, (width - (2 * Metrics.Transcript.PaddingHorizontal) - NamesLeast) / 2);
            double beside = Letters(outcome) + Letters(working) + Metrics.StepHeader.CrossSize + (2 * Metrics.StepHeader.Gap)
                + DrawnLetters.WidthOf(label, StepSize, isBold: true) + (label.Length * StepSize * StepTracking);
            double all = width - (2 * Metrics.Transcript.PaddingHorizontal) - (4 * Metrics.StepHeader.Gap) - beside;
            loopEnd = CutEnd(loopEnd, width, all - NamesLeast);
            double room = all - Letters(loopEnd);
            string model = width <= 0 ? row.Model : DrawnCells.CutEnd(row.Model, ToolTargets.CharactersThatFit(Math.Max(1, room / 2), MonoSize));
            string agent = width <= 0 ? row.Agent : DrawnLetters.CutEnd(row.Agent, Math.Max(1, room - Cells(model)), AgentSize, isBold: true);
            return new SaidParts().AddBeside(Words, label).AddBeside(More, agent).AddBeside(Third, model).AddBeside(Outcome, outcome).AddBeside(LoopEnd, loopEnd).AddBeside(Working, working).AddUnder(StepNote, note).All;
        });
    }

    /// <summary>"Committed a1b2c3d", the message's first line, the branch and the time; under it the marks and the steps that ran.</summary>
    public static RowText Of(CommitRow row, double width) => new(RowShape.Block, () =>
    {
        string branch = BranchOf(row);
        double room = Room(width, gaps: 4) - Letters(row.Committed) - (IsBranchCut(row) ? Metrics.CommitRow.BranchMostWidth : Cells(branch)) - Cells(row.Time);
        double under = Room(width, gaps: 1) - (Metrics.RetriedRow.NoteIndent - Metrics.RetriedRow.IconSize) - Letters(row.Marks);
        return new SaidParts()
            .AddBeside(Words, row.Committed).AddBeside(More, CutEnd(row.FirstLine, width, room)).AddBeside(Third, branch, isLiteral: true).AddBeside(Time, row.Time)
            .AddUnder(Note, row.Marks).Add(new RowPart(NoteMore, CutEnd(row.Steps, width, under), row.Marks.Length > 0 ? SaidParts.Beside : "\n")).All;
    });

    /// <summary>A branch that is cut takes all the room a branch may have: whole letters are a little less, and what is beside it would stand by how many they are.</summary>
    public static bool IsBranchCut(CommitRow row) => BranchOf(row) != row.Branch;

    private static string BranchOf(CommitRow row) => DrawnCells.CutMiddle(row.Branch, ToolTargets.CharactersThatFit(Metrics.CommitRow.BranchMostWidth, MonoSize));

    public static RowText Of(PushRow row, double width) => new(RowShape.Block, () => new SaidParts()
        .AddBeside(Words, CutEnd(row.Pushed, width, Room(width, gaps: 3) - Cells(row.Commit) - Cells(row.Time)))
        .AddBeside(More, row.Commit, isLiteral: true).AddBeside(Time, row.Time).AddUnder(Note, row.WithoutHooks).All);

    public static RowText Of(PullRequestRow row, double width) => new(RowShape.Block, () =>
    {
        string draft = row.Draft ? PullRequestRow.DraftMark : string.Empty;
        return new SaidParts()
            .AddBeside(Words, CutEnd(row.Opened, width, Room(width, gaps: 3) - Cells(draft) - Cells(row.Time)))
            .AddBeside(More, draft).AddBeside(Time, row.Time).All;
    });

    public static RowText Of(MergeOutcomeRow row, double width) => new(RowShape.Block, () => new SaidParts()
        .AddBeside(Words, CutEnd(row.Outcome, width, Room(width, gaps: 2) - Cells(row.Time))).AddBeside(Time, row.Time).All);

    private static RowText Line(params (int Id, string Text)[] texts) => new(RowShape.Block, () =>
    {
        SaidParts parts = new();
        foreach ((int id, string text) in texts)
        {
            parts.AddBeside(id, text);
        }

        return parts.All;
    });

    // What a line has for its words: without the mark before it and what is between its parts.
    private static double Room(double width, int gaps) => width - (2 * Metrics.Transcript.PaddingHorizontal) - Metrics.RetriedRow.IconSize - (gaps * Metrics.RetriedRow.Gap);

    private static double Letters(string text) => DrawnLetters.WidthOf(text, WordsSize);

    private static double Cells(string text) => Math.Ceiling(DrawnCells.Of(text) * MonoSize * Metrics.ToolBox.MonoAdvanceEm);

    private static string CutEnd(string text, double width, double room) => width <= 0 ? text : DrawnLetters.CutEnd(text, Math.Max(1, room), WordsSize);
}
