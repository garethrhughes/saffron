using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;

namespace Saffron.Core.Text;

/// <summary>
/// A text from outside as the approval card for a connection's tool draws it (feature 0039; security over 87db6154, M-1 and L-3): whole, with
/// hidden characters as codes, and with no gap in it long enough to push what follows out of sight. What a call was for is drawn so too, on one line.
/// </summary>
internal static partial class ServerText
{
    /// <summary>The most characters of a schema laid out in lines: past it the indentation is most of it.</summary>
    private const int LongestLaidOut = 64 * 1024;

    private const int LongestToolName = 64;

    // Every horizontal white space character, and the empty Braille pattern, which is drawn as one: what looks empty is folded as empty.
    private const string Blank = @"[\t\p{Zs}\u2800]";

    // A run of three lines or more with nothing on them, the end of the line before it and its own last end left out.
    [GeneratedRegex(@"(?<=^|\n)(?:" + Blank + @"*\n){2,}" + Blank + @"*(?:\n|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex BlankLines();

    [GeneratedRegex(Blank + "{101,}", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>
    /// <paramref name="text"/> with hidden characters as codes, and each run of three blank lines or more, or of over 100 spaces, named in brackets (provisional words,
    /// DQ-308), with the places of those marks: the text can have the same words of its own.
    /// </summary>
    public static MarkedText ForCard(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // The gaps first: a code for a blank character is no blank.
        List<TextMark> marks = [];
        string shown = Fold(text, BlankLines(), run => Marked(run, last: run.Index + run.Length == text.Length), marks);
        shown = Fold(shown, Spaces(), spaces => string.Create(CultureInfo.InvariantCulture, $" [{spaces.Length:N0} spaces] "), marks);
        if (marks.Count == 0)
        {
            return new MarkedText(CommandRules.ForDisplay(shown), []);
        }

        int[] shownAt = new int[shown.Length + 1];
        string drawn = CommandRules.ForDisplay(shown, shownAt);
        return new MarkedText(drawn, [.. marks.Select(mark => new TextMark(shownAt[mark.Start], shownAt[mark.Start + mark.Length] - shownAt[mark.Start]))]);
    }

    /// <summary>Each run in place of which its mark stands; <paramref name="marks"/> are moved along, and get the new ones, without what is round the brackets.</summary>
    private static string Fold(string text, Regex runs, Func<Match, string> mark, List<TextMark> marks)
    {
        StringBuilder folded = new();
        List<TextMark> found = [];
        (int from, int moved, int next) = (0, 0, 0);
        foreach (Match run in runs.Matches(text))
        {
            string named = mark(run);
            Move(until: run.Index);
            folded.Append(text, from, run.Index - from);
            int at = named.IndexOf('[', StringComparison.Ordinal);
            found.Add(new TextMark(folded.Length + at, named.LastIndexOf(']') + 1 - at));
            folded.Append(named);
            moved += named.Length - run.Length;
            from = run.Index + run.Length;
        }

        Move(until: text.Length);
        marks.AddRange(found);
        marks.Sort((one, other) => one.Start.CompareTo(other.Start));
        return folded.Append(text, from, text.Length - from).ToString();

        void Move(int until)
        {
            for (; next < marks.Count && marks[next].Start < until; next++)
            {
                marks[next] = marks[next] with { Start = marks[next].Start + moved };
            }
        }
    }

    /// <summary>As <see cref="ForCard"/>, on one line: a line break and a tab are codes too, so that no part of it can pass for a line of Saffron's own (feature 0040, AC-19).</summary>
    public static string OnOneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string shown = CommandRules.ForDisplay(Spaces().Replace(text, spaces => string.Create(CultureInfo.InvariantCulture, $" [{spaces.Length:N0} spaces] ")));
        return shown.Replace("\n", "\\u{A}", StringComparison.Ordinal).Replace("\t", "\\u{9}", StringComparison.Ordinal);
    }

    /// <summary>The name of a call's tool as a row and the event log show it: a tool there is none of has the name the agent wrote. Nothing is decided by it.</summary>
    public static string ToolName(string name) => Contracts.Threads.CodedText.Cut(OnOneLine(name), LongestToolName);

    /// <summary>A tool's schema, laid out in lines unless that would make it far longer than it is.</summary>
    public static MarkedText Schema(JsonElement schema)
    {
        ArrayBufferWriter<byte> laidOut = new();
        using (Utf8JsonWriter writer = new(laidOut, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            schema.WriteTo(writer);
        }

        return ForCard(laidOut.WrittenCount <= LongestLaidOut ? Encoding.UTF8.GetString(laidOut.WrittenSpan) : schema.GetRawText());
    }

    // The text's last line has no end of its own.
    private static string Marked(Match run, bool last)
    {
        int lines = run.Value.Count(character => character == '\n') + (last ? 1 : 0);
        return string.Create(CultureInfo.InvariantCulture, $"[{lines:N0} blank lines]") + (last ? string.Empty : "\n");
    }
}
