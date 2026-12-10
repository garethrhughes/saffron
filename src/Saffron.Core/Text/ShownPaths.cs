namespace Saffron.Core.Text;

/// <summary>
/// A path someone else chose, made safe to show or log (feature 0017; infosec L-2 and L-3): every hidden character drawn
/// as U+FFFD by the one rule (<see cref="HiddenCharacters"/>), and a path over the bound cut in its middle around one
/// ellipsis, so its first folder and its file's name both stay, as the diff cuts a path (R-050, infosec F-7).
/// </summary>
public static class ShownPaths
{
    /// <summary>The longest path shown or logged by default, in UTF-16 units, the ellipsis included.</summary>
    public const int MostCharacters = 120;

    private const string Ellipsis = "…";

    /// <summary><paramref name="path"/> with hidden characters drawn visibly, cut in its middle to <paramref name="mostCharacters"/>.</summary>
    public static string Of(string path, int mostCharacters = MostCharacters) => CutInMiddle(HiddenCharacters.Replace(path), mostCharacters);

    /// <summary>
    /// <paramref name="safe"/>, already safe to draw, whole when it fits; otherwise its start and its end around one
    /// ellipsis, <paramref name="mostCharacters"/> long at most, never between the halves of a surrogate pair.
    /// </summary>
    internal static string CutInMiddle(string safe, int mostCharacters)
    {
        ArgumentNullException.ThrowIfNull(safe);
        if (safe.Length <= mostCharacters)
        {
            return safe;
        }

        int head = (mostCharacters - Ellipsis.Length) / 2;
        int tail = safe.Length - (mostCharacters - Ellipsis.Length - head);
        if (head > 0 && char.IsHighSurrogate(safe[head - 1]))
        {
            head--;
        }

        if (tail < safe.Length && char.IsLowSurrogate(safe[tail]))
        {
            tail++;
        }

        return string.Concat(safe.AsSpan(0, head), Ellipsis, safe.AsSpan(tail));
    }
}
