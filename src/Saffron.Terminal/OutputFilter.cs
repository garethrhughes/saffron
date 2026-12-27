using System.Buffers;
using System.Globalization;
using System.Text;

namespace Saffron.Terminal;

/// <summary>
/// What a program prints, looked at before the engine sees it (feature 0045, AC-13, AC-13b, AC-7a). Text passes as it is. A control sequence passes only when Saffron has decided on it, and always whole
/// and in its plain form; everything else is dropped here: titles, folders, clipboard, notifications, files, images, links' addresses, window operations, other keyboards, and whatever a program or a new
/// version of the engine thinks of next. So what the engine would do with those doesn't matter, and nothing of theirs is kept. One for each shell, used by its thread alone.
/// </summary>
/// <remarks>The engine and this read the same bytes. They can't come to disagree on where a sequence ends, because the engine is given no bytes of a sequence but those written here.</remarks>
internal sealed class OutputFilter(UnderlineColours? underlines = null)
{
    /// <summary>The longest control sequence let through; a longer one is dropped to its end, and none of it is kept.</summary>
    private const int MostSequenceBytes = 1024;

    private const byte Escape = 0x1B;
    private const byte Bell = 0x07;
    private const byte Cancel = 0x18;
    private const byte Substitute = 0x1A;
    private const byte Delete = 0x7F;

    /// <summary>The first byte of U+0080 to U+00BF in UTF-8. It is never inside another character, so after it a byte below 0xA0 is one of the 32 one-character controls.</summary>
    private const byte ControlLead = 0xC2;

    private const int BracketedPaste = 2004;
    private const int UnderlineColour = 58;

    private static readonly SearchValues<byte> Introducers = SearchValues.Create([Escape, ControlLead]);

    private static readonly SearchValues<char> NumberCharacters = SearchValues.Create("0123456789;:");

    /// <summary>Cursor saved and restored, index, next line, tab set, reverse index, reset, keypad, shifts, character sets of ASCII and lines, the alignment screen. Not: double-width lines, eight-bit answers, "identify".</summary>
    private static readonly HashSet<string> Escapes = new(StringComparer.Ordinal)
    {
        "7", "8", "D", "E", "H", "M", "c", "=", ">", "N", "O", "n", "o", "|", "}", "~", "(0", "(A", "(B", ")0", ")A", ")B", "*0", "*A", "*B", "+0", "+A", "+B", "#8",
    };

    /// <summary>Those that move, erase, insert, delete, scroll, and set how text looks; and the questions whose answers are the engine's own fixed words and numbers.</summary>
    private static readonly HashSet<string> Sequences = new(StringComparer.Ordinal)
    {
        "@", "A", "B", "C", "D", "E", "F", "G", "`", "a", "e", "H", "I", "J", "?J", "K", "?K", "L", "M", "P", "S", "T", "X", "Z", "b", "d", "f", "g", "r", "s", "u",
        "c", ">c", "=c", ">q", " q", "!p", "$v", "$r", "$t", "$x", "$z", "${", "'}", "'~", "\"q",
    };

    /// <summary>
    /// The modes a program may turn on and off: cursor keys, reversed screen, origin, wrap, cursor blinking and shown, reverse wrap, keypad, side margins, the other screen, the mouse (reports in the form that has no limit),
    /// focus, bracketed paste, a screen drawn at once, and characters of several code points. Not: 132 columns, VT52, any way of reporting that Saffron doesn't have.
    /// </summary>
    private static readonly HashSet<int> PrivateModes = [1, 5, 6, 7, 9, 12, 25, 45, 47, 66, 69, 1000, 1002, 1003, 1004, 1006, 1007, 1047, 1048, 1049, BracketedPaste, 2026, 2027];

    /// <summary>Insert, and a line feed that also returns.</summary>
    private static readonly HashSet<int> Modes = [4, 20];

    /// <summary>DECRQSS: the looks, the scroll region, the cursor's shape, the conformance level, protection and side margins, asked back.</summary>
    private static readonly HashSet<string> Settings = new(StringComparer.Ordinal) { "m", "r", " q", "\"p", "\"q", "s" };

    /// <summary>XTGETTCAP: the names whose answer is a fixed word. Not the clipboard's (<c>Ms</c>), which Saffron doesn't have.</summary>
    private static readonly HashSet<string> Capabilities = new(StringComparer.Ordinal) { "TN", "Co", "colors", "RGB", "Tc", "Smulx", "Setulc", "setrgbf", "setrgbb" };

    private readonly ArrayBufferWriter<byte> _passed = new(32 * 1024);
    private readonly byte[] _sequence = new byte[MostSequenceBytes];
    private readonly UnderlineColours _underlines = underlines ?? UnderlineColours.OfAllShells;

    private int _length;
    private bool _tooLong;
    private State _state;

    private enum State
    {
        Text,

        /// <summary>After <see cref="ControlLead"/>: the next byte says whether it is a control.</summary>
        Lead,
        Escaped,
        Control,
        System,
        Device,

        /// <summary>A string nothing of which is ever let through.</summary>
        Ignored,

        /// <summary>After an escape in a string: a backslash ends it, anything else starts another sequence.</summary>
        SystemEscaped,
        DeviceEscaped,
        IgnoredEscaped,
        SystemLead,
        DeviceLead,
        IgnoredLead,
    }

    /// <summary>A program turned bracketed paste on or off, in the order it did.</summary>
    public event Action<bool>? BracketedPasteSet;

    /// <summary>A program said that a prompt begins, or a command (OSC 133). Only that is told: nothing of it is passed, and the command's text in it isn't passed on.</summary>
    public event Action<ShellMark>? Marked;

    /// <summary>A program reset the terminal: every line is blanked where it is.</summary>
    public event Action? Reset;

    /// <summary>How much of what <see cref="Pass"/> gives next is there already.</summary>
    public int Passed => _passed.WrittenCount;

    /// <summary>An answer to a program that the engine isn't asked for: only ever that a mode isn't known.</summary>
    public event Action<string>? Answered;

    /// <summary>What of <paramref name="output"/>, and of what was held back before, the engine is to read. Good until the next call.</summary>
    public ReadOnlySpan<byte> Pass(ReadOnlySpan<byte> output)
    {
        _passed.ResetWrittenCount();
        int index = 0;
        while (index < output.Length)
        {
            if (_state == State.Text)
            {
                ReadOnlySpan<byte> rest = output[index..];
                int next = rest.IndexOfAny(Introducers);
                if (next < 0)
                {
                    Write(rest);
                    break;
                }

                Write(rest[..next]);
                _state = rest[next] == Escape ? State.Escaped : State.Lead;
                _length = 0;
                _tooLong = false;
                index += next + 1;
                continue;
            }

            if (Take(output[index]))
            {
                index++;
            }
        }

        return _passed.WrittenSpan;
    }

    /// <summary>One byte within a sequence. False: the byte isn't the sequence's, and is read again as text.</summary>
    private bool Take(byte value)
    {
        switch (_state)
        {
            case State.Lead:
                return AfterLead(value);
            case State.Escaped:
                return AfterEscape(value);
            case State.Control:
                return InControl(value);
            case State.System:
            case State.Device:
            case State.Ignored:
                InString(value);
                return true;
            case State.SystemEscaped:
            case State.DeviceEscaped:
            case State.IgnoredEscaped:
                if (value == (byte)'\\')
                {
                    EndString(_state - State.SystemEscaped + State.System);
                    return true;
                }

                Begin(State.Escaped);
                return false;
            default:
                return InStringAfterLead(value);
        }
    }

    private bool AfterLead(byte value)
    {
        if (value is < 0x80 or >= 0xA0)
        {
            Write([ControlLead]);
            _state = State.Text;
            return false;
        }

        // 0x80 to 0x9F: the same as an escape and the character 0x40 below it. Those that stand for a movement, or begin a sequence, are kept.
        Begin(State.Escaped);
        char name = (char)(value - 0x40);
        if (name is 'D' or 'E' or 'H' or 'M' or 'P' or '[' or ']' or 'X' or '^' or '_')
        {
            AfterEscape((byte)name);
        }
        else
        {
            _state = State.Text;
        }

        return true;
    }

    private bool AfterEscape(byte value)
    {
        switch (value)
        {
            case Escape:
                Begin(State.Escaped);
                return true;
            case Cancel or Substitute:
                _state = State.Text;
                return true;
            case < 0x20:
                Write([value]);
                return true;
            case Delete:
                return true;
            case >= 0x80:
                _state = State.Text;
                return false;
            case < 0x30:
                Keep(value);
                return true;
        }

        if (_length == 0)
        {
            State? begun = (char)value switch
            {
                '[' => State.Control,
                ']' => State.System,
                'P' => State.Device,
                'X' or '^' or '_' => State.Ignored,
                _ => null,
            };
            if (begun is State kind)
            {
                Begin(kind);
                return true;
            }
        }

        Keep(value);
        _state = State.Text;
        string name = Kept();
        if (!_tooLong && Escapes.Contains(name))
        {
            Write([Escape]);
            Write(_sequence.AsSpan(0, _length));
            if (name == "c")
            {
                BracketedPasteSet?.Invoke(false);
                Reset?.Invoke();
            }
        }

        return true;
    }

    private bool InControl(byte value)
    {
        switch (value)
        {
            case Escape:
                Begin(State.Escaped);
                return true;
            case Cancel or Substitute:
                _state = State.Text;
                return true;
            case < 0x20:
                // As every terminal does: a control character inside a sequence is done at once, and the sequence goes on.
                Write([value]);
                return true;
            case Delete:
                return true;
            case >= 0x80:
                _state = State.Text;
                return false;
            case < 0x40:
                Keep(value);
                return true;
        }

        _state = State.Text;
        if (!_tooLong)
        {
            EndControl((char)value);
        }

        return true;
    }

    private void EndControl(char final)
    {
        string body = Kept();
        int from = body.Length > 0 && body[0] is '<' or '=' or '>' or '?' ? 1 : 0;
        int to = body.Length;
        while (to > from && body[to - 1] is >= ' ' and <= '/')
        {
            to--;
        }

        string numbers = body[from..to];
        if (numbers.AsSpan().ContainsAnyExcept(NumberCharacters))
        {
            return;
        }

        string name = $"{body[..from]}{body[to..]}{final}";
        switch (name)
        {
            case "m":
                PassLooks(numbers);
                break;
            case "h" or "l" or "?h" or "?l":
                PassModes(name, numbers);
                break;
            case "$p" or "?$p":
                PassModeQuestion(name, numbers);
                break;
            case "n" when numbers is "5" or "6":
            case "?n" when numbers is "6":
                PassControl(body, final);
                break;
            default:
                if (Sequences.Contains(name))
                {
                    PassControl(body, final);
                }

                break;
        }
    }

    private void PassModes(string name, string numbers)
    {
        bool isPrivate = name.Length == 2;
        List<int> kept = [.. Numbers(numbers).Where((isPrivate ? PrivateModes : Modes).Contains)];
        if (kept.Count == 0)
        {
            return;
        }

        PassControl((isPrivate ? "?" : string.Empty) + string.Join(';', kept.Select(mode => mode.ToString(CultureInfo.InvariantCulture))), name[^1]);
        foreach (int mode in kept.Where(mode => isPrivate && mode == BracketedPaste))
        {
            BracketedPasteSet?.Invoke(name[^1] == 'h');
        }
    }

    private void PassModeQuestion(string name, string numbers)
    {
        if (Numbers(numbers) is not [int mode])
        {
            return;
        }

        bool isPrivate = name.Length == 3;
        string asked = (isPrivate ? "?" : string.Empty) + mode.ToString(CultureInfo.InvariantCulture);
        if ((isPrivate ? PrivateModes : Modes).Contains(mode))
        {
            PassControl(asked + "$", 'p');
        }
        else
        {
            Answered?.Invoke($"\u001b[{asked};0$y");
        }
    }

    private static List<int> Numbers(string numbers)
    {
        List<int> found = [];
        foreach (string part in numbers.Split(';'))
        {
            if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                found.Add(number);
            }
        }

        return found;
    }

    /// <summary>SGR, less any underline colour past the cap.</summary>
    private void PassLooks(string numbers)
    {
        if (!numbers.Contains("58", StringComparison.Ordinal))
        {
            PassControl(numbers, 'm');
            return;
        }

        string[] parts = numbers.Split(';');
        List<string> kept = [];
        for (int index = 0; index < parts.Length;)
        {
            // A colour given with colons is one part; with semicolons it is the next two (one of the 256) or four (red, green and blue).
            bool isColour = parts[index] is "38" or "48" or "58";
            int length = !isColour || index + 1 >= parts.Length ? 1 : parts[index + 1] switch { "5" => 3, "2" => 5, _ => 1 };
            string[] whole = [.. parts.Skip(index).Take(length)];
            bool isExactUnderline = whole[0].StartsWith("58:2", StringComparison.Ordinal) || (whole[0] == "58" && length == 5);
            if (!isExactUnderline || _underlines.MayUse(string.Join(';', whole)))
            {
                kept.AddRange(whole);
            }

            index += length;
        }

        // An empty one means "as at first", which isn't what a sequence with one colour left out said.
        if (kept.Count > 0)
        {
            PassControl(string.Join(';', kept), 'm');
        }
    }

    private void InString(byte value)
    {
        switch (value)
        {
            case Escape:
                _state = _state - State.System + State.SystemEscaped;
                break;
            case ControlLead:
                _state = _state - State.System + State.SystemLead;
                break;
            case Cancel or Substitute:
                _state = State.Text;
                break;
            case Bell when _state == State.System:
                EndString(State.System);
                break;
            default:
                if (_state != State.Ignored)
                {
                    Keep(value);
                }

                break;
        }
    }

    private bool InStringAfterLead(byte value)
    {
        State kind = _state - State.SystemLead + State.System;
        if (value == 0x9C)
        {
            EndString(kind);
            return true;
        }

        _state = kind;
        if (kind != State.Ignored)
        {
            Keep(ControlLead);
        }

        return false;
    }

    private void EndString(State kind)
    {
        _state = State.Text;
        if (kind == State.System && MarkIn(_sequence.AsSpan(0, _length)) is ShellMark mark)
        {
            // However long it is: the name comes first.
            Marked?.Invoke(mark);
            return;
        }

        if (_tooLong || kind == State.Ignored)
        {
            return;
        }

        string body = Kept();
        string? passed = kind == State.System ? SystemString(body) : DeviceString(body);
        if (passed is not null)
        {
            Write(Encoding.ASCII.GetBytes($"\u001b{passed}\u001b\\"));
        }
    }

    private static ShellMark? MarkIn(ReadOnlySpan<byte> body)
    {
        ReadOnlySpan<byte> name = "133;"u8;
        if (!body.StartsWith(name) || body.Length == name.Length || (body.Length > name.Length + 1 && body[name.Length + 1] != (byte)';'))
        {
            return null;
        }

        return body[name.Length] switch { (byte)'A' => ShellMark.Prompt, (byte)'C' => ShellMark.Command, _ => null };
    }

    /// <summary>Only the questions for the theme's colours: a program can't change them, so none are set or put back.</summary>
    private static string? SystemString(string body)
    {
        string[] parts = body.Split(';');
        bool isQuestion = parts[0] switch
        {
            "10" or "11" or "12" => parts.Length > 1 && parts.Skip(1).All(part => part == "?"),
            "4" => parts.Length > 1 && parts.Length % 2 == 1 && parts.Skip(1).Index()
                .All(part => part.Index % 2 == 1 ? part.Item == "?" : byte.TryParse(part.Item, NumberStyles.None, CultureInfo.InvariantCulture, out _)),
            _ => false,
        };
        return isQuestion ? "]" + body : null;
    }

    private static string? DeviceString(string body)
    {
        if (body.StartsWith("$q", StringComparison.Ordinal))
        {
            return Settings.Contains(body[2..]) ? "P" + body : null;
        }

        if (!body.StartsWith("+q", StringComparison.Ordinal))
        {
            return null;
        }

        string known = string.Join(';', body[2..].Split(';').Where(name => FromHex(name) is string plain && Capabilities.Contains(plain)));
        return known.Length > 0 ? "P+q" + known : null;
    }

    private static string? FromHex(string name) =>
        name.Length > 0 && name.Length % 2 == 0 && name.All(char.IsAsciiHexDigit) ? Encoding.Latin1.GetString(Convert.FromHexString(name)) : null;

    private void Begin(State state)
    {
        _state = state;
        _length = 0;
        _tooLong = false;
    }

    private void Keep(byte value)
    {
        if (_length == _sequence.Length)
        {
            _tooLong = true;
            return;
        }

        _sequence[_length++] = value;
    }

    private string Kept() => Encoding.Latin1.GetString(_sequence, 0, _length);

    private void PassControl(string body, char final) => Write(Encoding.ASCII.GetBytes($"\u001b[{body}{final}"));

    private void Write(ReadOnlySpan<byte> bytes) => _passed.Write(bytes);
}

/// <summary>What a shell says of its own accord with OSC 133.</summary>
internal enum ShellMark
{
    /// <summary>A prompt begins.</summary>
    Prompt,

    /// <summary>The line was taken, and what it says is run.</summary>
    Command,
}

/// <summary>
/// The underline colours programs have named, for all shells together: the engine keeps each for as long as Saffron runs, up to a million of them, so Saffron lets it see
/// far fewer (AC-7a).
/// </summary>
internal sealed class UnderlineColours(int most)
{
    private const int Most = 4096;

    private readonly Lock _gate = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public static UnderlineColours OfAllShells { get; } = new(Most);

    public bool MayUse(string colour)
    {
        lock (_gate)
        {
            return _seen.Contains(colour) || (_seen.Count < most && _seen.Add(colour));
        }
    }
}
