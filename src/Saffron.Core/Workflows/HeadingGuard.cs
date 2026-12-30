using System.Text;
using Saffron.Core.Commands;

namespace Saffron.Core.Workflows;

/// <summary>
/// Keeps what a project's check prints from passing for the heading Saffron puts over each project's output (feature 0051, infosec L-1): a line that is drawn beginning
/// as one does gets a space before it. It reads the output as it arrives, in whatever chunks, and holds back at most the start of one line until it can tell. Not
/// thread-safe. Its text is the user's (confidential): never logged.
/// </summary>
internal sealed class HeadingGuard
{
    /// <summary>What a heading begins with.</summary>
    public const string Mark = "== ";

    /// <summary>The most of a line's start that is held back; a line that can't be told by then gets the space.</summary>
    private const int MostHeld = 128;

    private readonly StringBuilder _lead = new();
    private bool _isAtStart = true;

    /// <summary>What can be shown of <paramref name="text"/>, and of what was held before it.</summary>
    public string Append(ReadOnlySpan<char> text)
    {
        StringBuilder shown = new(text.Length + 1);
        foreach (char character in text)
        {
            if (BeginsALine(character))
            {
                shown.Append(_lead).Append(character);
                _lead.Clear();
                _isAtStart = true;
            }
            else if (_isAtStart)
            {
                _lead.Append(character);
                Decide(shown);
            }
            else
            {
                shown.Append(character);
            }
        }

        return shown.ToString();
    }

    /// <summary>What was held back, when no more will come.</summary>
    public string Flush()
    {
        string held = _lead.ToString();
        _lead.Clear();
        return held;
    }

    private void Decide(StringBuilder shown)
    {
        // As it is drawn, without the colours and titles that could stand before a heading, or what draws as nothing (infosec N-3).
        string drawn = _lead[0] is not ('=' or < ' ' or > '~') ? "x" : OutputText.Clean(WithoutHidden(_lead.ToString()));
        bool isMarked = drawn.StartsWith(Mark, StringComparison.Ordinal);
        if (!isMarked && _lead.Length < MostHeld && Mark.StartsWith(drawn, StringComparison.Ordinal))
        {
            return;
        }

        shown.Append(isMarked || _lead.Length >= MostHeld ? " " : string.Empty).Append(_lead);
        _lead.Clear();
        _isAtStart = false;
    }

    /// <summary>
    /// <paramref name="text"/> without the characters that draw as nothing, which a card shows as codes and a model may not see at all. The controls stay: they are
    /// <see cref="OutputText"/>'s. The first half of a surrogate pair at its end is left out too: nothing can be told of it until the other comes.
    /// </summary>
    private static string WithoutHidden(string text)
    {
        ReadOnlySpan<char> whole = char.IsHighSurrogate(text[^1]) ? text.AsSpan(0, text.Length - 1) : text;
        StringBuilder seen = new(whole.Length);
        foreach (Rune rune in whole.EnumerateRunes())
        {
            if (Rune.IsControl(rune) || !Text.HiddenCharacters.IsHidden(rune, hasBase: seen.Length > 0))
            {
                seen.Append(rune);
            }
        }

        return seen.ToString();
    }

    /// <summary>What is drawn, or read by a model, as the start of a line: after a carriage return the line is written again.</summary>
    private static bool BeginsALine(char character) => character is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';

    /// <summary>A whole text, guarded.</summary>
    public static string Of(string text)
    {
        HeadingGuard guard = new();
        return guard.Append(text) + guard.Flush();
    }
}
