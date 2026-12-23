using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Saffron.Core.Permissions;

namespace Saffron.Core.Text;

/// <summary>
/// A text from outside as the approval card for a connection's tool draws it (feature 0039; security over 87db6154, M-1 and L-3): whole, with
/// hidden characters as codes, and with no gap in it long enough to push what follows out of sight.
/// </summary>
internal static partial class ServerText
{
    /// <summary>The most characters of a schema laid out in lines: past it the indentation is most of it.</summary>
    private const int LongestLaidOut = 64 * 1024;

    // A run of three lines or more with nothing on them, the end of the line before it and its own last end left out.
    [GeneratedRegex(@"(?<=^|\n)(?:[ \t]*\n){2,}[ \t]*(?:\n|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"[ \t]{101,}", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary><paramref name="text"/> with hidden characters as codes, and each run of three blank lines or more, or of over 100 spaces, named in brackets (provisional words, DQ-308).</summary>
    public static string ForCard(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string shown = CommandRules.ForDisplay(text);
        string lines = BlankLines().Replace(shown, run => Marked(run, last: run.Index + run.Length == shown.Length));
        return Spaces().Replace(lines, spaces => string.Create(CultureInfo.InvariantCulture, $" [{spaces.Length:N0} spaces] "));
    }

    /// <summary>A tool's schema, laid out in lines unless that would make it far longer than it is.</summary>
    public static string Schema(JsonElement schema)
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
