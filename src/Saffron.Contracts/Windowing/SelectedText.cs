namespace Saffron.Contracts.Windowing;

/// <summary>
/// A label whose text can be part of a selection that runs over many labels (feature 0048). What is selected is kept in the thread's content; the label is told which of
/// its letters are, and only draws them. Neither side sees the other's types: the UI's label is this, and the platform's handler asks it.
/// </summary>
public interface IPartOfSelection
{
    /// <summary>The label doesn't select by itself: what it is in does. Set before its handler is made.</summary>
    bool IsPartOfSelection { get; }

    /// <summary>The letters that are selected; null for none.</summary>
    TextPart? SelectedPart { get; }

    /// <summary>The labels that stand in one line with it, in any order, itself among them or not: what is selected in a line is as high as the highest of them (feature 0047, DQ-466).</summary>
    IReadOnlyList<IPartOfSelection> InItsLine => [];
}

/// <summary>
/// Asks a label's platform handler which letter of its text is nearest to a point in the label's own space: the place between two letters that a press there means, in
/// UTF-16 units and never inside a character. Sent with <c>IElementHandler.Invoke</c>; a handler that doesn't know it leaves <see cref="Letter"/> null.
/// </summary>
public sealed class LetterAtRequest(double x, double y)
{
    public const string Command = "SaffronLetterAt";

    public double X { get; } = x;

    public double Y { get; } = y;

    public int? Letter { get; set; }

    /// <summary>The character the point is on, where there is one: a press between two letters is on one of them. -1 beside the text.</summary>
    public int On { get; set; } = -1;
}

/// <summary>Asks a label's platform handler where the place before a letter is drawn, in the label's own space: a thin box as high as its line.</summary>
public sealed class LetterPlaceRequest(int letter)
{
    public const string Command = "SaffronLetterPlace";

    public int Letter { get; } = letter;

    public TextPartBox? Place { get; set; }
}

/// <summary>
/// The desktop's primary selection: what is selected, for a middle press (feature 0048, AC-8). Implemented by a head whose desktop has one. Call on the UI thread.
/// </summary>
public interface IPrimarySelection
{
    /// <summary>Puts plain text there: only what the user took themselves, once, as the button or the key comes up.</summary>
    void Take(string text);

    /// <summary>Takes away what this window has there, whichever part of it put it there: that lets go of what it had selected. Another program's stays.</summary>
    void Clear();

    /// <summary>Something else in this window was selected: a field's text, a card's, a terminal's.</summary>
    event Action? TakenInWindow;
}
