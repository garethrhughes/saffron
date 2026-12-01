namespace Saffron.Git;

/// <summary>
/// Reads what <see cref="GitCommands.Status"/> prints (<c>--porcelain=v1 -z</c>): one entry per path, each ended by
/// a NUL; a rename or a copy, in either column, is followed by its old name as a field of its own. The delete dialog
/// says how many changes a worktree has (DQ-62).
/// </summary>
public static class PorcelainStatus
{
    private const char Separator = '\0';
    private const int StatusColumns = 2;

    /// <summary>How many paths the output lists as changed: a rename or a copy is one.</summary>
    public static int CountChanges(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        string[] fields = output.Split(Separator);
        int changes = 0;
        for (int index = 0; index < fields.Length; index++)
        {
            string field = fields[index];
            if (field.Length <= StatusColumns)
            {
                continue;
            }

            changes++;
            if (CarriesOldName(field[0]) || CarriesOldName(field[1]))
            {
                index++;
            }
        }

        return changes;
    }

    private static bool CarriesOldName(char status) => status is 'R' or 'C';
}
