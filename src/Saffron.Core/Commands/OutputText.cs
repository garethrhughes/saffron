using System.Text;
using Saffron.Core.Permissions;

namespace Saffron.Core.Commands;

/// <summary>
/// A command's output made safe to draw (feature 0022, AC-5; ADR 0066, point 4), in Core so the UI only lays it out:
/// terminal escape sequences removed (CSI, OSC and the two-character ones), a carriage return that is not part of a line end
/// keeps only what was written after it on its line, and every hidden or direction-changing character drawn as
/// <c>\u{XXXX}</c> by the rule the approval card and the diff share (<see cref="CommandRules.ForDisplay"/>). Its text is the
/// user's (confidential): never logged.
/// </summary>
public static class OutputText
{
    private const char Escape = '\u001b';
    private const char Bell = '\u0007';
    private const char StringTerminator = '\u009c';

    /// <summary>A command row's tail is at most this many characters (feature 0003, D-17).</summary>
    public const int TailCharacters = 200;

    /// <summary>What an escape sequence that never ended is drawn as (infosec over c90393f, L-1): never nothing.</summary>
    public const string UnfinishedMarker = "\\u{1B}…";

    /// <summary>The most a title or device string's text runs (OSC, DCS, APC, PM, SOS), after its two opening characters.</summary>
    public const int MaxStringSequence = 4 * 1024;

    /// <summary>The most a control sequence (CSI) runs, its opening <c>ESC [</c> included.</summary>
    public const int MaxControlSequence = 64;

    /// <summary>
    /// The most of one line that is drawn, as the file view's lines (2,000 characters): a longer one is cut, with how much
    /// was left, before its hidden characters are expanded (infosec over c90393f, L-3).
    /// </summary>
    public const int MaxLineCharacters = 2000;

    /// <summary>
    /// The output as it is drawn. A sequence the text ends inside is dropped while the command runs (the rest of it has not
    /// arrived), and drawn as <see cref="UnfinishedMarker"/> when <paramref name="complete"/>: a finished command's output,
    /// kept tail or run step output, where nothing more will come (re-check of 476eff0, infosec N-1). One that stops
    /// before its end (a line end, a character outside its grammar, or its length bound) is drawn as
    /// <see cref="UnfinishedMarker"/>, and what follows it is kept.
    /// </summary>
    public static string Clean(string raw, bool complete = false)
    {
        ArgumentNullException.ThrowIfNull(raw);
        StringBuilder text = new(raw.Length);
        int lineStart = 0;
        for (int index = 0; index < raw.Length; index++)
        {
            char character = raw[index];
            if (character == Escape)
            {
                (int last, bool unfinished) = SequenceEnd(raw, index, complete);
                if (unfinished)
                {
                    text.Append(UnfinishedMarker);
                }

                index = last;
                continue;
            }

            if (character == '\r')
            {
                if (index + 1 < raw.Length && raw[index + 1] == '\n')
                {
                    continue;
                }

                // A lone carriage return at the very end keeps its line: what follows it has not arrived.
                if (index + 1 < raw.Length)
                {
                    text.Length = lineStart;
                }

                continue;
            }

            text.Append(character);
            if (character == '\n')
            {
                lineStart = text.Length;
            }
        }

        return Shown(text.ToString());
    }

    /// <summary>
    /// Text from outside that no terminal wrote (feature 0039): nothing in it is carried out or dropped, so a control sequence or a lone
    /// carriage return, which could hide what is before it, is drawn as codes.
    /// </summary>
    public static string Plain(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Shown(text.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// Text from outside as lines, whole: as <see cref="Plain"/>, but a line over <see cref="MaxLineCharacters"/> goes on in the next in place
    /// of being cut. For what must be readable afterwards to its last character: an input is one line of JSON.
    /// </summary>
    public static IReadOnlyList<string> WholeLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> lines = [];
        foreach (string line in Lines(CommandRules.ForDisplay(text.Replace("\r\n", "\n", StringComparison.Ordinal))))
        {
            string left = line;
            for (; left.Length > MaxLineCharacters; left = left[Cut(left)..])
            {
                lines.Add(left[..Cut(left)]);
            }

            lines.Add(left);
        }

        return lines;
    }

    /// <summary>Each line cut at <see cref="MaxLineCharacters"/>, then its hidden characters drawn as escapes.</summary>
    private static string Shown(string text)
    {
        if (!text.Split('\n').Any(line => line.Length > MaxLineCharacters))
        {
            return CommandRules.ForDisplay(text);
        }

        return string.Join('\n', text.Split('\n').Select(line => line.Length <= MaxLineCharacters
            ? CommandRules.ForDisplay(line)
            : CommandRules.ForDisplay(line[..Cut(line)]) + CutMarker(line.Length - Cut(line))));
    }

    /// <summary>Where a long line is cut: never inside a surrogate pair.</summary>
    private static int Cut(string line) => char.IsHighSurrogate(line[MaxLineCharacters - 1]) ? MaxLineCharacters - 1 : MaxLineCharacters;

    /// <summary>DQ-198's marker, as the file view ends a cut line: "…1,046 more characters".</summary>
    private static string CutMarker(int left) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"…{left:N0} more characters");

    /// <summary>The last two non-empty lines of cleaned output, at most <see cref="TailCharacters"/>; null when there are none.</summary>
    public static string? TailOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = [.. text.Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).TakeLast(2)];
        if (lines.Length == 0)
        {
            return null;
        }

        string tail = string.Join('\n', lines);
        return tail.Length <= TailCharacters ? tail : tail[..TailCharacters];
    }

    /// <summary>Cleaned output as its lines: the empty line after a last line end is not one.</summary>
    public static IReadOnlyList<string> Lines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
        {
            return [];
        }

        string[] lines = text.Split('\n');
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    /// <summary>
    /// The index of the last character of the sequence that starts at <paramref name="start"/>, and whether it stopped before
    /// its end. A sequence the text ends inside runs to the text's end, and is unfinished only when the text is complete.
    /// </summary>
    private static (int Last, bool Unfinished) SequenceEnd(string raw, int start, bool complete)
    {
        int index = start + 1;
        if (index >= raw.Length)
        {
            return (raw.Length - 1, complete);
        }

        switch (raw[index])
        {
            case '[':
                // CSI: parameter bytes 0-?, intermediate bytes space to /, then one final byte from @ to ~; at most 64 in all.
                for (index++; index < raw.Length; index++)
                {
                    char character = raw[index];
                    if (character is >= '@' and <= '~')
                    {
                        return (index, false);
                    }

                    if (character is not (>= ' ' and <= '?') || index - start >= MaxControlSequence)
                    {
                        return (index - 1, true);
                    }
                }

                return (raw.Length - 1, complete);
            case ']' or 'P' or '_' or '^' or 'X':
                // OSC, DCS, APC, PM, SOS: up to a bell, the string terminator ESC \ or C1 ST; a line end or 4 KiB ends it unfinished.
                int bound = index + MaxStringSequence;
                for (index++; index < raw.Length; index++)
                {
                    char character = raw[index];
                    if (character is Bell or StringTerminator)
                    {
                        return (index, false);
                    }

                    if (character == Escape && index + 1 < raw.Length && raw[index + 1] == '\\')
                    {
                        return (index + 1, false);
                    }

                    if (character == '\n' || index > bound)
                    {
                        return (index - 1, true);
                    }
                }

                return (raw.Length - 1, complete);
            default:
                // Intermediate bytes, then one final byte: ESC ( B, ESC =, ESC 7.
                while (index < raw.Length && raw[index] is >= ' ' and <= '/')
                {
                    index++;
                }

                return index < raw.Length ? (index, false) : (raw.Length - 1, complete);
        }
    }
}
