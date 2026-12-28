using Saffron.UI.Selecting;

namespace Saffron.UI.Controls;

/// <summary>A line of a file, or of a text to read, as a row whose letters can be selected (feature 0048, AC-23 and AC-24): it is copied as it is drawn, its cut marker included.</summary>
internal sealed class FileLineRow(FileLine line) : TextRow
{
    public FileLine Line { get; } = line;

    internal override bool HasText => true;

    internal override RowText? TextAt(double width) => LineTexts.Of(Line.Text, Line.GoesOn, mayHoldCodes: Line.Codes.Count > 0);

    public static VirtualRows<FileLineRow> RowsOf(IReadOnlyList<FileLine> lines)
    {
        VirtualRows<FileLineRow> rows = new();
        rows.Reset([.. lines.Select(static line => new FileLineRow(line))]);
        return rows;
    }

    /// <summary>Never its text: a log must not hold it.</summary>
    public override string ToString() => nameof(FileLineRow);
}
