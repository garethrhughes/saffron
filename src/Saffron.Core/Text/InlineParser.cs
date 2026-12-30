using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using Saffron.Contracts.Threads;

namespace Saffron.Core.Text;

/// <summary>How much of one block may still be made into links and spans (feature 0041, AC-7). A table's cells share one.</summary>
internal sealed class InlineBudget
{
    public const int MostLinks = 200;
    public const int MostSpans = 2000;

    public int Links { get; set; } = MostLinks;

    public int Spans { get; set; } = MostSpans;
}

/// <summary>
/// The styles and links in a block's text (feature 0041), close to GitHub's Markdown. It reads the text once into pieces,
/// pairs the markers with a list of open ones, and writes the spans: there is no recursion, and each step moves forward or
/// drops a marker for good, so the work grows linearly with the text (AC-4). What pairs with nothing stays as its source.
/// </summary>
internal sealed class InlineParser
{
    private const int MostParentheses = 32;
    private const string TrailingPunctuation = "?!.,:;*_~'\"…”’»。，";

    private static readonly SearchValues<char> AddressEnds = SearchValues.Create("<>`\"\\|");

    private enum PieceKind { Text, Code, Address, Marker, LinkStart, LinkEnd }

    /// <summary>Where a link leads, whether or not it may be opened.</summary>
    /// <param name="Link">The link, when it may be opened.</param>
    /// <param name="Written">The address with its escapes and entities decoded.</param>
    private sealed record Target(TextLink? Link, string Written, string? Title, bool IsImage)
    {
        /// <summary>It is an image, or a link with one in it.</summary>
        public bool HasImage { get; set; } = IsImage;
    }

    private sealed class Piece(PieceKind kind, string text)
    {
        public PieceKind Kind { get; set; } = kind;

        public string Text { get; } = text;

        public Target? Target { get; set; }

        // The rest is for a run of markers: how many are left, what they open and close, and the open runs beside it.
        public int Order { get; init; }

        public int Count { get; set; } = text.Length;

        public bool CanOpen { get; init; }

        public bool CanClose { get; init; }

        public SpanStyles Opens { get; set; }

        public SpanStyles Closes { get; set; }

        public Piece? Previous { get; set; }

        public Piece? Next { get; set; }

        public char Marker => Text[0];
    }

    /// <summary>How many times each style is on.</summary>
    private readonly record struct SpanStyles(int Strong, int Emphasis, int Struck)
    {
        public static SpanStyles operator +(SpanStyles left, SpanStyles right) => new(left.Strong + right.Strong, left.Emphasis + right.Emphasis, left.Struck + right.Struck);

        public static SpanStyles operator -(SpanStyles left, SpanStyles right) => new(left.Strong - right.Strong, left.Emphasis - right.Emphasis, left.Struck - right.Struck);

        public SpanStyle Style => (Strong > 0 ? SpanStyle.Strong : SpanStyle.None) | (Emphasis > 0 ? SpanStyle.Emphasis : SpanStyle.None) | (Struck > 0 ? SpanStyle.Strikethrough : SpanStyle.None);
    }

    private readonly record struct Bracket(Piece Piece, bool IsImage, Piece? LastMarker);

    private readonly string _text;
    private readonly InlineBudget _budget;
    private readonly StepCount _steps;
    private readonly BacktickRuns _ticks;
    private readonly StringBuilder _plain = new();

    /// <summary>How many spaces and tabs <see cref="_plain"/> ends with.</summary>
    private int _blanks;
    private readonly List<Piece> _pieces = [];
    private readonly Stack<Bracket> _brackets = new();
    private readonly int[] _openersBottom = new int[13];
    private Piece? _firstMarker;
    private Piece? _lastMarker;
    private int _order;

    /// <summary>The open brackets below this height can't begin a link any more: they hold one, and a link holds no link.</summary>
    private int _spentBrackets;

    private InlineParser(string text, InlineBudget budget, StepCount steps)
    {
        _text = text;
        _budget = budget;
        _steps = steps;
        _ticks = new BacktickRuns(text, steps);
    }

    /// <summary>The spans of <paramref name="text"/>; null when it holds more links or spans than <paramref name="budget"/> allows.</summary>
    public static IReadOnlyList<TextSpan>? Parse(string text, InlineBudget budget, StepCount steps)
    {
        InlineParser parser = new(text.Trim(' ', '\t', '\n'), budget, steps);
        if (!parser.Read())
        {
            return null;
        }

        parser.Pair(null);
        List<TextSpan> spans = new Writer(parser._pieces, steps).Write();
        budget.Spans -= spans.Count;
        return budget.Spans < 0 ? null : spans;
    }

    private bool Read()
    {
        int at = 0;
        while (at < _text.Length)
        {
            char c = _text[at];
            int used = c switch
            {
                '\\' => Escape(at),
                '`' => Code(at),
                '*' or '_' or '~' => Marker(at),
                '[' => Open(at, isImage: false),
                '!' when at + 1 < _text.Length && _text[at + 1] == '[' => Open(at, isImage: true),
                ']' => Close(at),
                '<' => BracketedAddress(at),
                'h' or 'H' => BareAddress(at),
                '&' => Entity(at),
                '\n' => LineBreak(),
                _ => 0,
            };
            if (used == 0)
            {
                Plain([c]);
                used = 1;
            }

            _steps.Add(used);
            at += used;
            if (_budget.Links < 0)
            {
                return false;
            }
        }

        FlushPlain();
        return true;
    }

    private int Escape(int at)
    {
        if (at + 1 >= _text.Length)
        {
            return 0;
        }

        char next = _text[at + 1];
        if (next == '\n')
        {
            // A hard line break: the line feed that follows is one already (D-2).
            return 1;
        }

        if (!char.IsAscii(next) || !(char.IsPunctuation(next) || char.IsSymbol(next)))
        {
            return 0;
        }

        Plain([next]);
        return 2;
    }

    private int LineBreak()
    {
        _plain.Length -= _blanks;
        Plain("\n");
        return 1;
    }

    /// <summary>Adds to the plain text and keeps count of the blanks at its end, so that a line's end never walks back over them.</summary>
    private void Plain(ReadOnlySpan<char> text)
    {
        int kept = text.TrimEnd(" \t").Length;
        _blanks = text.Length - kept + (kept == 0 ? _blanks : 0);
        _plain.Append(text);
    }

    private int Code(int at)
    {
        int ticks = BacktickRuns.Run(_text, at);
        int close = _ticks.Close(at, ticks);
        if (close < 0)
        {
            Plain(_text.AsSpan(at, ticks));
            return ticks;
        }

        string code = _text[(at + ticks)..close].Replace('\n', ' ');
        if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().ContainsAnyExcept(' '))
        {
            code = code[1..^1];
        }

        Add(new Piece(PieceKind.Code, code));
        return close + ticks - at;
    }

    private int Entity(int at)
    {
        if (HtmlEntities.Read(_text, at, out int length) is not { } decoded)
        {
            return 0;
        }

        Plain(decoded);
        return length;
    }

    private int Marker(int at)
    {
        char marker = _text[at];
        int count = BacktickRuns.Run(_text, at);
        char before = at == 0 ? '\n' : _text[at - 1];
        char after = at + count < _text.Length ? _text[at + count] : '\n';
        bool spaceBefore = char.IsWhiteSpace(before);
        bool spaceAfter = char.IsWhiteSpace(after);
        bool signBefore = char.IsPunctuation(before) || char.IsSymbol(before);
        bool signAfter = char.IsPunctuation(after) || char.IsSymbol(after);
        bool left = !spaceAfter && (!signAfter || spaceBefore || signBefore);
        bool right = !spaceBefore && (!signBefore || spaceAfter || signAfter);
        bool isWord = marker == '_';
        bool canOpen = left && (!isWord || !right || signBefore);
        bool canClose = right && (!isWord || !left || signAfter);
        if ((!canOpen && !canClose) || (marker == '~' && count != 2))
        {
            Plain(_text.AsSpan(at, count));
            return count;
        }

        Piece piece = new(PieceKind.Marker, new string(marker, count)) { Order = ++_order, CanOpen = canOpen, CanClose = canClose, Previous = _lastMarker };
        if (_lastMarker is null)
        {
            _firstMarker = piece;
        }
        else
        {
            _lastMarker.Next = piece;
        }

        _lastMarker = piece;
        Add(piece);
        return count;
    }

    private int Open(int at, bool isImage)
    {
        Piece piece = new(PieceKind.Text, isImage ? "![" : "[");
        Add(piece);
        _brackets.Push(new Bracket(piece, isImage, _lastMarker));
        return piece.Text.Length;
    }

    private int Close(int at)
    {
        if (_brackets.Count == 0)
        {
            return 0;
        }

        Bracket open = _brackets.Pop();
        bool isSpent = !open.IsImage && _brackets.Count < _spentBrackets;
        _spentBrackets = Math.Min(_spentBrackets, _brackets.Count);
        if (isSpent || at + 1 >= _text.Length || _text[at + 1] != '(' || !TryTarget(at + 2, out int end, out string written, out string? title))
        {
            return 0;
        }

        _budget.Links--;
        title = title is null ? null : HiddenCharacters.Replace(title);
        Target target = new(LinkAddress.Read(written, title), written, title, open.IsImage);
        Pair(open.LastMarker);
        open.Piece.Kind = PieceKind.LinkStart;
        Add(new Piece(PieceKind.LinkEnd, string.Empty) { Target = target });
        if (!open.IsImage)
        {
            _spentBrackets = _brackets.Count;
        }

        return end - at;
    }

    /// <summary>What follows <c>](</c>: an address, perhaps a title, and the closing parenthesis, all on one line.</summary>
    private bool TryTarget(int at, out int end, out string address, out string? title)
    {
        (end, address, title) = (0, string.Empty, null);
        at = SkipSpaces(at);
        int start = at;
        bool isBracketed = at < _text.Length && _text[at] == '<';
        at = isBracketed ? BracketedEnd(at + 1) : RawEnd(at);
        if (at <= start)
        {
            return false;
        }

        address = Decoded(isBracketed ? _text[(start + 1)..at] : _text[start..at]);
        at += isBracketed ? 1 : 0;
        int afterSpaces = SkipSpaces(at);
        if (afterSpaces > at && afterSpaces < _text.Length && _text[afterSpaces] is '"' or '\'' or '(')
        {
            int titleEnd = TitleEnd(afterSpaces + 1, _text[afterSpaces] == '(' ? ')' : _text[afterSpaces]);
            if (titleEnd < 0)
            {
                return false;
            }

            title = Decoded(_text[(afterSpaces + 1)..titleEnd]);
            afterSpaces = SkipSpaces(titleEnd + 1);
        }

        end = afterSpaces + 1;
        return address.Length > 0 && afterSpaces < _text.Length && _text[afterSpaces] == ')';
    }

    private int SkipSpaces(int at)
    {
        while (at < _text.Length && _text[at] is ' ' or '\t')
        {
            at++;
            _steps.Add();
        }

        return at;
    }

    /// <summary>The place of the <c>></c> that ends a bracketed address, or -1.</summary>
    private int BracketedEnd(int at)
    {
        for (; at < _text.Length && _text[at] is not ('\n' or '<'); at++)
        {
            _steps.Add();
            if (_text[at] == '>')
            {
                return at;
            }

            at += IsEscape(at) ? 1 : 0;
        }

        return -1;
    }

    /// <summary>Where an address without brackets ends: at white space, or at a parenthesis it didn't open. -1 when too many are open.</summary>
    private int RawEnd(int at)
    {
        int depth = 0;
        for (; at < _text.Length && !char.IsWhiteSpace(_text[at]) && !char.IsControl(_text[at]); at++)
        {
            _steps.Add();
            if (IsEscape(at))
            {
                at++;
            }
            else if (_text[at] == '(')
            {
                if (++depth > MostParentheses)
                {
                    return -1;
                }
            }
            else if (_text[at] == ')' && --depth < 0)
            {
                return at;
            }
        }

        return depth == 0 ? at : -1;
    }

    private int TitleEnd(int at, char close)
    {
        for (; at < _text.Length && _text[at] != '\n'; at++)
        {
            _steps.Add();
            if (_text[at] == close)
            {
                return at;
            }

            if (close == ')' && _text[at] == '(')
            {
                return -1;
            }

            at += IsEscape(at) ? 1 : 0;
        }

        return -1;
    }

    private bool IsEscape(int at) => _text[at] == '\\' && at + 1 < _text.Length && char.IsAscii(_text[at + 1]) && (char.IsPunctuation(_text[at + 1]) || char.IsSymbol(_text[at + 1]));

    /// <summary>An address or a title with its escapes and entities read.</summary>
    private string Decoded(string source, bool withEscapes = true)
    {
        _steps.Add(source.Length);
        if (source.AsSpan().IndexOfAny('\\', '&') < 0)
        {
            return source;
        }

        StringBuilder decoded = new(source.Length);
        for (int at = 0; at < source.Length; at++)
        {
            if (withEscapes && source[at] == '\\' && at + 1 < source.Length && char.IsAscii(source[at + 1]) && (char.IsPunctuation(source[at + 1]) || char.IsSymbol(source[at + 1])))
            {
                decoded.Append(source[++at]);
            }
            else if (source[at] == '&' && HtmlEntities.Read(source, at, out int length) is { } entity)
            {
                decoded.Append(entity);
                at += length - 1;
            }
            else
            {
                decoded.Append(source[at]);
            }
        }

        return decoded.ToString();
    }

    /// <summary><c>&lt;https://…&gt;</c>. Anything else in angle brackets is text (ADR 0084, point 5).</summary>
    private int BracketedAddress(int at)
    {
        int start = at + 1;
        int end = start + LinkAddress.SchemeLength(_text, start);
        if (end == start)
        {
            return 0;
        }

        while (end < _text.Length && !char.IsWhiteSpace(_text[end]) && _text[end] is not ('<' or '>'))
        {
            end++;
            _steps.Add();
        }

        if (end >= _text.Length || _text[end] != '>')
        {
            return 0;
        }

        AddAddress(_text[start..end], source: _text[at..(end + 1)]);
        return end + 1 - at;
    }

    private int BareAddress(int at)
    {
        int scheme = LinkAddress.SchemeLength(_text, at);
        if (scheme == 0 || (at > 0 && char.IsLetterOrDigit(_text[at - 1])))
        {
            return 0;
        }

        int end = at + scheme;
        int brackets = 0;
        int parentheses = 0;
        for (; end < _text.Length; end++)
        {
            char c = _text[end];
            _steps.Add();
            if (char.IsWhiteSpace(c) || char.IsControl(c) || AddressEnds.Contains(c) || (c == ']' && brackets == 0))
            {
                break;
            }

            brackets += c switch { '[' => 1, ']' => -1, _ => 0 };
            parentheses += c switch { '(' => 1, ')' => -1, _ => 0 };
        }

        // An address that ends a sentence, or stands in parentheses, doesn't own the sign after it.
        while (end > at + scheme && (TrailingPunctuation.Contains(_text[end - 1], StringComparison.Ordinal) || (_text[end - 1] == ')' && parentheses < 0)))
        {
            end--;
            parentheses += _text[end] == ')' ? 1 : 0;
            _steps.Add();
        }

        if (end == at + scheme)
        {
            return 0;
        }

        string source = _text[at..end];
        AddAddress(source, source);
        return end - at;
    }

    private void AddAddress(string address, string source)
    {
        _budget.Links--;
        string written = Decoded(address, withEscapes: false);
        if (_budget.Links >= 0 && LinkAddress.Read(written) is { } link)
        {
            Add(new Piece(PieceKind.Address, written) { Target = new Target(link, written, null, IsImage: false) });
        }
        else
        {
            Plain(source);
        }
    }

    private void Add(Piece piece)
    {
        FlushPlain();
        _pieces.Add(piece);
    }

    private void FlushPlain()
    {
        if (_plain.Length > 0)
        {
            _pieces.Add(new Piece(PieceKind.Text, _plain.ToString()));
            _plain.Clear();
            _blanks = 0;
        }
    }

    /// <summary>
    /// Pairs the markers after <paramref name="bottom"/> and then forgets them, so that none pairs across a link's edge. For
    /// each kind of closer the place below which it found nothing is kept, so the same openers are never searched twice.
    /// </summary>
    private void Pair(Piece? bottom)
    {
        int floor = bottom?.Order ?? 0;
        Array.Fill(_openersBottom, floor);
        Piece? closer = bottom is null ? _firstMarker : bottom.Next;
        while (closer is not null)
        {
            _steps.Add();
            if (!closer.CanClose)
            {
                closer = closer.Next;
                continue;
            }

            int kind = KindOf(closer);
            Piece? opener = closer.Previous;
            while (opener is not null && opener.Order > _openersBottom[kind] && !IsPair(opener, closer))
            {
                _steps.Add();
                opener = opener.Previous;
            }

            if (opener is null || opener.Order <= _openersBottom[kind])
            {
                _openersBottom[kind] = closer.Previous?.Order ?? floor;
                Piece? next = closer.Next;
                if (!closer.CanOpen)
                {
                    Unlink(closer);
                }

                closer = next;
                continue;
            }

            closer = Join(opener, closer);
        }

        _lastMarker = bottom;
        if (bottom is null)
        {
            _firstMarker = null;
        }
        else
        {
            bottom.Next = null;
        }
    }

    /// <summary>Styles what is between the two and takes their inner markers. Returns the next marker to look at.</summary>
    private Piece? Join(Piece opener, Piece closer)
    {
        int used = opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
        SpanStyles style = closer.Marker == '~' ? new SpanStyles(0, 0, 1) : used == 2 ? new SpanStyles(1, 0, 0) : new SpanStyles(0, 1, 0);
        opener.Opens += style;
        closer.Closes += style;
        opener.Count -= used;
        closer.Count -= used;

        // What was open between them can't pair with anything outside.
        opener.Next = closer;
        closer.Previous = opener;
        if (opener.Count == 0)
        {
            Unlink(opener);
        }

        if (closer.Count > 0)
        {
            return closer;
        }

        Piece? next = closer.Next;
        Unlink(closer);
        return next;
    }

    /// <summary>The same marker, unless the lengths say the two belong to different pairs (CommonMark's rule of three).</summary>
    private static bool IsPair(Piece opener, Piece closer) => opener.CanOpen && opener.Marker == closer.Marker
        && ((!opener.CanClose && !closer.CanOpen) || closer.Text.Length % 3 == 0 || (opener.Text.Length + closer.Text.Length) % 3 != 0);

    private static int KindOf(Piece closer) => closer.Marker == '~' ? 12 : (closer.Marker == '*' ? 0 : 6) + (closer.CanOpen ? 3 : 0) + (closer.Text.Length % 3);

    private void Unlink(Piece piece)
    {
        if (piece.Previous is { } previous)
        {
            previous.Next = piece.Next;
        }
        else
        {
            _firstMarker = piece.Next;
        }

        if (piece.Next is { } next)
        {
            next.Previous = piece.Previous;
        }
        else
        {
            _lastMarker = piece.Previous;
        }
    }

    /// <summary>Writes the pieces as spans, one for each stretch of one style and one link.</summary>
    private sealed class Writer(List<Piece> pieces, StepCount steps)
    {
        /// <summary>Before an image, which is drawn as a link: told from what was parsed, and outside the link (DQ-344, G-S1). It proves nothing: a reply can have the same word.</summary>
        private const string BeforeImage = "Image: ";

        private readonly List<TextSpan> _spans = [];
        private readonly StringBuilder _run = new();

        // What a link's text says, for the site it names: with the addresses of the images in it, which stand after it.
        private readonly List<char> _shown = [];
        private readonly StringBuilder _images = new();
        private readonly Stack<(int Start, int Visible, int Spans)> _links = new();
        private SpanStyles _styles;
        private SpanStyle _runStyle;
        private TextLink? _runLink;
        private TextLink? _link;
        private int _visible;

        public List<TextSpan> Write()
        {
            FindOutermostLinks();
            foreach (Piece piece in pieces)
            {
                steps.Add();
                switch (piece.Kind)
                {
                    case PieceKind.Text:
                        Show(piece.Text, _styles.Style, _link);
                        break;
                    case PieceKind.Code:
                        Show(piece.Text, _styles.Style | SpanStyle.Code, _link);
                        break;
                    case PieceKind.Address:
                        Show(piece.Text, _styles.Style, _links.Count > 0 ? _link : piece.Target!.Link);
                        break;
                    case PieceKind.Marker:
                        _styles -= piece.Closes;
                        Show(new string(piece.Marker, piece.Count), _styles.Style, _link);
                        _styles += piece.Opens;
                        break;
                    case PieceKind.LinkStart:
                        // An image in a link is part of that link (G-S4), and the word is outside what is pressed (DQ-516).
                        if (_links.Count == 0 && piece.Target!.HasImage)
                        {
                            Show(BeforeImage, _styles.Style | SpanStyle.Quiet, null);
                        }

                        _link = _links.Count == 0 ? piece.Target!.Link : _link;
                        _links.Push((_shown.Count, _visible, _spans.Count));
                        break;
                    default:
                        EndLink(piece.Target!);
                        break;
                }
            }

            Flush();
            return _spans;
        }

        /// <summary>A link's start is told where it leads by the end it belongs to. Only an image can sit in another link: the outer one is the link.</summary>
        private void FindOutermostLinks()
        {
            Stack<Target> open = new();
            for (int index = pieces.Count - 1; index >= 0; index--)
            {
                steps.Add();
                if (pieces[index].Kind == PieceKind.LinkEnd)
                {
                    open.Push(pieces[index].Target!);
                }
                else if (pieces[index].Kind == PieceKind.LinkStart)
                {
                    Target target = pieces[index].Target = open.Pop();
                    if (target.HasImage && open.TryPeek(out Target? around))
                    {
                        around.HasImage = true;
                    }
                }
            }
        }

        /// <summary>
        /// The address is shown too when there is no other text, when the link can't be opened and so can't say it, and for an image (AC-3, AC-6). An image's stands after its
        /// link and is never pressed; after a link that has the image in it, it says whose it is (DQ-515).
        /// </summary>
        private void EndLink(Target target)
        {
            (int start, int visible, int spans) = _links.Pop();
            string address = target.Link?.Address ?? HiddenCharacters.Replace(target.Written);
            string title = target.Title is null || (target.Link is not null && _links.Count == 0) ? string.Empty : $" \"{target.Title}\"";
            if (_links.Count > 0)
            {
                string named = $" ({address})";
                steps.Add(named.Length);
                _shown.AddRange(named);
                _images.Append(" (image: ").Append(address).Append(title).Append(')');
                return;
            }

            bool isBare = _visible == visible;
            if (isBare)
            {
                Show(address + title, _styles.Style, _link);
            }

            NameOtherHost(start, spans);
            _link = null;
            if (!isBare && (target.Link is null || target.IsImage) && (title.Length > 0 || !IsShown(address, start)))
            {
                Show($" ({address}{title})", _styles.Style | SpanStyle.Quiet | (target.IsImage ? SpanStyle.Code : SpanStyle.None), null);
            }

            Show(_images.ToString(), _styles.Style | SpanStyle.Quiet | SpanStyle.Code, null);
            _images.Clear();
        }

        /// <summary>The link was made before its text was known. Its spans, one instance for them all, get the one that says what the text names (AC-12).</summary>
        private void NameOtherHost(int start, int firstSpan)
        {
            steps.Add(_shown.Count - start);
            if (_link is null || LinkAddress.OtherHost(_link, new string(CollectionsMarshal.AsSpan(_shown)[start..])) is not { } other)
            {
                return;
            }

            Flush();
            TextLink named = _link with { OtherHost = other };
            for (int index = firstSpan; index < _spans.Count; index++)
            {
                steps.Add();
                _spans[index] = ReferenceEquals(_spans[index].Link, _link) ? _spans[index] with { Link = named } : _spans[index];
            }
        }

        private bool IsShown(string address, int start) => _shown.Count - start == address.Length && CollectionsMarshal.AsSpan(_shown)[start..].SequenceEqual(address);

        private void Show(string text, SpanStyle style, TextLink? link)
        {
            if (text.Length == 0)
            {
                return;
            }

            steps.Add(text.Length);
            bool isExact = _links.Count > 0 || link is not null || style.HasFlag(SpanStyle.Code);
            text = isExact ? HiddenCharacters.Replace(text, keepLineBreaksAndTabs: true) : HiddenCharacters.ReplaceInProse(text);
            if (style != _runStyle || !ReferenceEquals(link, _runLink))
            {
                Flush();
                (_runStyle, _runLink) = (style, link);
            }

            _run.Append(text);
            _shown.AddRange(text);
            _visible += text.Count(c => !char.IsWhiteSpace(c));
        }

        private void Flush()
        {
            if (_run.Length > 0)
            {
                _spans.Add(new TextSpan(_run.ToString(), _runStyle, _runLink));
                _run.Clear();
            }
        }
    }
}
