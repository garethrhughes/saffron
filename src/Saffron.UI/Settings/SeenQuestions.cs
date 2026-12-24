using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>All that the page says of one content of a project's file: its digest, and every statement, as one can become another while the file stays the same.</summary>
internal sealed class ShownQuestion(ConnectionQuestion question)
{
    private readonly string _digest = question.Digest;
    private readonly bool _isChanged = question.IsChanged;
    private readonly bool _isCompared = question.ComparedWithYours;
    private readonly IReadOnlyList<string> _removed = question.Removed;

    public IReadOnlyList<QuestionLine> Lines { get; } = ConnectionQuestionLines.Of(question);

    public bool IsSameAs(ShownQuestion? other) =>
        other is not null && _digest == other._digest && _isChanged == other._isChanged && _isCompared == other._isCompared && _removed.SequenceEqual(other._removed) && Lines.SequenceEqual(other.Lines);
}

/// <summary>
/// What the user could answer last of each project's file, while the page is on screen (feature 0040). Another question than that is withheld until they ask
/// to see it, whatever came in between: a press on its way was meant for what stood there before.
/// </summary>
internal sealed class SeenQuestions
{
    private readonly Dictionary<string, (ShownQuestion Question, int Changes, bool WasShown)> _seen = new(StringComparer.Ordinal);

    /// <summary>A question is about to be drawn. Gives back how many times it has changed since the user could answer it; with none it can be answered.</summary>
    /// <param name="byItself">Not by a press of the user's, nor with the page as it opens: one never seen before is new then too.</param>
    public int Changes(string projectId, ShownQuestion question, bool byItself)
    {
        int changes = !_seen.TryGetValue(projectId, out (ShownQuestion Question, int Changes, bool WasShown) last) ? (byItself ? 1 : 0)
            : question.IsSameAs(last.Question) ? last.Changes
            : last.Changes + 1;
        _seen[projectId] = (question, changes, last.WasShown || changes == 0);
        return changes;
    }

    /// <summary>The user could answer one of its questions before, so there is something it is new since.</summary>
    public bool WasShown(string projectId) => _seen.TryGetValue(projectId, out (ShownQuestion Question, int Changes, bool WasShown) last) && last.WasShown;

    /// <summary>The user asked to see it.</summary>
    public void Looked(string projectId) => _seen[projectId] = (_seen[projectId].Question, 0, true);

    /// <summary>The page left the screen: only what is still open on it is remembered.</summary>
    public void KeepOnly(string? projectId)
    {
        foreach (string other in _seen.Keys.Where(each => each != projectId).ToArray())
        {
            _seen.Remove(other);
        }
    }
}
