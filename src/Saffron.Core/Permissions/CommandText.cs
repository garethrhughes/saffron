namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0046, AC-5 and AC-6: a command read by the words in it, for rules that must hold whether or not <see cref="ShellWords"/> can read it.
/// It errs towards finding a word that no program would get, never towards missing one that stands there in plain text.
/// </summary>
internal static class CommandText
{
    private static readonly char[] Separators = [' ', '\t', '\n', '\r', ';', '&', '|', '(', ')', '{', '}', '<', '>', '`', '$', '=', ','];

    /// <summary>What a program's file may be called beside its name.</summary>
    private static readonly string[] Endings = [".cmd", ".exe", ".bat", ".ps1", ".js", ".cjs", ".mjs"];

    /// <summary>Every word in order, with quotes and escapes taken out, split wherever a shell could split it.</summary>
    public static IReadOnlyList<string> Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string plain = string.Concat(text.Replace("\\\n", string.Empty, StringComparison.Ordinal).Where(character => character is not ('\'' or '"' or '\\')));
        return plain.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The program <paramref name="word"/> would start: its last path segment in lower case, without an <c>@version</c> or a file's ending.</summary>
    public static string ProgramOf(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        string name = word[(word.LastIndexOf('/') + 1)..].ToLowerInvariant();
        int version = name.IndexOf('@', StringComparison.Ordinal);
        name = version > 0 ? name[..version] : name;
        return Endings.FirstOrDefault(ending => name.EndsWith(ending, StringComparison.Ordinal)) is string end ? name[..^end.Length] : name;
    }

    /// <summary>
    /// What follows each program <paramref name="isProgram"/> names, wherever it stands in a text that can't be read whole, up to the end of its
    /// command: a <c>;</c>, <c>|</c>, <c>&amp;</c> or line's end that isn't in quotes deeper than the program's own. Quotes that can't be paired only make
    /// it longer. <c>Raw</c> is that text as it stands.
    /// </summary>
    public static IReadOnlyList<(string Program, string Raw, IReadOnlyList<string> Words)> After(string text, Func<string, bool> isProgram)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(isProgram);
        int[] depth = QuoteDepth(text);
        List<(string Program, string Raw, IReadOnlyList<string> Words)> found = [];
        for (int start = 0; start < text.Length; start++)
        {
            int end = start;
            while (end < text.Length && !Separators.Contains(text[end]))
            {
                end++;
            }

            if (end > start && Words(text[start..end]) is [string word] && ProgramOf(word) is string program && isProgram(program))
            {
                int stop = end;
                while (stop < text.Length && !(depth[stop] <= depth[end - 1] && EndsCommand(text, stop)))
                {
                    stop++;
                }

                found.Add((program, text[end..stop], Words(text[end..stop])));
            }

            start = end;
        }

        return found;
    }

    /// <summary>A separator that isn't escaped, and no part of a redirection (<c>2&gt;&amp;1</c>, <c>&amp;&gt;f</c>, <c>&gt;|f</c>).</summary>
    private static bool EndsCommand(string text, int index) =>
        (text[index] is ';' or '|' or '&' or '\n') && (index == 0 || text[index - 1] is not ('\\' or '>' or '<')) && !(text[index] == '&' && index + 1 < text.Length && text[index + 1] == '>');

    /// <summary>In how many quotes each character stands. A quote ends the innermost one of its kind and escaping, and any other begins one.</summary>
    private static int[] QuoteDepth(string text)
    {
        int[] depth = new int[text.Length];
        Stack<(char Quote, bool Escaped)> open = [];
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] is '\'' or '"')
            {
                (char, bool) quote = (text[index], index > 0 && text[index - 1] == '\\');
                if (open.TryPeek(out (char, bool) innermost) && innermost == quote)
                {
                    open.Pop();
                }
                else
                {
                    open.Push(quote);
                }
            }

            depth[index] = open.Count;
        }

        return depth;
    }

    /// <summary>
    /// The parts of a command that can be judged each on its own: all of it is readable, and a program <paramref name="isProgram"/> names stands
    /// only where a part's program does. Null when one could be started any other way (<c>xargs</c>, <c>bash -c</c>, <c>env</c>, a variable): then
    /// any word of the text could reach it.
    /// </summary>
    public static IReadOnlyList<CommandAllowances.CommandPart>? PartsOf(string command, Func<string, bool> isProgram)
    {
        ArgumentNullException.ThrowIfNull(isProgram);
        if (ShellWords.Parts(command) is not { } read)
        {
            return null;
        }

        List<CommandAllowances.CommandPart> parts = [];
        foreach (IReadOnlyList<ShellWord> words in read)
        {
            if (CommandAllowances.PartOf(words, static _ => true) is not { } part
                || part.Arguments.SelectMany(argument => Words(argument.Text)).Any(word => isProgram(ProgramOf(word))))
            {
                return null;
            }

            parts.Add(part);
        }

        return parts;
    }
}
