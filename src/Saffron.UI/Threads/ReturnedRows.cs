using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>The words of a returned block (feature 0008, section 6). No frame draws them: PLACEHOLDER, DQ-86.</summary>
public static class ReturnedSentences
{
    /// <summary>The block's eyebrow.</summary>
    public const string Title = "Returned";

    /// <summary>The line drawn where Saffron asked the agent again.</summary>
    public const string AskedAgain = "Asked again: the reply did not match the declared fields.";
}

/// <summary>One declared field and its value as lines, as Core shaped them.</summary>
public sealed class ReturnedFieldRow(ReturnedField field)
{
    public string Name { get; } = field.Name;

    public ReturnedValueKind Kind { get; } = field.Kind;

    public IReadOnlyList<string> Lines { get; } = field.Lines;

    /// <summary>"files: src/a.cs, b.md".</summary>
    public string AccessibleName => $"{Name}: {string.Join(", ", Lines)}";
}

/// <summary>
/// PLACEHOLDER (feature 0008, DQ-86): what an agent's step returned, under its message: each declared field in
/// declaration order, its name then its value.
/// </summary>
public sealed class ReturnedRow(ReturnedItem item) : TranscriptRow(item.Seq)
{
    public string Title { get; } = ReturnedSentences.Title;

    public IReadOnlyList<ReturnedFieldRow> Fields { get; } = [.. item.Fields.Select(field => new ReturnedFieldRow(field))];

    /// <summary>The block is read as one: "Returned. summary: Done. tests: passed."</summary>
    public string AccessibleName => Title + ". " + string.Join(". ", Fields.Select(shown => shown.AccessibleName.TrimEnd('.'))) + ".";
}

/// <summary>PLACEHOLDER (feature 0008, DQ-86): Saffron asked the agent again; drawn in place of the message it sent.</summary>
public sealed class AskedAgainRow(long seq) : TranscriptRow(seq)
{
    public string Text { get; } = ReturnedSentences.AskedAgain;
}
