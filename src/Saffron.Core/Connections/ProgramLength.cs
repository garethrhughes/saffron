namespace Saffron.Core.Connections;

/// <summary>How much of a typed line is the path of a program with spaces in it (issue #86, AC-33).</summary>
internal static class ProgramLength
{
    /// <summary>As many beginnings as are looked at.</summary>
    private const int MostCuts = 32;

    private static readonly char[] Between = [' ', '\t'];

    /// <summary>The longest beginning of <paramref name="text"/>, up to a space, a tab or its end, that is a file; 0 when none is.</summary>
    public static int Of(string text)
    {
        if (!text.StartsWith('/') || text.Contains('\0', StringComparison.Ordinal))
        {
            return 0;
        }

        int longest = 0;
        int end = 0;
        for (int cuts = 0; cuts < MostCuts && end < text.Length; cuts++)
        {
            end = text.IndexOfAny(Between, end + 1) is >= 0 and int next ? next : text.Length;

            // What ends in white space is no other beginning, and false is said of a folder and of what can't be looked at.
            if (!Between.Contains(text[end - 1]) && File.Exists(text[..end]))
            {
                longest = end;
            }
        }

        return longest;
    }
}
