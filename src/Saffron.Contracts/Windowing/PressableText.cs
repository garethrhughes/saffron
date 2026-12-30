namespace Saffron.Contracts.Windowing;

/// <summary>
/// The parts of a label's text that can be pressed, a reply's links (feature 0041, AC-11). The platform's label says where a press or the pointer is, and this says
/// what is there: a character counts only by its place in the text, so no address ever reaches the native label.
/// </summary>
public interface IPressableParts
{
    /// <summary>Which part has the character at <paramref name="index"/> in the label's text; -1 for none.</summary>
    int PartAt(int index);

    /// <summary>A press began and ended on <paramref name="part"/>.</summary>
    void Press(int part);

    /// <summary>The pointer is over <paramref name="part"/>, with no button down; -1 when it is over none, or left the text. Said for every move, also of the same part.</summary>
    void Over(int part);
}

/// <summary>A label that may have such parts. Neither side sees the other's types: the UI's label is this, and the platform's handler asks it.</summary>
public interface IPressableText
{
    /// <summary>Null when nothing in the text can be pressed.</summary>
    IPressableParts? PressableParts { get; }
}

/// <summary>
/// A part that may hold keyboard stops: a scroller that is none itself, as of a reply's table with links in it, which the keyboard passes by while it holds none; or a box
/// or a card that is read by itself and has buttons, whose own ring is not there while one of them has the keyboard.
/// </summary>
public interface IHoldsStops
{
    bool HoldsStops { get; }
}

/// <param name="Start">In the characters of the text.</param>
public readonly record struct TextPart(int Start, int Length);

/// <summary>Where a part is drawn, in the label's own space.</summary>
public readonly record struct TextPartBox(double X, double Y, double Width, double Height);

/// <summary>
/// Asks a label's platform handler where parts of its text are drawn at a width: of each, what is on its first line and what is on its last. Sent with <c>IElementHandler.Invoke</c>, as
/// neither side sees the other's types; a handler that doesn't know it leaves <see cref="Boxes"/> null.
/// </summary>
public sealed class TextPartBoxesRequest(double width, IReadOnlyList<TextPart> parts)
{
    public const string Command = "SaffronTextPartBoxes";

    public double Width { get; } = width;

    public IReadOnlyList<TextPart> Parts { get; } = parts;

    public IReadOnlyList<TextPartBox>? Boxes { get; set; }

    /// <summary>With <see cref="Boxes"/>, what of each is on its last line: the same box for one on a single line.</summary>
    public IReadOnlyList<TextPartBox>? Lasts { get; set; }
}
