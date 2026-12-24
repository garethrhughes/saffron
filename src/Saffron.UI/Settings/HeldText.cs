using System.Text;
using Saffron.Contracts.Connections;

namespace Saffron.UI.Settings;

/// <summary>What the user said of a setting that was taken out of a field.</summary>
internal enum SettingAnswer
{
    None,

    /// <summary>Its value goes to the keychain.</summary>
    Keep,

    /// <summary>It stands where it stood, as it was typed.</summary>
    Leave,

    TakeOut,
}

/// <summary>
/// The text of a field with its settings out of it (issue #86, AC-37, AC-38): each word, or each line, with what stands there now. A setting that is left goes
/// back where it was, for as long as the field holds what <see cref="Render"/> gave it last.
/// </summary>
internal sealed class HeldText
{
    /// <summary>One word or line.</summary>
    internal sealed class Piece(string before, string raw, string text)
    {
        /// <summary>What was between it and the one before it.</summary>
        public string Before { get; } = before;

        /// <summary>As it was typed.</summary>
        public string Raw { get; } = raw;

        /// <summary>As an argument, which for a word of a command line has no quotes any more.</summary>
        public string Text { get; } = text;

        /// <summary>The setting it is; null for any other.</summary>
        public ConnectionSettingOffer? Offer { get; set; }

        /// <summary>The setting that it is docker's option for, and goes with.</summary>
        public ConnectionSettingOffer? OptionOf { get; set; }

        private bool IsHeld => Offer is { Answer: not SettingAnswer.Leave };

        /// <summary>What is there now, as it is drawn in the field.</summary>
        public IEnumerable<string> Drawn => IsHeld ? InPlace : OptionOf?.Answer == SettingAnswer.TakeOut ? [] : [Raw];

        /// <summary>What is there now, as arguments.</summary>
        public IEnumerable<string> Arguments => IsHeld ? InPlace : OptionOf?.Answer == SettingAnswer.TakeOut ? [] : [Text];

        private IEnumerable<string> InPlace => Offer!.Answer == SettingAnswer.TakeOut ? [] : Offer.InPlace;
    }

    private readonly string _end;
    private readonly string _between;

    /// <param name="between">What goes between two that had nothing between them.</param>
    public HeldText(IEnumerable<Piece> pieces, string end, string between)
    {
        Pieces = [.. pieces];
        _end = end;
        _between = between;
    }

    public List<Piece> Pieces { get; }

    /// <summary>The lines of the field for arguments. A line with nothing on it is a piece too, and no argument.</summary>
    public static HeldText OfLines(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        return new HeldText(lines.Select((line, index) => new Piece(index == 0 ? string.Empty : "\n", line, line)), string.Empty, "\n");
    }

    /// <summary>The words of a command line.</summary>
    /// <param name="programEnd">Where a program with spaces in it ends, which begins with the first sign; 0 for a program that is a word.</param>
    public static HeldText OfWords(string text, IReadOnlyList<CommandWord> words, int programEnd)
    {
        List<Piece> pieces = [];
        int at = 0;
        if (programEnd > 0)
        {
            int start = text.AsSpan().IndexOfAnyExcept(' ', '\t');
            pieces.Add(new Piece(text[..start], text[start..programEnd], text[start..programEnd]));
            at = programEnd;
        }

        foreach (CommandWord word in words)
        {
            pieces.Add(new Piece(text[at..word.Start], text[word.Start..word.End], word.Text));
            at = word.End;
        }

        return new HeldText(pieces, text[at..], " ");
    }

    /// <summary>The same with its first <paramref name="count"/> pieces as one: they are the words of a path with spaces in it.</summary>
    public HeldText WithProgram(int count, string path) => new([new Piece(Pieces[0].Before, path, path), .. Pieces.Skip(count)], _end, _between);

    /// <summary>What the field holds.</summary>
    public string Render()
    {
        StringBuilder text = new();
        bool isFirst = true;
        bool isNext = false;
        foreach (Piece piece in Pieces)
        {
            bool isBegun = false;
            foreach (string drawn in piece.Drawn)
            {
                if (isNext || (isFirst && !isBegun))
                {
                    text.Append(isBegun ? _between : piece.Before.Length == 0 && isNext ? _between : piece.Before);
                }

                text.Append(drawn);
                isBegun = isNext = true;
            }

            isFirst = false;
        }

        return text.Append(isNext ? _end : string.Empty).ToString();
    }
}
