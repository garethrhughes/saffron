using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;
using Saffron.UI.Design;

namespace Saffron.UI.Changes;

/// <summary>
/// One row of the file list (Main.dc.html lines 198 to 200): a mark and a path (a rename's two, DQ-65), or, as the last
/// row of a list cut at the file bound, the count of files not listed (DQ-66).
/// </summary>
public sealed partial class ChangedFileRow : ObservableObject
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
}

/// <summary>What one line of the diff area is.</summary>
public enum DiffRowKind
{
    /// <summary>"@@ path": a file's first line (Main.dc.html line 203).</summary>
    FileHeader,

    /// <summary>A later hunk: a dashed divider naming its first new line, "Line 214" (DQ-69).</summary>
    Hunk,
    Context,
    Added,
    Removed,

    /// <summary>A sentence: why a file is not rendered, a missing final newline, what was cut.</summary>
    Note,
}

/// <summary>What a run of a line is drawn as: its text, a hidden character's code point in a warn tag (DQ-74), or a literal in mono inside a sentence (DQ-68).</summary>
public enum DiffRunKind
{
    Text,
    Tag,
    Code,
}

/// <summary>A run of a line that is not drawn as one piece of text.</summary>
public sealed record DiffRun(string Text, DiffRunKind Kind);

/// <summary>One line of the diff area, ready to draw: built off the UI thread and never changed.</summary>
public sealed class DiffLineRow
{
    private const string HeaderMarker = "@@ ";
    private const string AddedMarker = "+ ";
    private const string RemovedMarker = "- ";
    private const string ContextMarker = "  ";
    private const char Replacement = '\uFFFD';

    private DiffLineRow(DiffRowKind kind, string text, string name, IReadOnlyList<DiffRun>? runs = null, double width = 0)
    {
        Kind = kind;
        Text = text;
        AccessibleName = name;
        Runs = runs;
        Width = width;
    }

    public DiffRowKind Kind { get; }

    /// <summary>The line as the frame writes it: its marker, a space, then the text. A divider's words; a note's sentence.</summary>
    public string Text { get; }

    public string AccessibleName { get; }

    /// <summary>The line in runs when it is not one piece of text: a hidden character's tag, a sentence's literal. Null otherwise.</summary>
    public IReadOnlyList<DiffRun>? Runs { get; }

    /// <summary>How wide the line draws in Geist Mono, its padding included (DQ-70): the diff scrolls sideways through the widest. 0 for a sentence or a divider.</summary>
    public double Width { get; }

    public static DiffLineRow FileHeader(string path)
    {
        string text = HeaderMarker + path;
        return new(DiffRowKind.FileHeader, text, ChangesSentences.LineName(DiffRowKind.FileHeader, path), width: Metrics.DiffPanel.DiffWidthOf(DisplayColumns.Of(text), tags: 0));
    }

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
            return new DiffLineRow(DiffRowKind.Hunk, divider, divider);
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
