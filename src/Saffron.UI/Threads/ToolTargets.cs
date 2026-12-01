using Saffron.Contracts.Threads;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// How a tool row's target is cut to its width (DQ-30). A path is cut in the middle, keeping its first folder and its
/// file name, with as many folders before the name as fit: <c>src/…/provider.ts</c>. A command is cut at its end, which
/// the label does. The whole target is the row's tooltip.
/// </summary>
public static class ToolTargets
{
    private const char Separator = '/';
    private const string Elision = "/…/";

    /// <summary>
    /// The target as drawn in <paramref name="maxCharacters"/> characters, or whole when it fits, the width is not
    /// known yet (0), or it is not a path. A path with fewer than two folders is left whole: the label then cuts it at its
    /// start, which keeps the file name.
    /// </summary>
    public static string Cut(string target, ToolKind kind, int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (kind != ToolKind.File || maxCharacters <= 0 || target.Length <= maxCharacters)
        {
            return target;
        }

        bool rooted = target.StartsWith(Separator);
        string[] parts = target.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return target;
        }

        string first = (rooted ? "/" : string.Empty) + parts[0];
        string shortest = first + Elision + parts[^1];
        string best = shortest;
        for (int kept = 2; kept < parts.Length - 1; kept++)
        {
            string candidate = first + Elision + string.Join(Separator, parts[^kept..]);
            if (candidate.Length > maxCharacters)
            {
                break;
            }

            best = candidate;
        }

        return best;
    }

    /// <summary>How many Geist Mono characters of <paramref name="fontSize"/> fit in <paramref name="width"/>.</summary>
    public static int CharactersThatFit(double width, double fontSize) =>
        width <= 0 || fontSize <= 0 ? 0 : (int)Math.Floor((width / (fontSize * Metrics.ToolBox.MonoAdvanceEm)) + 1e-9);
}
