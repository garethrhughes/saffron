using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;

namespace Saffron.UI.Changes;

/// <summary>
/// One row of the file list (Main.dc.html lines 198 to 200): a mark and a path (a rename's two, DQ-65), or, as the last
/// row of a list cut at the file bound, the count of files not listed (DQ-66).
/// </summary>
public sealed partial class ChangedFileRow : TextRow
{
    public ChangedFileRow(ChangedFile file, Action<ChangedFileRow> select)
    {
        ArgumentNullException.ThrowIfNull(file);
        Id = file.Id;
        Kind = file.Kind;
        Path = file.Path;
        Text = file is { Kind: ChangeKind.Renamed, OldPath: { } oldPath } ? ChangesSentences.RenamedPath(oldPath, file.Path) : file.Path;
        Mark = ChangesSentences.Mark(file.Kind);
        AccessibleName = ChangesSentences.FileName(file.Kind, file.Path, file.OldPath);
        SelectCommand = new RelayCommand(() => select(this));
    }

    /// <summary>The "and 312 more files" row: it opens nothing and is never selected.</summary>
    public ChangedFileRow(int moreFiles)
    {
        IsMore = true;
        Id = string.Empty;
        Path = string.Empty;
        Mark = string.Empty;
        Text = ChangesSentences.MoreFiles(moreFiles);
        AccessibleName = Text;
        SelectCommand = new RelayCommand(static () => { });
    }

    /// <summary>Opaque: handed back to the service to open the file, never read.</summary>
    public string Id { get; }

    public ChangeKind Kind { get; }

    public string Path { get; }

    /// <summary>What the row draws after its mark: the path, a rename's <c>dir/{old → new}</c>, or the count.</summary>
    public string Text { get; }

    public string Mark { get; }

    public bool IsMore { get; }

    public string AccessibleName { get; }

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Its mark, and then its path: the parts of what is copied of it (feature 0048, AC-18).</summary>
    internal const int MarkPart = 0;

    /// <inheritdoc cref="MarkPart"/>
    internal const int PathPart = 1;

    internal override bool HasText => true;

    // The path is cut here to its room in the list, so that what is copied is what is drawn.
    internal override RowText? TextAt(double width) => new(RowShape.Line, () =>
    {
        double cells = width <= 0 ? double.PositiveInfinity : ToolTargets.CharactersThatFit(Math.Max(1, width - Metrics.DiffPanel.FileRowMargin.HorizontalThickness
            - Metrics.DiffPanel.FileRowPadding.HorizontalThickness - Metrics.DiffPanel.FileMarkWidth - Metrics.DiffPanel.FileRowGap), Metrics.DiffPanel.FilePathSize);
        return IsMore ? [new RowPart(PathPart, Text)]
            : [new RowPart(MarkPart, Mark) { IsOfLine = true }, new RowPart(PathPart, DrawnCells.CutMiddle(Text, cells), SaidParts.Beside) { IsOfLine = true, IsLiteral = true, IsCode = true }];
    });

    public override string ToString() => nameof(ChangedFileRow);
}

/// <summary>What one line of the diff area is.</summary>
public enum DiffRowKind
{
    /// <summary>A file's own row, above its lines (feature 0050, AC-13): <see cref="DiffFileRow"/>.</summary>
    FileHeader,

    /// <summary>A later hunk: a dashed divider naming its first new line, "Line 214" (DQ-69).</summary>
    Hunk,
    Context,
    Added,
    Removed,

    /// <summary>A sentence: why a file is not rendered, a missing final newline, what was cut.</summary>
    Note,

    /// <summary>The empty line's worth above a file's lines and under them.</summary>
    Space,

    /// <summary>Where the lines of a file that isn't read yet will stand, about as high as they will be: it says that they aren't there.</summary>
    Pending,

    /// <summary>In place of the lines of a file that couldn't be read, with Try again.</summary>
    Failed,
}

/// <summary>What a run of a line is drawn as: its text, a hidden character's code point in a warn tag (DQ-74), or a literal in mono inside a sentence (DQ-68).</summary>
public enum DiffRunKind
{
    Text,
    Tag,
    Code,
}

/// <summary>A run of a line that is not drawn as one piece of text.</summary>
public sealed record DiffRun(string Text, DiffRunKind Kind)
{
    /// <summary>Never its text: a log must not hold it.</summary>
    public override string ToString() => nameof(DiffRun);
}

/// <summary>One line of the diff area, ready to draw: built off the UI thread and never changed.</summary>
public class DiffLineRow : TextRow
{
    private const string AddedMarker = "+ ";
    private const string RemovedMarker = "- ";
    private const string ContextMarker = "  ";
    private const char Replacement = '\uFFFD';

    // Of a divider: what a copy has for it.
    private string? _gap;

    private protected DiffLineRow(DiffRowKind kind, string text, string name, IReadOnlyList<DiffRun>? runs = null, double width = 0)
    {
        Kind = kind;
        Text = text;
        AccessibleName = name;
        Runs = runs;
        Width = width;
    }

    /// <summary>How many letters stand before the line's own, and are neither selected nor copied: its marker (feature 0048, AC-24).</summary>
    internal int Marker => Kind switch
    {
        DiffRowKind.Added or DiffRowKind.Removed or DiffRowKind.Context => ContextMarker.Length,
        _ => 0,
    };

    // "Line 214" is no text of the file's, and a copy says it in its own way (PassedAs); and of what isn't there the file's header says so (AC-13f).
    internal override bool HasText => Kind is not (DiffRowKind.Hunk or DiffRowKind.Space or DiffRowKind.Pending or DiffRowKind.Failed);

    /// <summary>An empty line there would look like code that is all there (DQ-491).</summary>
    internal override string? PassedAs => Kind == DiffRowKind.Hunk ? _gap : null;

    // The line as it is drawn: each hidden character as its tag.
    internal override RowText? TextAt(double width) => !HasText ? null : new RowText(RowShape.Line, () => Runs is not { } runs || Kind == DiffRowKind.Note
        ? [new RowPart(0, Text[Marker..]) { IsOfLine = true, IsLiteral = Kind != DiffRowKind.Note, IsCode = true, Literals = LiteralsOf(Runs) }]
        : [.. runs.Select((run, index) => new RowPart(index, index == 0 ? run.Text[Marker..] : run.Text) { IsOfLine = true, IsLiteral = true, IsCode = true, HoldsCodes = run.Kind == DiffRunKind.Tag })]);

    // The names in Geist Mono in a sentence.
    private static List<Contracts.Windowing.TextPart> LiteralsOf(IReadOnlyList<DiffRun>? runs)
    {
        List<Contracts.Windowing.TextPart> literals = [];
        int at = 0;
        foreach (DiffRun run in runs ?? [])
        {
            if (run.Kind == DiffRunKind.Code)
            {
                literals.Add(new Contracts.Windowing.TextPart(at, run.Text.Length));
            }

            at += run.Text.Length;
        }

        return literals;
    }

    /// <summary>Never the line: a log must not hold it.</summary>
    public override string ToString() => nameof(DiffLineRow);

    public DiffRowKind Kind { get; }

    /// <summary>The file it is of; null for the row that says that the list was cut.</summary>
    public DiffFileRow? File { get; internal set; }

    /// <summary>For <see cref="DiffRowKind.Pending"/>: how many lines' height it takes.</summary>
    internal int Lines { get; private init; } = 1;

    /// <summary>The line as the frame writes it: its marker, a space, then the text. A divider's words; a note's sentence.</summary>
    public string Text => Kind == DiffRowKind.Pending && File is { State: DiffFileState.Reading } ? ChangesSentences.ReadingFile : field;

    public virtual string AccessibleName => Kind == DiffRowKind.Pending ? Text : field;

    /// <summary>The line in runs when it is not one piece of text: a hidden character's tag, a sentence's literal. Null otherwise.</summary>
    public IReadOnlyList<DiffRun>? Runs { get; }

    /// <summary>How wide the line draws in Geist Mono, its padding included (DQ-70): the diff scrolls sideways through the widest. 0 for a sentence or a divider.</summary>
    public double Width { get; }

    internal static DiffLineRow Space(DiffFileRow file) => new(DiffRowKind.Space, string.Empty, string.Empty) { File = file, DrawsNothing = true };

    internal static DiffLineRow Pending(DiffFileRow file, int lines) => new(DiffRowKind.Pending, ChangesSentences.NotReadYet, ChangesSentences.NotReadYet) { File = file, Lines = lines };

    internal static DiffLineRow Failed(DiffFileRow file) => new(DiffRowKind.Failed, ChangesSentences.Unreadable, ChangesSentences.Unreadable) { File = file };

    public static DiffLineRow Note(string sentence) => new(DiffRowKind.Note, sentence, ChangesSentences.LineName(DiffRowKind.Note, sentence));

    /// <summary>A sentence with a literal in it (DQ-68: "A link, now to <c>../shared/config.json</c>.").</summary>
    public static DiffLineRow Note(IReadOnlyList<DiffRun> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        string sentence = string.Concat(runs.Select(run => run.Text));
        return new(DiffRowKind.Note, sentence, ChangesSentences.LineName(DiffRowKind.Note, sentence), runs);
    }

    /// <summary>
    /// A line the service sent. Its text is already safe to draw (section 9.1); each hidden character in it stands as
    /// one U+FFFD that becomes its code point's tag (DQ-74). A hunk past the first is its divider (DQ-69).
    /// </summary>
    public static DiffLineRow From(DiffLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind == DiffLineKind.Hunk)
        {
            string divider = line.NewNumber is { } first ? ChangesSentences.LineDivider(first) : line.Text;
            return new DiffLineRow(DiffRowKind.Hunk, divider, divider) { _gap = line.NewNumber is { } number ? ChangesSentences.CopiedGap(number) : line.Text };
        }

        (DiffRowKind kind, string marker) = line.Kind switch
        {
            DiffLineKind.Added => (DiffRowKind.Added, AddedMarker),
            DiffLineKind.Removed => (DiffRowKind.Removed, RemovedMarker),
            DiffLineKind.Context => (DiffRowKind.Context, ContextMarker),
            _ => (DiffRowKind.Note, string.Empty),
        };
        if (kind == DiffRowKind.Note)
        {
            return Note(line.Text);
        }

        string text = marker + line.Text;
        IReadOnlyList<HiddenCharacter> hidden = line.Hidden ?? [];
        IReadOnlyList<DiffRun>? runs = hidden.Count == 0 ? null : Tagged(text, marker.Length, hidden);
        string said = hidden.Count == 0 ? line.Text : Said(line.Text, hidden);
        double width = Metrics.DiffPanel.DiffWidthOf(DisplayColumns.Of(text), hidden.Count);
        return new DiffLineRow(kind, text, ChangesSentences.LineName(kind, said), runs, width);
    }

    /// <summary>The text cut at each hidden character, whose U+FFFD gives way to its tag.</summary>
    private static List<DiffRun> Tagged(string text, int offset, IReadOnlyList<HiddenCharacter> hidden)
    {
        List<DiffRun> runs = [];
        int start = 0;
        foreach (HiddenCharacter character in hidden.OrderBy(character => character.Index))
        {
            int at = offset + character.Index;
            if (at < start || at >= text.Length || text[at] != Replacement)
            {
                // Not where the service said: drawn as it stands, never moved.
                continue;
            }

            if (at > start)
            {
                runs.Add(new DiffRun(text[start..at], DiffRunKind.Text));
            }

            runs.Add(new DiffRun(ChangesSentences.CodePoint(character.CodePoint), DiffRunKind.Tag));
            start = at + 1;
        }

        if (start < text.Length)
        {
            runs.Add(new DiffRun(text[start..], DiffRunKind.Text));
        }

        return runs;
    }

    /// <summary>The line as a screen reader says it: each tag's code point in its place.</summary>
    private static string Said(string text, IReadOnlyList<HiddenCharacter> hidden)
    {
        System.Text.StringBuilder said = new(text);
        foreach (HiddenCharacter character in hidden.OrderByDescending(character => character.Index))
        {
            if (character.Index < said.Length && said[character.Index] == Replacement)
            {
                said.Remove(character.Index, 1).Insert(character.Index, " " + ChangesSentences.CodePoint(character.CodePoint));
            }
        }

        return said.ToString();
    }
}

/// <summary>What there is of a file in the long view. A folded one says that first, whatever this is.</summary>
public enum DiffFileState
{
    /// <summary>Nobody was near it yet, or its lines were let go again.</summary>
    NotRead,
    Reading,

    /// <summary>Its length is known, and nothing else was read: it is folded.</summary>
    Counted,

    /// <summary>All of its lines are there, or the sentence that says why it has none. Only then is any of them drawn.</summary>
    Read,
    Failed,
}

/// <summary>
/// A file's header in the long view (feature 0050, AC-13; ChangesWindow): what happened to the file, its path, and what of it isn't shown under it. It knows its own lines and
/// where in the list it stands. Changed on the UI thread only.
/// </summary>
public sealed partial class DiffFileRow : DiffLineRow
{
    /// <summary>Its path, and then what a copy leaves out of it: the parts of what is copied.</summary>
    internal const int PathPart = 0;
    private const int MissingPart = 1;

    /// <summary>How high a file is before anything is known of it, in lines.</summary>
    private const int UnknownLines = 10;

    public DiffFileRow(ChangedFile file, int ordinal, Action<DiffFileRow> toggle, Action<DiffFileRow> retry)
        : base(DiffRowKind.FileHeader, file.Path, string.Empty)
    {
        ArgumentNullException.ThrowIfNull(file);
        File = this;
        Id = file.Id;
        Change = file.Kind;
        Path = file.Path;
        Shown = file is { Kind: ChangeKind.Renamed, OldPath: { } oldPath } ? ChangesSentences.RenamedPath(oldPath, file.Path) : file.Path;
        Mark = ChangesSentences.Mark(file.Kind);
        _name = ChangesSentences.FileName(file.Kind, file.Path, file.OldPath);
        Ordinal = ordinal;
        IsFolded = file.Kind == ChangeKind.Deleted;
        ToggleCommand = new RelayCommand(() => toggle(this));
        RetryCommand = new RelayCommand(() => retry(this));
    }

    private readonly string _name;

    /// <summary>Opaque: handed back to the service to open the file, never read. It names the two snapshots the list is of.</summary>
    public string Id { get; }

    public ChangeKind Change { get; }

    public string Path { get; }

    /// <summary>The path as it is drawn: a rename's names both.</summary>
    public string Shown { get; }

    public string Mark { get; }

    /// <summary>Which file of the list it is.</summary>
    public int Ordinal { get; }

    public IRelayCommand ToggleCommand { get; }

    /// <summary>Try again, on a file that couldn't be read.</summary>
    public IRelayCommand RetryCommand { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Says), nameof(AccessibleName))]
    public partial DiffFileState State { get; internal set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Says), nameof(AccessibleName))]
    public partial bool IsFolded { get; internal set; }

    /// <summary>How many lines the change has; null until that is known. With <see cref="IsAtLeast"/>, there are more.</summary>
    internal int? Length { get; set; }

    internal bool IsAtLeast { get; set; }

    /// <summary>Where it stands among all the rows, and how many are its own, itself included.</summary>
    internal int First { get; set; }

    internal int Count { get; set; } = 1;

    /// <summary>Its lines, once they are read; kept while it is folded.</summary>
    internal IReadOnlyList<DiffLineRow> Body { get; set; } = [];

    /// <summary>The widest of them.</summary>
    internal double BodyWidth { get; set; }

    /// <summary>What stands after the path: that it is folded and how much that hides, that it is deleted, that it couldn't be read. Empty for a file whose lines are there.</summary>
    public string Says => ChangesSentences.HeaderSays(Change, State, IsFolded, Length, IsAtLeast);

    public override string AccessibleName => ChangesSentences.HeaderName(_name, State, IsFolded, Length, IsAtLeast);

    /// <summary>What stands under it now.</summary>
    internal IReadOnlyList<DiffLineRow> Under => IsFolded ? []
        : State == DiffFileState.Read ? Body
        : State == DiffFileState.Failed ? [Failed(this)]
        : [Pending(this, Length ?? UnknownLines)];

    /// <summary>Some of it isn't in a copy that goes over it: what is folded and what isn't read.</summary>
    internal override bool LeavesOut => IsFolded ? Length != 0 : State != DiffFileState.Read;

    // What it says of its lines changes as they are read and folded.
    internal override bool IsTextFixed => false;

    internal override RowText? TextAt(double width)
    {
        string missing = LeavesOut ? ChangesSentences.LeftOutOfCopy(State, IsFolded, Length, IsAtLeast) : string.Empty;
        return new RowText(RowShape.Line, () =>
        {
            RowPart path = new(PathPart, Path) { IsOfLine = true, IsLiteral = true, IsCode = true };
            return missing.Length == 0 ? [path] : [path, new RowPart(MissingPart, missing, "\n") { IsCode = true, ComesAndGoes = true, SaysWhatIsLeftOut = true }];
        })
        {
            BeginsAnew = true,
        };
    }

    public override string ToString() => nameof(DiffFileRow);
}

/// <summary>A place in the long view: a file, the row under its header (0 for the header itself) and how much of that row is above the view.</summary>
public readonly record struct DiffPlace(string Path, int Row, double Over)
{
    /// <summary>Never the path: a log must not hold it.</summary>
    public override string ToString() => nameof(DiffPlace);
}

/// <summary>How many monospace columns a line takes: a wide East Asian character or an emoji takes two.</summary>
public static class DisplayColumns
{
    public static int Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int columns = 0;
        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            columns += IsWide(rune.Value) ? 2 : 1;
        }

        return columns;
    }

    private static bool IsWide(int value) => value
        is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xAC00 and <= 0xD7A3) or (>= 0xF900 and <= 0xFAFF)
        or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFF60) or (>= 0xFFE0 and <= 0xFFE6) or (>= 0x1F300 and <= 0x1F64F)
        or (>= 0x1F900 and <= 0x1F9FF) or (>= 0x20000 and <= 0x3FFFD);
}
