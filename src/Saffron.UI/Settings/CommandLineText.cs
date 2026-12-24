using System.Buffers;
using System.Globalization;
using System.Text;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>Why a command line can't be split.</summary>
internal enum CommandLineProblem
{
    None,

    /// <summary>It has a sign only a shell understands: <see cref="CommandLineText.Sign"/>.</summary>
    Sign,

    /// <summary>A quote isn't closed, or it ends in a backslash.</summary>
    Open,

    /// <summary>An argument couldn't be a line of its own in the field for them.</summary>
    NotALine,

    TooLong,
}

/// <param name="Text">The word as the program would get it.</param>
/// <param name="Start">Where it begins in the line.</param>
/// <param name="End">Where it ends there.</param>
internal sealed record CommandWord(string Text, int Start, int End)
{
    public override string ToString() => nameof(CommandWord);
}

/// <summary>
/// A command line taken apart as <c>sh</c> does, and nothing more (issue #86, AC-34): words between spaces and tabs, single and double quotes, and the
/// backslash. Whatever a shell would expand, run or redirect isn't understood, and then there are no words at all.
/// </summary>
internal sealed class CommandLineText
{
    public const int MostCharacters = 64 * 1024;

    private const string Signs = "$`*?[{}()!|;&<>";

    /// <summary>What a backslash takes its meaning from between double quotes.</summary>
    private static readonly SearchValues<char> Escaped = SearchValues.Create("$`\"\\\n");

    private CommandLineText(CommandLineProblem problem, string sign, IReadOnlyList<CommandWord> words)
    {
        Problem = problem;
        Sign = sign;
        Words = words;
    }

    public CommandLineProblem Problem { get; }

    /// <summary>For <see cref="CommandLineProblem.Sign"/>, the sign, as it is or in words where it can't be seen; empty for any other.</summary>
    public string Sign { get; }

    public IReadOnlyList<CommandWord> Words { get; }

    /// <summary>Whether <paramref name="character"/> is between two words.</summary>
    public static bool IsBetween(char character) => character is ' ' or '\t';

    /// <param name="from">Where to begin: what is before it was read already.</param>
    public static CommandLineText Read(string text, int from = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length - from > MostCharacters)
        {
            return new CommandLineText(CommandLineProblem.TooLong, string.Empty, []);
        }

        List<CommandWord> words = [];
        StringBuilder word = new();
        int at = from;
        while (true)
        {
            while (at < text.Length && (IsBetween(text[at]) || IsJoin(text, at)))
            {
                at += IsBetween(text[at]) ? 1 : 2;
            }

            if (at == text.Length)
            {
                return words.Exists(each => !ConnectionArguments.CanBeLines([each.Text]))
                    ? new CommandLineText(CommandLineProblem.NotALine, string.Empty, [])
                    : new CommandLineText(CommandLineProblem.None, string.Empty, words);
            }

            int start = at;
            word.Clear();
            if (ReadWord(text, ref at, word) is CommandLineText not)
            {
                return not;
            }

            words.Add(new CommandWord(word.ToString(), start, at));
        }
    }

    /// <summary>A backslash that ends a line joins it to the next.</summary>
    private static bool IsJoin(string text, int at) => text[at] == '\\' && at + 1 < text.Length && text[at + 1] == '\n';

    /// <returns>Null when the word is read; else why the line isn't understood.</returns>
    private static CommandLineText? ReadWord(string text, ref int at, StringBuilder word)
    {
        int start = at;
        bool isSettingsValue = false;
        while (at < text.Length && !IsBetween(text[at]))
        {
            char character = text[at];
            if (IsJoin(text, at))
            {
                at += 2;
            }
            else if (character == '\\')
            {
                if (at + 1 == text.Length)
                {
                    return new CommandLineText(CommandLineProblem.Open, string.Empty, []);
                }

                word.Append(text[at + 1]);
                at += 2;
            }
            else if (character == '\'')
            {
                int end = text.IndexOf('\'', at + 1);
                if (end < 0)
                {
                    return new CommandLineText(CommandLineProblem.Open, string.Empty, []);
                }

                word.Append(text, at + 1, end - at - 1);
                at = end + 1;
            }
            else if (character == '"')
            {
                if (ReadQuoted(text, ref at, word) is CommandLineText not)
                {
                    return not;
                }
            }
            else if (Signs.Contains(character, StringComparison.Ordinal) || char.IsWhiteSpace(character) || character == '\0'
                || (character == '#' && at == start)
                || (character == '~' && (at == start || (isSettingsValue && text[at - 1] is '=' or ':'))))
            {
                return new CommandLineText(CommandLineProblem.Sign, Named(character), []);
            }
            else
            {
                isSettingsValue |= character == '=' && ConnectionValueNames.HasForm(word.ToString());
                word.Append(character);
                at++;
            }
        }

        return null;
    }

    /// <summary>From a double quote to the one that closes it.</summary>
    private static CommandLineText? ReadQuoted(string text, ref int at, StringBuilder word)
    {
        for (at++; at < text.Length; at++)
        {
            char character = text[at];
            if (character == '"')
            {
                at++;
                return null;
            }

            if (character is '$' or '`')
            {
                return new CommandLineText(CommandLineProblem.Sign, Named(character), []);
            }

            if (character == '\\' && at + 1 < text.Length && Escaped.Contains(text[at + 1]))
            {
                at++;
                if (text[at] == '\n')
                {
                    continue;
                }
            }

            word.Append(text[at]);
        }

        return new CommandLineText(CommandLineProblem.Open, string.Empty, []);
    }

    private static string Named(char character) => character is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029' ? "a line break"
        : char.IsWhiteSpace(character) || char.IsControl(character) ? string.Create(CultureInfo.InvariantCulture, $"a space that isn't an ordinary one (U+{(int)character:X4})")
        : character.ToString();
}
