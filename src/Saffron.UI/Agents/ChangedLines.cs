namespace Saffron.UI.Agents;

/// <summary>
/// The lines of the Markdown view that are not in the file as saved (DQ-88: a 3 px accent bar beside each). The lines both
/// texts start and end with are set aside first, so one edit costs a pass over the text; what is left between is compared
/// line by line (the longest common subsequence) while it is small, and marked whole when it is not. Each line is read once,
/// into an id (by its hash, with an equality check), and the ids are what is compared, so the cost does not grow with how
/// long the lines are (infosec L-2 of the 2026-12-07 answers).
/// </summary>
public static class ChangedLines
{
    /// <summary>The most cells the exact comparison may use; past it the whole middle is marked.</summary>
    private const long MaxCells = 1_000_000;

    /// <summary>The 1-based numbers of the lines of <paramref name="text"/> that <paramref name="saved"/> does not have there.</summary>
    public static IReadOnlyList<int> Of(string saved, string text) => Of(saved, text, StringComparer.Ordinal);

    /// <summary>
    /// <see cref="Of(string, string)"/> with the comparer that reads the lines given: a test counts the characters it reads,
    /// so the cost is measured as work, not time (issue #19).
    /// </summary>
    internal static IReadOnlyList<int> Of(string saved, string text, IEqualityComparer<string> lines)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(lines);
        if (string.Equals(saved, text, StringComparison.Ordinal))
        {
            return [];
        }

        Dictionary<string, int> ids = new(lines);
        int[] before = IdsOf(saved, ids);
        int[] after = IdsOf(text, ids);
        int start = 0;
        while (start < before.Length && start < after.Length && before[start] == after[start])
        {
            start++;
        }

        int endBefore = before.Length;
        int endAfter = after.Length;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }

        int oldCount = endBefore - start;
        int newCount = endAfter - start;
        if (newCount == 0)
        {
            return [];
        }

        if (oldCount == 0 || (long)oldCount * newCount > MaxCells)
        {
            return [.. Enumerable.Range(start + 1, newCount)];
        }

        return Unmatched(before.AsSpan(start, oldCount), after.AsSpan(start, newCount), start);
    }

    /// <summary>Each line's id: the same text, the same id.</summary>
    private static int[] IdsOf(string text, Dictionary<string, int> ids)
    {
        string[] lines = text.Split('\n');
        int[] numbered = new int[lines.Length];
        for (int index = 0; index < lines.Length; index++)
        {
            if (!ids.TryGetValue(lines[index], out int id))
            {
                id = ids.Count;
                ids.Add(lines[index], id);
            }

            numbered[index] = id;
        }

        return numbered;
    }

    /// <summary>The lines of <paramref name="after"/> outside a longest common subsequence with <paramref name="before"/>.</summary>
    private static List<int> Unmatched(ReadOnlySpan<int> before, ReadOnlySpan<int> after, int offset)
    {
        int rows = before.Length + 1;
        int columns = after.Length + 1;
        int[] lengths = new int[rows * columns];
        for (int row = before.Length - 1; row >= 0; row--)
        {
            for (int column = after.Length - 1; column >= 0; column--)
            {
                lengths[(row * columns) + column] = before[row] == after[column]
                    ? lengths[((row + 1) * columns) + column + 1] + 1
                    : Math.Max(lengths[((row + 1) * columns) + column], lengths[(row * columns) + column + 1]);
            }
        }

        List<int> changed = [];
        int oldIndex = 0;
        int newIndex = 0;
        while (newIndex < after.Length)
        {
            if (oldIndex < before.Length && before[oldIndex] == after[newIndex])
            {
                oldIndex++;
                newIndex++;
            }
            else if (oldIndex < before.Length && lengths[((oldIndex + 1) * columns) + newIndex] >= lengths[(oldIndex * columns) + newIndex + 1])
            {
                oldIndex++;
            }
            else
            {
                changed.Add(offset + newIndex + 1);
                newIndex++;
            }
        }

        return changed;
    }
}
