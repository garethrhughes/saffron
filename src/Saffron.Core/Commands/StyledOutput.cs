using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;

namespace Saffron.Core.Commands;

/// <summary>The output as it is drawn at one moment: line <c>Lines[i]</c> is the output's line <c>FirstLine + i</c>, from 0.</summary>
/// <param name="EndsLine">The last of <paramref name="Lines"/> has had its line end; the next character begins another.</param>
internal sealed record OutputSnapshot(IReadOnlyList<StyledLine> Lines, long FirstLine, bool EndsLine)
{
    public string ToText()
    {
        string text = string.Join('\n', Lines.Select(line => line.Text));
        return EndsLine ? text + "\n" : text;
    }

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(OutputSnapshot);
}

/// <summary>
/// A command's output read once, as it arrives, into lines ready to draw (feature 0022, AC-5; feature 0044, AC-9 and AC-10; ADR 0085). The one
/// reader of terminal output: live and kept output go through it, so a line has the same text, colours and number in both. Escape sequences are
/// taken out, whatever chunks they arrive in; of them only colours of the palette and bold are kept, as <see cref="StyledRun"/>s, and everything
/// else is dropped. A finished line is made once and never changes. Not thread-safe. Its text is the user's (confidential): never logged.
/// </summary>
/// <param name="window">The most characters of shown text held, line ends included: whole lines are let go at the start. At least one line is always held.</param>
/// <param name="mostLines">The most lines finished in all: what comes after them is not read (<see cref="IsCut"/>).</param>
internal sealed class StyledOutput(int window, int mostLines = int.MaxValue)
{
    private const char Escape = '\u001b';
    private const char Bell = '\u0007';
    private const char StringTerminator = '\u009c';

    private enum State
    {
        Text,

        /// <summary>A carriage return arrived: a line end after it is that line end; anything else writes over the line.</summary>
        CarriageReturn,
        Escape,
        Intermediate,

        /// <summary>CSI: parameter bytes 0-?, intermediate bytes space to /, then one final byte from @ to ~; at most 64 characters in all.</summary>
        Control,

        /// <summary>OSC, DCS, APC, PM, SOS: up to a bell, the string terminator ESC \ or C1 ST; a line end or 4 KiB ends it unfinished.</summary>
        String,
        StringEscape,
    }

    private readonly record struct Style(OutputColor Color, bool Bold);

    private readonly List<StyledLine> _finished = [];
    private readonly StringBuilder _line = new();
    private readonly List<(int Start, Style Style)> _changes = [];
    private readonly char[] _parameters = new char[OutputText.MaxControlSequence];
    private int _parameterCount;
    private long _lineLength;
    private State _state;
    private int _offset;
    private Style _style;
    private int _letGo;
    private long _finishedCharacters;
    private long _firstLine;

    /// <summary>More arrived after the last line there was room for, and was left out.</summary>
    public bool IsCut { get; private set; }

    /// <summary>There is no room for another line. What draws nothing, such as a colour's reset, is still read.</summary>
    private bool IsFull => _firstLine + _finished.Count - _letGo >= mostLines;

    public void Append(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty && !IsCut)
        {
            if (_state == State.Text)
            {
                int special = text.IndexOfAny(Escape, '\r', '\n');
                AppendToLine(special < 0 ? text : text[..special]);
                if (special < 0)
                {
                    return;
                }

                text = text[special..];
            }

            Next(text[0]);
            text = text[1..];
        }
    }

    /// <summary>
    /// The output as it is drawn now. What it ends inside is left out while more can arrive, and drawn as
    /// <see cref="OutputText.UnfinishedMarker"/> when <paramref name="complete"/>.
    /// </summary>
    public OutputSnapshot Read(bool complete)
    {
        StyledLine? newest = NewestLine(complete);
        LetGo(newest?.Text.Length ?? 0);
        ReadOnlySpan<StyledLine> held = CollectionsMarshal.AsSpan(_finished)[_letGo..];
        StyledLine[] lines = new StyledLine[held.Length + (newest is null ? 0 : 1)];
        held.CopyTo(lines);
        if (newest is StyledLine last)
        {
            lines[^1] = last;
        }

        return new OutputSnapshot(lines, _firstLine, EndsLine: newest is null && lines.Length > 0);
    }

    private void Next(char character)
    {
        switch (_state)
        {
            case State.Text:
                TextCharacter(character);
                return;
            case State.CarriageReturn:
                if (character != '\n')
                {
                    ClearLine();
                }

                TextCharacter(character);
                return;
            case State.Escape:
                _offset = 1;
                _parameterCount = 0;
                _state = character switch
                {
                    '[' => State.Control,
                    ']' or 'P' or '_' or '^' or 'X' => State.String,
                    >= ' ' and <= '/' => State.Intermediate,
                    _ => State.Text,
                };
                return;
            case State.Intermediate:
                // Intermediate bytes, then one final byte: ESC ( B, ESC =, ESC 7.
                _state = character is >= ' ' and <= '/' ? State.Intermediate : State.Text;
                return;
            case State.Control:
                _offset++;
                if (character is >= '@' and <= '~')
                {
                    _state = State.Text;
                    if (character == 'm')
                    {
                        _style = Styled(_style, _parameters.AsSpan(0, _parameterCount));
                    }
                }
                else if (character is not (>= ' ' and <= '?') || _offset >= OutputText.MaxControlSequence)
                {
                    Unfinished(character);
                }
                else
                {
                    _parameters[_parameterCount++] = character;
                }

                return;
            case State.String:
                _offset++;
                if (character is Bell or StringTerminator)
                {
                    _state = State.Text;
                }
                else if (character == Escape)
                {
                    _state = State.StringEscape;
                }
                else if (character == '\n' || IsPastStringBound)
                {
                    Unfinished(character);
                }

                return;
            case State.StringEscape:
                if (character == '\\')
                {
                    _state = State.Text;
                    return;
                }

                if (IsPastStringBound)
                {
                    Unfinished(Escape);
                }
                else
                {
                    _state = State.String;
                }

                Next(character);
                return;
            default:
                throw new InvalidOperationException("No such state.");
        }
    }

    private bool IsPastStringBound => _offset > 1 + OutputText.MaxStringSequence;

    private void TextCharacter(char character)
    {
        _state = State.Text;
        switch (character)
        {
            case Escape:
                _state = State.Escape;
                return;
            case '\r':
                _state = State.CarriageReturn;
                return;
            case '\n':
                Finish();
                return;
            default:
                AppendToLine([character]);
                return;
        }
    }

    /// <summary>The sequence stopped before its end: that is shown, and what stopped it is read as text.</summary>
    private void Unfinished(char character)
    {
        AppendToLine(OutputText.UnfinishedMarker);
        TextCharacter(character);
    }

    private void AppendToLine(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        if (IsFull)
        {
            IsCut = true;
            return;
        }

        int room = OutputText.MaxLineCharacters - _line.Length;
        if (room > 0)
        {
            if (_style != (_changes.Count == 0 ? default : _changes[^1].Style))
            {
                _changes.Add((_line.Length, _style));
            }

            _line.Append(text[..Math.Min(room, text.Length)]);
        }

        _lineLength += text.Length;
    }

    private void ClearLine()
    {
        _line.Clear();
        _changes.Clear();
        _lineLength = 0;
    }

    private void Finish()
    {
        if (IsFull)
        {
            IsCut = true;
            return;
        }

        StyledLine line = Shown();
        _finished.Add(line);
        _finishedCharacters += line.Text.Length + 1;
        ClearLine();
        LetGo(newest: 0);
    }

    /// <summary>Lets whole lines go at the start until what is held fits the window. A finished line is let go only when another is after it.</summary>
    private void LetGo(int newest)
    {
        while (_finishedCharacters + newest > window && _finished.Count - _letGo > (newest > 0 ? 0 : 1))
        {
            _finishedCharacters -= _finished[_letGo].Text.Length + 1;
            _finished[_letGo] = default;
            _letGo++;
            _firstLine++;
        }

        if (_letGo > 256 && _letGo > _finished.Count / 2)
        {
            _finished.RemoveRange(0, _letGo);
            _letGo = 0;
        }
    }

    /// <summary>The line being written, as it is drawn now; null when nothing is on it.</summary>
    private StyledLine? NewestLine(bool complete)
    {
        int markers = _state switch
        {
            State.StringEscape => (IsPastStringBound ? 1 : 0) + (complete ? 1 : 0),
            State.Text or State.CarriageReturn => 0,
            _ => complete ? 1 : 0,
        };
        (int length, long lineLength, int changes) = (_line.Length, _lineLength, _changes.Count);
        for (int marker = 0; marker < markers; marker++)
        {
            AppendToLine(OutputText.UnfinishedMarker);
        }

        StyledLine? newest = _lineLength == 0 ? null : Shown();
        _line.Length = length;
        _lineLength = lineLength;
        _changes.RemoveRange(changes, _changes.Count - changes);
        return newest;
    }

    /// <summary>The line as it is drawn: cut when it is long, then its hidden characters as codes, with its runs counted in what is shown.</summary>
    private StyledLine Shown()
    {
        string raw = _line.ToString();
        string marker = string.Empty;
        if (_lineLength > OutputText.MaxLineCharacters)
        {
            raw = raw[..OutputText.Cut(raw)];
            marker = OutputText.CutMarker(_lineLength - raw.Length);
        }

        if (_changes.Count == 0)
        {
            return new StyledLine(CommandRules.ForDisplay(raw) + marker, []);
        }

        int[] shownAt = new int[raw.Length + 1];
        string shown = CommandRules.ForDisplay(raw, shownAt);
        List<StyledRun> runs = [];
        for (int index = 0; index < _changes.Count; index++)
        {
            (int start, Style style) = _changes[index];
            int from = shownAt[Math.Min(start, raw.Length)];
            int to = index + 1 < _changes.Count ? shownAt[Math.Min(_changes[index + 1].Start, raw.Length)] : shown.Length;
            if (style != default && to > from)
            {
                runs.Add(new StyledRun(from, to - from, style.Color, style.Bold));
            }
        }

        return new StyledLine(shown + marker, runs.Count == 0 ? [] : [.. runs]);
    }

    /// <summary>
    /// A colour sequence (SGR) over the style before it: the palette's colours, bold, and their resets. A 256 or true colour is the plain text
    /// colour; a background, or any other style, is read past.
    /// </summary>
    private static Style Styled(Style style, ReadOnlySpan<char> parameters)
    {
        if (parameters.ContainsAnyExceptInRange('0', ';'))
        {
            // Private parameters or an intermediate byte: not a colour sequence.
            return style;
        }

        int skip = 0;
        bool takesColour = false;
        foreach (Range part in parameters.Split(';'))
        {
            ReadOnlySpan<char> parameter = parameters[part];
            int colon = parameter.IndexOf(':');
            int code = NumberOf(colon < 0 ? parameter : parameter[..colon]);
            if (takesColour)
            {
                // After 38, 48 or 58: 5 and an index, or 2 and three parts.
                takesColour = false;
                skip = code switch { 5 => 1, 2 => 3, _ => 0 };
            }
            else if (skip > 0)
            {
                skip--;
            }
            else if (code is 38 or 48 or 58)
            {
                takesColour = colon < 0;
                style = code == 38 ? style with { Color = OutputColor.Default } : style;
            }
            else if (colon < 0)
            {
                style = code switch
                {
                    0 => default,
                    1 => style with { Bold = true },
                    22 => style with { Bold = false },
                    >= 31 and <= 36 => style with { Color = OutputColor.Red + (code - 31) },
                    >= 91 and <= 96 => style with { Color = OutputColor.BrightRed + (code - 91) },
                    97 => style with { Color = OutputColor.BrightWhite },
                    30 or 37 or 39 or 90 => style with { Color = OutputColor.Default },
                    _ => style,
                };
            }
        }

        return style;
    }

    /// <summary>An omitted number is 0; one too long to be a code is none.</summary>
    private static int NumberOf(ReadOnlySpan<char> digits) =>
        digits.IsEmpty ? 0 : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : -1;
}
