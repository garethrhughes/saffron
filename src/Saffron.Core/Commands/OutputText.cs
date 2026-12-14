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

    /// <summary>A command row's tail is at most this many characters (feature 0003, D-17).</summary>
    public const int TailCharacters = 200;

    /// <summary>The output as it is drawn. A sequence the text ends inside is dropped: the rest of it has not arrived.</summary>
    public static string Clean(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        StringBuilder text = new(raw.Length);
        int lineStart = 0;
        for (int index = 0; index < raw.Length; index++)
        {
            char character = raw[index];
            if (character == Escape)
            {
                index = SequenceEnd(raw, index);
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

        return CommandRules.ForDisplay(text.ToString());
    }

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

    /// <summary>The index of the last character of the sequence that starts at <paramref name="start"/>, or the text's end.</summary>
    private static int SequenceEnd(string raw, int start)
    {
        int index = start + 1;
        if (index >= raw.Length)
        {
            return raw.Length - 1;
        }

        switch (raw[index])
        {
            case '[':
                // CSI: parameter and intermediate bytes, then one final byte from @ to ~.
                for (index++; index < raw.Length; index++)
                {
                    if (raw[index] is >= '@' and <= '~')
                    {
                        return index;
                    }
                }

                return raw.Length - 1;
            case ']':
                // OSC: up to a bell or the string terminator ESC \.
                for (index++; index < raw.Length; index++)
                {
                    if (raw[index] == Bell)
                    {
                        return index;
                    }

                    if (raw[index] == Escape && index + 1 < raw.Length && raw[index + 1] == '\\')
                    {
                        return index + 1;
                    }
                }

                return raw.Length - 1;
            default:
                // Intermediate bytes, then one final byte: ESC ( B, ESC =, ESC 7.
                while (index < raw.Length && raw[index] is >= ' ' and <= '/')
                {
                    index++;
                }

                return Math.Min(index, raw.Length - 1);
        }
    }
}
