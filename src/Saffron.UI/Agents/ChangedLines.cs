namespace Saffron.UI.Agents;

/// <summary>
/// The lines of the Markdown view that are not in the file as saved (DQ-88: a 3 px accent bar beside each). The lines both
/// texts start and end with are set aside first, so one edit costs a pass over the text; what is left between is compared
/// line by line (the longest common subsequence) while it is small, and marked whole when it is not.
/// </summary>
public static class ChangedLines
{
    /// <summary>The most cells the exact comparison may use; past it the whole middle is marked.</summary>
    private const long MaxCells = 1_000_000;

    /// <summary>The 1-based numbers of the lines of <paramref name="text"/> that <paramref name="saved"/> does not have there.</summary>
    public static IReadOnlyList<int> Of(string saved, string text)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(text);
        if (string.Equals(saved, text, StringComparison.Ordinal))
        {
            return [];
        }

        string[] before = saved.Split('\n');
        string[] after = text.Split('\n');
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

    /// <summary>The lines of <paramref name="after"/> outside a longest common subsequence with <paramref name="before"/>.</summary>
    private static List<int> Unmatched(ReadOnlySpan<string> before, ReadOnlySpan<string> after, int offset)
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
