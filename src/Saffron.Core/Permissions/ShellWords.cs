using System.Text;

namespace Saffron.Core.Permissions;

/// <summary>One word of a command after quote removal (feature 0031): nothing in it expands but an unquoted glob.</summary>
/// <param name="Text">The word as the program receives it when no glob expands.</param>
/// <param name="HasGlob">An unquoted <c>*</c>, <c>?</c> or <c>[</c>: the shell may replace the word with file names.</param>
/// <param name="Quoted">Some of the word was in quotes.</param>
internal sealed record ShellWord(string Text, bool HasGlob, bool Quoted);

/// <summary>
/// Saffron's reader for the few shell forms a thread allowance can cover (feature 0031, "Structure allowed"; ADR 0072, point
/// 4): simple commands joined by <c>|</c>, <c>;</c>, <c>&amp;&amp;</c> and <c>||</c>; words unquoted, single-quoted, or
/// double-quoted with nothing that expands inside; the redirects <c>2&gt;&amp;1</c>, <c>2&gt;/dev/null</c>,
/// <c>&gt;/dev/null</c> and <c>&amp;&gt;/dev/null</c>. Anything else, or anything it cannot read, is null: it fails closed.
/// </summary>
internal static class ShellWords
{
    /// <summary>The redirects a part may carry, each a word of its own: each discards output or joins standard error to standard output.</summary>
    private static readonly string[] Redirects = ["2>&1", "2>/dev/null", "&>/dev/null", ">/dev/null"];

    /// <summary>Outside quotes, any of these makes the command unreadable here: expansions, subshells, braces, other redirects, escapes.</summary>
    private const string Refused = "$`\\(){}<!";

    /// <summary>Inside double quotes these expand or escape.</summary>
    private const string RefusedInDoubleQuotes = "$`\\!";

    /// <summary>
    /// The command's parts, each its words in order with its redirects left out, or null when the command has any form this
    /// reader does not allow. A trailing line break or white space is allowed; any other line break is not.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<ShellWord>>? Parts(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string text = command.TrimEnd(' ', '\t', '\n');
        if (text.Length == 0)
        {
            return null;
        }

        List<IReadOnlyList<ShellWord>> parts = [];
        List<ShellWord> words = [];
        StringBuilder word = new();
        bool inWord = false;
        bool glob = false;
        bool quoted = false;

        void EndWord()
        {
            if (inWord)
            {
                words.Add(new ShellWord(word.ToString(), glob, quoted));
            }

            word.Clear();
            inWord = false;
            glob = false;
            quoted = false;
        }

        bool EndPart()
        {
            EndWord();
            if (words.Count == 0)
            {
                return false;
            }

            parts.Add(words);
            words = [];
            return true;
        }

        int index = 0;
        while (index < text.Length)
        {
            char c = text[index];
            if (IsUnreadable(c))
            {
                return null;
            }

            if (!inWord && RedirectAt(text, index) is string redirect)
            {
                index += redirect.Length;
                continue;
            }

            switch (c)
            {
                case ' ' or '\t':
                    EndWord();
                    index++;
                    continue;
                case '\'':
                    int close = text.IndexOf('\'', index + 1);
                    if (close < 0 || !QuotedTextIsReadable(text.AsSpan(index + 1, close - index - 1), RefusedInSingleQuotes))
                    {
                        return null;
                    }

                    word.Append(text, index + 1, close - index - 1);
                    inWord = true;
                    quoted = true;
                    index = close + 1;
                    continue;
                case '"':
                    int end = text.IndexOf('"', index + 1);
                    if (end < 0 || !QuotedTextIsReadable(text.AsSpan(index + 1, end - index - 1), RefusedInDoubleQuotes))
                    {
                        return null;
                    }

                    word.Append(text, index + 1, end - index - 1);
                    inWord = true;
                    quoted = true;
                    index = end + 1;
                    continue;
                case '|':
                    // "|" or "||"; "|&" pipes standard error and is not allowed.
                    int pipe = index + 1 < text.Length && text[index + 1] == '|' ? 2 : 1;
                    if ((pipe == 1 && index + 1 < text.Length && text[index + 1] == '&') || !EndPart())
                    {
                        return null;
                    }

                    index += pipe;
                    continue;
                case ';':
                    if ((index + 1 < text.Length && text[index + 1] == ';') || !EndPart())
                    {
                        return null;
                    }

                    index++;
                    continue;
                case '&':
                    // "&&" only: a lone "&" is the background, and "&>" other than to /dev/null writes a file.
                    if (index + 1 >= text.Length || text[index + 1] != '&' || !EndPart())
                    {
                        return null;
                    }

                    index += 2;
                    continue;
                case '>':
                    return null;
                case '#' when !inWord:
                    // A comment hides the rest of the line from what runs.
                    return null;
                case '~' when !inWord || word.Length > 0 && word[^1] is '=' or ':':
                    // A tilde that the shell expands to a home folder.
                    return null;
                case '*' or '?' or '[':
                    glob = true;
                    break;
            }

            if (Refused.Contains(c, StringComparison.Ordinal) || c > '~')
            {
                return null;
            }

            word.Append(c);
            inWord = true;
            index++;
        }

        return EndPart() ? parts : null;
    }

    /// <summary>Inside single quotes nothing expands; only an unreadable character is refused.</summary>
    private const string RefusedInSingleQuotes = "";

    /// <summary>The listed redirect that starts at <paramref name="index"/> as a word of its own, or null.</summary>
    private static string? RedirectAt(string text, int index)
    {
        foreach (string redirect in Redirects)
        {
            if (string.CompareOrdinal(text, index, redirect, 0, redirect.Length) != 0)
            {
                continue;
            }

            int after = index + redirect.Length;
            if (after == text.Length || text[after] is ' ' or '\t' or '|' or ';' or '&')
            {
                return redirect;
            }
        }

        return null;
    }

    private static bool QuotedTextIsReadable(ReadOnlySpan<char> quoted, string refused)
    {
        foreach (char c in quoted)
        {
            if (IsUnreadable(c) || refused.Contains(c, StringComparison.Ordinal) || c == '\t')
            {
                return false;
            }

            // Letters, digits, punctuation and symbols of any script; never a surrogate or a mark that changes its neighbours.
            if (c > '~' && !(char.IsLetterOrDigit(c) || char.IsPunctuation(c) || char.IsSymbol(c)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A control character but a tab, a line break inside the command, or a character that draws as nothing or moves text.</summary>
    private static bool IsUnreadable(char c) => c is '\n' || (c != '\t' && CommandRules.IsControl(c));
}
