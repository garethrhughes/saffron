using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Selecting;

/// <summary>The text of a reply's block and of the user's message, as their views draw it (feature 0048, AC-4).</summary>
internal static class ReplyTexts
{
    private const string Step = "  ";
    private const string Bullet = "- ";
    private const string QuoteMark = "> ";

    public static RowText OfMessage(string text) => new(RowShape.Block, () => [new RowPart(0, text) { HasLines = true }]);

    /// <param name="canPress">Whether links can be pressed: without that they are drawn with their address.</param>
    public static RowText? Of(TextBlock block, bool canPress) => block.Kind == TextBlockKind.Rule ? null
        : new RowText(block.Kind == TextBlockKind.ListItem ? RowShape.Item : RowShape.Block, () => Parts(block, canPress))
        {
            Mark = block.Kind != TextBlockKind.ListItem ? string.Empty : IsCounted(block) ? block.Marker + " " : block.IsDone is { } done ? ReplyText.Box(done) + " " : Bullet,
            Indent = string.Concat(Around(block).Select(static container => container == TextContainer.Quote ? QuoteMark : Step)),
            Quote = string.Concat(Enumerable.Repeat(QuoteMark, block.QuoteDepth)),
        };

    // What it sits in, outermost first: an item isn't in itself.
    private static IEnumerable<TextContainer> Around(TextBlock block) => block.Within.Take(block.Within.Count - (block.Kind == TextBlockKind.ListItem && block.ListDepth > 0 ? 1 : 0));

    /// <summary>The first letters of a block still arriving: its source, as it is drawn until it closes.</summary>
    public static RowText OfTail(TextBlockKind kind, string text) => new(kind == TextBlockKind.ListItem ? RowShape.Item : RowShape.Block, () => [new RowPart(0, text) { HasLines = true }]);

    /// <summary>A cell's place among a table's parts.</summary>
    public static int CellId(int row, int column, int columns) => (row * columns) + column;

    /// <summary>What is drawn of a block's words: a task's box is in them where a number is its mark.</summary>
    public static IReadOnlyList<TextSpan> Words(TextBlock block) => block is { Kind: TextBlockKind.ListItem, IsDone: { } done } && IsCounted(block)
        ? [new TextSpan(ReplyText.Box(done) + " "), .. block.Spans] : block.Spans;

    /// <summary>The item's mark is a number.</summary>
    public static bool IsCounted(TextBlock block) => block.Marker is { Length: > 0 } marker && char.IsAsciiDigit(marker[0]);

    private static IReadOnlyList<RowPart> Parts(TextBlock block, bool canPress)
    {
        if (block is not { Kind: TextBlockKind.Table, Table: { Columns.Count: > 0 } table })
        {
            bool isSource = block.Kind is TextBlockKind.Code or TextBlockKind.Table;
            return [Part(0, ReplyText.Shown(Words(block), canPress), string.Empty) with { IsLiteral = isSource, HasLines = isSource }];
        }

        int columns = table.Columns.Count;
        return
        [
            .. table.Rows.Prepend(table.Header).SelectMany((cells, row) => cells.Select((cell, column) =>
                Part(CellId(row, column, columns), ReplyText.Shown(cell.Spans, canPress), column > 0 ? "\t" : row > 0 ? "\n" : string.Empty))),
        ];
    }

    private static RowPart Part(int id, IReadOnlyList<TextSpan> spans, string before)
    {
        List<TextPart> literals = [];
        int at = 0;
        foreach (TextSpan span in spans)
        {
            if (span.Style.HasFlag(SpanStyle.Code))
            {
                literals.Add(new TextPart(at, span.Text.Length));
            }

            at += span.Text.Length;
        }

        return new RowPart(id, ReplyText.Plain(spans), before) { Literals = literals };
    }
}

/// <summary>
/// The text of a tool call, as its view draws it at a width (feature 0048, AC-4): what doesn't fit is cut here, for the view and for the copy alike. All of a closed row is
/// what it draws; an opened one has every line it holds too (AC-4d).
/// </summary>
internal static class CallTexts
{
    public const int Name = 0;
    public const int Target = 1;
    public const int Network = 2;
    public const int Status = 3;

    /// <summary>What was allowed or refused for the user, and the sites (feature 0046).</summary>
    public const int Answer = 4;
    public const int AnswerSites = 5;
    public const int Tail = 6;

    /// <summary>What Saffron adds under a command's own last lines (feature 0051, AC-26).</summary>
    public const int Note = 8;

    /// <summary>What a check of several projects covered, and what it didn't (feature 0051, AC-20).</summary>
    public const int Covered = 9;
    public const int NotCovered = 10;
    public const int Source = 11;
    public const int Registries = 12;

    /// <summary>From here on a part comes and goes as the row opens and closes (<see cref="RowPart.ComesAndGoes"/>).</summary>
    public const int AllowedBy = 14;
    public const int Input = 15;
    public const int Result = 16;

    /// <summary>All of what Saffron said of a command it didn't run.</summary>
    public const int Reason = 17;

    /// <summary>What of it only the user is told.</summary>
    public const int ReasonApart = 15;

    /// <summary>What stands under the box of an opened output, after any line of it, and before <see cref="TextPlace.End"/>.</summary>
    public const int Foot = int.MaxValue - 1;

    /// <summary>The first line of an output that was shown first; the ones before it leave the numbers free, for lines a later text has before these.</summary>
    public const int FirstLine = 1 << 24;

    private const string Beside = "  ";
    private const string Under = "\n";

    /// <summary>The room for a call's line in a list so wide.</summary>
    public static double LineRoom(double width) => Math.Max(0, width - (2 * (Metrics.Transcript.PaddingHorizontal + Metrics.ToolBox.SideInset)));

    /// <summary>The room for its command or path. The link to the terminal takes some only where it always shows; elsewhere it comes over the end.</summary>
    public static double TargetRoom(ToolCallRow row, double width) =>
        LineRoom(width) - row.NameWidth - row.StatusWidth - (row.KeepsTerminal ? row.TerminalWidth + Metrics.ToolBox.ColumnGap : 0) - row.NetworkWidth - (2 * Metrics.ToolBox.ColumnGap);

    /// <summary>The room for the lines behind the rule.</summary>
    public static double TailRoom(double width) => UnderRoom(width) - Metrics.ToolBox.TailRule - Metrics.ToolBox.TailRuleGap;

    /// <summary>The room for the lines under those.</summary>
    public static double UnderRoom(double width) => LineRoom(width) - Metrics.ToolBox.TailIndent;

    public static string NameOf(ToolCallRow row) => DrawnCells.CutEnd(row.ShownTool, Cells(row.NameWidth, Metrics.ToolBox.TargetFontSize));

    /// <summary>
    /// A path is cut in its middle, and then at its start, so that its file's name stays; a command at its end; what a search looked for at its end, with where it looked whole
    /// after it (DQ-512).
    /// </summary>
    public static string TargetOf(ToolCallRow row, double width) => TargetAndWhere(row, width).Target;

    /// <summary>With the target as it is drawn, from where on it says where a search looked.</summary>
    public static (string Target, int SearchedAt) TargetAndWhere(ToolCallRow row, double width) =>
        TargetOf(row.ShownTarget, row.Search, IsPath(row), width <= 0 ? 0 : Cells(Math.Max(1, TargetRoom(row, width)), Metrics.ToolBox.TargetFontSize));

    public static string TailOf(string line, double width) => DrawnCells.CutEnd(line, Cells(TailRoom(width), Metrics.ToolBox.StatusFontSize));

    public static string UnderOf(string line, double width) => DrawnCells.CutEnd(line, Cells(UnderRoom(width), Metrics.ToolBox.StatusFontSize));

    public static RowText Of(ToolCallRow row, double width)
    {
        // What the row says now; the cutting can wait for whoever needs it.
        (string tool, double nameWidth, string target, SearchShown? search, bool isPath) = (row.ShownTool, row.NameWidth, row.ShownTarget, row.Search, IsPath(row));
        double room = width <= 0 ? 0 : Math.Max(1, TargetRoom(row, width));
        (bool network, string status, IReadOnlyList<string> tail, string source, IReadOnlyList<string> registries) = (row.Network, row.StatusText, row.TailLines, row.SourceLine, row.RegistryLines);
        (string whyFirst, string whySecond, string reason) = (row.WhyFirst, row.WhySecond, row.OpenReason ?? string.Empty);
        string note = row.Note ?? string.Empty;
        (string covered, string notCovered) = (row.CoveredText, row.NotCoveredText);
        string apart = row.OpenApart ?? string.Empty;
        (string answer, string answerSites) = (row.AnswerLine, row.AnswerSites);
        OpenedOutput? boxes = row.HasBoxes ? row.Boxes : null;
        string allowedBy = boxes is null ? string.Empty : row.AllowedBy;
        OutputLine[] lines = row.ShowsLines ? [.. row.OutputRows.Rows] : [];
        bool hasFoot = row.HasFoot;
        int first = row.FirstLinePart;
        bool holdsCodes = row.Run is { HoldsCodes: true };
        return new RowText(RowShape.Call, () =>
        {
            List<RowPart> parts =
            [
                Line(Name, DrawnCells.CutEnd(tool, Cells(nameWidth, Metrics.ToolBox.TargetFontSize)), string.Empty),
                Line(Target, TargetOf(target, search, isPath, Cells(room, Metrics.ToolBox.TargetFontSize)).Target, Beside) with { MayHoldCodes = holdsCodes },
            ];
            if (network)
            {
                parts.Add(Line(Network, RunSentences.NetworkLabel, Beside));
            }

            parts.Add(Line(Status, status, Beside));
            if (answer.Length > 0)
            {
                // A model's words: what looks like a code in them is Saffron's, for a character that doesn't show.
                parts.Add(UnderLine(Answer, answer) with { IsLiteral = false, MayHoldCodes = true });
            }

            if (answerSites.Length > 0)
            {
                parts.Add(UnderLine(AnswerSites, answerSites) with { IsLiteral = false });
            }

            parts.AddRange(tail.Select((line, index) => UnderLine(Tail + index, TailOf(line, width))));
            if (whyFirst.Length > 0)
            {
                parts.Add(UnderLine(Tail, whyFirst) with { IsLiteral = false });
            }

            if (whySecond.Length > 0)
            {
                parts.Add(UnderLine(Tail + 1, whySecond) with { IsLiteral = false, MayHoldCodes = true });
            }

            if (note.Length > 0)
            {
                parts.Add(UnderLine(Note, note) with { IsLiteral = false });
            }

            if (covered.Length > 0)
            {
                parts.Add(UnderLine(Covered, covered) with { IsLiteral = false, HasLines = true });
            }

            if (notCovered.Length > 0)
            {
                parts.Add(UnderLine(NotCovered, notCovered) with { IsLiteral = false, HasLines = true });
            }

            if (source.Length > 0)
            {
                parts.Add(UnderLine(Source, UnderOf(source, width)));
            }

            parts.AddRange(registries.Select((line, index) => UnderLine(Registries + index, UnderOf(line, width))));
            if (allowedBy.Length > 0)
            {
                parts.Add(UnderLine(AllowedBy, allowedBy) with { IsLiteral = false, ComesAndGoes = true });
            }

            if (boxes is { Input: { } input, Result: { } result })
            {
                parts.Add(UnderLine(Input, input.Text) with { HasLines = true, ComesAndGoes = true });
                parts.Add(UnderLine(Result, result.Text) with { HasLines = true, ComesAndGoes = true });
            }

            if (reason.Length > 0)
            {
                parts.Add(UnderLine(Reason, reason) with { IsLiteral = false, HasLines = true, ComesAndGoes = true, MayHoldCodes = true });
            }

            if (apart.Length > 0)
            {
                parts.Add(UnderLine(ReasonApart, apart) with { IsLiteral = false, HasLines = true, ComesAndGoes = true, MayHoldCodes = true });
            }

            parts.AddRange(lines.Select((line, index) => UnderLine(first + index, line.Text) with { ComesAndGoes = true }));
            if (hasFoot)
            {
                parts.Add(UnderLine(Foot, RunSentences.OutputCut) with { IsLiteral = false, ComesAndGoes = true });
            }

            return parts;
        });
    }

    /// <summary>A file call's target is a path, but for a search's: what was looked for, and where.</summary>
    public static bool IsPath(ToolCallRow row) => row.Kind == ToolKind.File && row.Search is null;

    private static (string Target, int SearchedAt) TargetOf(string target, SearchShown? search, bool isPath, double cells)
    {
        if (search is null)
        {
            return (TargetOf(target, isPath, cells), int.MaxValue);
        }

        string end = target[(search.Pattern.Length + search.Filter.Length)..];
        double filterRoom = cells - DrawnCells.Of(end) - Math.Min(Metrics.ToolBox.LeastPattern, DrawnCells.Of(search.Pattern));
        string where = (cells <= 0 || filterRoom < 1 ? search.Filter : DrawnCells.CutMiddle(search.Filter, filterRoom)) + end;
        double room = cells - DrawnCells.Of(where);
        if (cells <= 0 || room < 1)
        {
            // No width yet, or none for both: what fits of it all.
            return (cells <= 0 ? target : DrawnCells.CutEnd(target, cells), search.Pattern.Length);
        }

        string pattern = DrawnCells.CutEnd(search.Pattern, room);
        return (pattern + where, pattern.Length);
    }

    private static string TargetOf(string target, bool isPath, double cells)
    {
        string shown = ToolTargets.Cut(target, isPath ? ToolKind.File : ToolKind.Other, (int)cells);
        return isPath ? DrawnCells.CutStart(shown, cells) : DrawnCells.CutEnd(shown, cells);
    }

    private static double Cells(double width, double fontSize) => ToolTargets.CharactersThatFit(Math.Floor(width), fontSize);

    private static RowPart Line(int id, string text, string before) => new(id, text, before) { IsLiteral = true, IsOfLine = true };

    private static RowPart UnderLine(int id, string text) => new(id, text, Under, Beside) { IsLiteral = true };
}
