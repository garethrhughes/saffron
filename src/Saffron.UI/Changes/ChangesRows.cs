using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Changes;

namespace Saffron.UI.Changes;

/// <summary>
/// One row of the file list (Main.dc.html lines 198 to 200): a mark and a path, or, as the last row of a list cut at
/// the file bound, the count of files not listed.
/// </summary>
public sealed partial class ChangedFileRow : ObservableObject
{
    public ChangedFileRow(ChangedFile file, Action<ChangedFileRow> select)
    {
        ArgumentNullException.ThrowIfNull(file);
        Id = file.Id;
        Kind = file.Kind;
        Path = file.Path;
        Text = file.Path;
        Mark = ChangesSentences.Mark(file.Kind);
        AccessibleName = ChangesSentences.FileName(file.Kind, file.Path);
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

    /// <summary>What the row draws after its mark: the path, or the count.</summary>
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

    /// <summary>A later hunk's header, as git printed it (DQ-69).</summary>
    Hunk,
    Context,
    Added,
    Removed,

    /// <summary>A sentence: why a file is not rendered, a missing final newline, what was cut.</summary>
    Note,
}

/// <summary>One line of the diff area, ready to draw: built off the UI thread and never changed.</summary>
public sealed class DiffLineRow
{
    private const string HeaderMarker = "@@ ";
    private const string AddedMarker = "+ ";
    private const string RemovedMarker = "- ";
    private const string ContextMarker = "  ";

    private DiffLineRow(DiffRowKind kind, string text, string name)
    {
        Kind = kind;
        Text = text;
        AccessibleName = name;
    }

    public DiffRowKind Kind { get; }

    /// <summary>The line as the frame writes it: its marker, a space, then the text.</summary>
    public string Text { get; }

    public string AccessibleName { get; }

    public static DiffLineRow FileHeader(string path) =>
        new(DiffRowKind.FileHeader, HeaderMarker + path, ChangesSentences.LineName(DiffRowKind.FileHeader, path));

    public static DiffLineRow Note(string sentence) => new(DiffRowKind.Note, sentence, ChangesSentences.LineName(DiffRowKind.Note, sentence));

    /// <summary>A line the service sent. Its text is already safe to draw (section 9.1).</summary>
    public static DiffLineRow From(DiffLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        (DiffRowKind kind, string marker) = line.Kind switch
        {
            DiffLineKind.Added => (DiffRowKind.Added, AddedMarker),
            DiffLineKind.Removed => (DiffRowKind.Removed, RemovedMarker),
            DiffLineKind.Context => (DiffRowKind.Context, ContextMarker),
            DiffLineKind.Hunk => (DiffRowKind.Hunk, string.Empty),
            _ => (DiffRowKind.Note, string.Empty),
        };
        return new DiffLineRow(kind, marker + line.Text, ChangesSentences.LineName(kind, line.Text));
    }
}
