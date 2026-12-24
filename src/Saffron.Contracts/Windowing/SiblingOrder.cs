namespace Saffron.Contracts.Windowing;

/// <summary>
/// Asks a view's platform handler to put its native view before <paramref name="next"/>'s among the views of their layout, or last: a screen reader reads
/// them in that order, whatever place they are drawn at (feature 0041, AC-14; the rows of a list). Sent with <c>IElementHandler.Invoke</c>, as neither side sees the other's types.
/// </summary>
/// <param name="next">The cross-platform view, which has a handler of the same platform; null for the end.</param>
public sealed class SiblingOrder(object? next)
{
    public const string Command = "SaffronSiblingOrder";

    public object? Next { get; } = next;
}
