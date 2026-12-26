using System.Text;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>What changed in the text a screen reader has, in characters (Unicode code points, as AT-SPI counts).</summary>
internal readonly record struct TextEdit(bool IsInsert, int Start, int End);

/// <summary>How much of the text around a place is asked for.</summary>
internal enum TextPart
{
    Character,
    Word,
    Sentence,
    Line,
    Paragraph,
}

/// <summary>
/// A shell's screen for a screen reader (feature 0045, AC-12). The engine tells the whole screen at a bounded rate; a reader speaks what is inserted, so a change is told as the least that makes the new text
/// of the old: a screen that scrolled loses its first lines and gets new ones at its end, and only those are read out. Offsets are code points, where .NET counts UTF-16 units.
/// </summary>
internal sealed class SpokenText
{
    private Rune[] _text = [];

    public int Caret { get; private set; }

    public int Length => _text.Length;

    /// <summary>What the engine would tell of a frame, for a reader that asks before it has.</summary>
    public static ShellSpoken Of(ShellFrame frame)
    {
        StringBuilder text = new();
        int caret = 0;
        for (int row = 0; row < frame.Rows.Length; row++)
        {
            if (row > 0)
            {
                text.Append('\n');
            }

            int column = 0;
            bool isCaretHere = frame.Cursor?.Row == row;
            foreach (ShellRun run in frame.Rows[row].Runs)
            {
                text.Append(' ', run.Column - column);
                column = run.Column + run.Cells;
                if (isCaretHere && frame.Cursor!.Value.Column < column)
                {
                    int into = frame.Cursor.Value.Column - run.Column;
                    caret = into < 0 ? text.Length + into : text.Length + (run.Text.Length == run.Cells ? into : 0);
                    isCaretHere = false;
                }

                text.Append(run.Text);
            }

            if (isCaretHere)
            {
                text.Append(' ', frame.Cursor!.Value.Column - column);
                caret = text.Length;
            }
        }

        return new ShellSpoken(text.ToString(), caret, string.Empty, false);
    }

    /// <summary>
    /// Takes the screen as it now is. Each edit is told once the text has it (an insert) or before it is lost (a removal), as GTK's <c>update_contents</c> asks; the caret is right with the last.
    /// </summary>
    /// <returns>The caret moved.</returns>
    public bool Update(ShellSpoken spoken, Action<TextEdit> tell)
    {
        Rune[] next = [.. spoken.Text.EnumerateRunes()];
        int caret = CountRunes(spoken.Text.AsSpan(0, Math.Clamp(spoken.Caret, 0, spoken.Text.Length)));
        int gone = LinesGone(next);
        if (gone > 0)
        {
            tell(new TextEdit(false, 0, gone));
            _text = _text[gone..];
        }

        int start = 0, tail = 0, shorter = Math.Min(_text.Length, next.Length);
        while (start < shorter && _text[start] == next[start])
        {
            start++;
        }

        while (tail < shorter - start && _text[^(tail + 1)] == next[^(tail + 1)])
        {
            tail++;
        }

        if (_text.Length - tail > start)
        {
            tell(new TextEdit(false, start, _text.Length - tail));
            _text = [.. _text[..start], .. _text[^tail..]];
        }

        bool moved = caret != Caret;
        Caret = caret;
        if (next.Length - tail > start)
        {
            _text = next;
            tell(new TextEdit(true, start, next.Length - tail));
        }

        return moved;
    }

    /// <summary>The text from one place to another; a place past the end is the end.</summary>
    public string Slice(uint start, uint end)
    {
        int from = Clamp(start), to = Clamp(end);
        return from < to ? Text(from, to) : string.Empty;
    }

    /// <summary>The character, word or line at a place, and where it is.</summary>
    public (string Text, int Start, int End) At(uint offset, TextPart part)
    {
        int at = Clamp(offset);
        int from = at, to = at;
        if (part == TextPart.Character)
        {
            to = Math.Min(at + 1, _text.Length);
        }
        else if (part == TextPart.Word)
        {
            // With the blanks after it: the place after a word's end is still its.
            while (from > 0 && !(IsBlank(from - 1) && !IsBlankOrEnd(from)))
            {
                from--;
            }

            while (to < _text.Length && !IsBlank(to))
            {
                to++;
            }

            while (to < _text.Length && IsBlank(to))
            {
                to++;
            }
        }
        else
        {
            while (from > 0 && _text[from - 1].Value != '\n')
            {
                from--;
            }

            while (to < _text.Length && _text[to].Value != '\n')
            {
                to++;
            }

            to = Math.Min(to + 1, _text.Length);
        }

        return (Text(from, to), from, to);
    }

    // How many characters of whole first lines are gone, when what is left of the old screen is the beginning of the new one.
    private int LinesGone(Rune[] next)
    {
        if (_text.Length == 0 || next.Length == 0)
        {
            return 0;
        }

        // The last line can have been typed on since, and a blank screen's end says nothing: what stays must have a letter in it.
        int kept = _text.Length;
        while (kept > 0 && _text[kept - 1].Value != '\n')
        {
            kept--;
        }

        for (int from = 0; from < kept; from = NextLine(from))
        {
            int length = kept - from;
            if (length <= next.Length && _text.AsSpan(from, length).SequenceEqual(next.AsSpan(0, length)) && _text.AsSpan(from, length).ContainsAnyExcept(new Rune('\n'), new Rune(' ')))
            {
                return from;
            }
        }

        return 0;
    }

    private int NextLine(int from)
    {
        int end = _text.AsSpan(from).IndexOf(new Rune('\n'));
        return end < 0 ? _text.Length : from + end + 1;
    }

    private bool IsBlank(int at) => Rune.IsWhiteSpace(_text[at]);

    private bool IsBlankOrEnd(int at) => at >= _text.Length || IsBlank(at);

    private int Clamp(uint offset) => (int)Math.Min(offset, (uint)_text.Length);

    private string Text(int from, int to)
    {
        StringBuilder text = new(to - from);
        for (int at = from; at < to; at++)
        {
            text.Append(_text[at]);
        }

        return text.ToString();
    }

    private static int CountRunes(ReadOnlySpan<char> text)
    {
        int count = 0;
        foreach (Rune _ in text.EnumerateRunes())
        {
            count++;
        }

        return count;
    }

    /// <summary>Its length alone: never what is on the screen.</summary>
    public override string ToString() => $"SpokenText {_text.Length}";
}
