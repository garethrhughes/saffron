namespace Saffron.Contracts.Windowing;

/// <summary>
/// Asks a label's platform handler how high each line of its text is at a width, wrapped: a table's column is measured in one go with it, where a label
/// for each cell takes a quarter of a millisecond (feature 0041, AC-10). A line here is what ends at a line break in the text. Sent with
/// <c>IElementHandler.Invoke</c>, as neither side sees the other's types; a handler that doesn't know it leaves <see cref="Heights"/> null.
/// </summary>
public sealed class LineHeightsRequest(double width)
{
    public const string Command = "SaffronLineHeights";

    public double Width { get; } = width;

    public IReadOnlyList<double>? Heights { get; set; }
}
