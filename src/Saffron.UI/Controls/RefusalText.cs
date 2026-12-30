namespace Saffron.UI.Controls;

/// <summary>
/// Why something was not done, in the parts CommitMessages draws (DQ-277 to DQ-279, DQ-285): what happened, the setting at fault, what to do, and the rest behind
/// Why. A short refusal is the first part alone (DQ-220).
/// </summary>
/// <param name="IsWarning">The user may well have meant it: the warn triangle in place of the danger cross (DQ-278).</param>
public sealed record RefusalText(string What, IReadOnlyList<DialogRun> Do, string Why = "", bool IsWarning = false)
{
    public RefusalText(string what, string todo = "", string why = "", bool isWarning = false)
        : this(what, todo.Length == 0 ? [] : [new DialogRun(todo)], why, isWarning)
    {
    }

    /// <summary>The git setting at fault, by its name and never by what it says; empty: the sentence names it, or there is none.</summary>
    public string Setting { get; init; } = string.Empty;

    /// <summary>The fact that matters most, at 600 right after what happened (DQ-440); empty: there is none.</summary>
    public string Strong { get; init; } = string.Empty;

    /// <summary>The rest as points under it, all in view (DQ-440).</summary>
    public IReadOnlyList<string> Points { get; init; } = [];

    public string DoText => string.Concat(Do.Select(run => run.Text));

    /// <summary>What a screen reader is told: all but what is folded, which it can open.</summary>
    public string Line => string.Join(' ', new[] { What, Strong }.Concat(Points).Append(Setting).Append(DoText).Where(part => part.Length > 0));

    /// <summary>Its name alone: a sentence can hold git's own words, which a log must never hold.</summary>
    public override string ToString() => nameof(RefusalText);
}
