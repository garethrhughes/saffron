using System.Text;
using System.Text.Json;
using Saffron.Contracts.Commits;
using Saffron.Core.Text;

namespace Saffron.Core.PullRequests;

/// <summary>
/// A pull request's title and body (feature 0036, AC-5; ADR 0076, point 6): drafted from a commit message, and the user's edit
/// checked before anything is sent. A character that draws as nothing or turns text around (<see cref="HiddenCharacters"/>) is
/// removed from the draft, and refuses an edit: a bidirectional mark could otherwise hide text in plain sight. Never logged or stored.
/// </summary>
internal static class PullRequestTexts
{
    private const string BlankLine = "\n\n";

    /// <summary>The most a <c>body_from</c> value adds to the body, in UTF-8 bytes (infosec over feature 0036, M-2).</summary>
    public const int MostBodyFromBytes = 8 * 1024;

    /// <summary>Provisional (DQ-250): the line that ends a <c>body_from</c> value cut at <see cref="MostBodyFromBytes"/>.</summary>
    public const string CutNote = "(cut at 8 KiB)";

    /// <summary>
    /// The title from the message's first line, the body from the rest, trimmed, and <paramref name="bodyFromText"/> (a <c>publish</c>
    /// step's <c>body_from</c> value) under it after a blank line. Line ends as LF; hidden characters other than LF and tab removed. The
    /// <c>body_from</c> value is an agent's text: no line keeps trailing white space, no run of blank lines is longer than one, and it adds
    /// at most 8 KiB, the draft saying where it was cut (infosec over feature 0036, M-2), so nothing hides below what the editor shows.
    /// </summary>
    public static PullRequestText Draft(string message, string? bodyFromText, string? bodyFrom)
    {
        ArgumentNullException.ThrowIfNull(message);
        string[] parts = Lines(message).Split('\n', 2);
        string title = Strip(parts[0]).Trim();
        string body = parts.Length > 1 ? Strip(parts[1]).Trim() : string.Empty;
        int added = 0;
        if (bodyFromText is not null && Tidy(Strip(Lines(bodyFromText))) is { Length: > 0 } tidied)
        {
            (string kept, bool cut) = Cut(tidied);
            added = kept.Split('\n').Length;
            string part = cut ? kept + BlankLine + CutNote : kept;
            body = body.Length == 0 ? part : body + BlankLine + part;
        }

        return new PullRequestText(title, body, bodyFrom) { BodyFromLines = added };
    }

    /// <summary>
    /// Why the user's edit cannot be sent, or null when it can be, exactly as written. A title is one line; a body may hold line feeds
    /// and tabs. Nothing else hidden, and within GitHub's limits.
    /// </summary>
    public static PullRequestRefusal? Refusal(PullRequestEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (Holds(edit.Title, lineBreaks: false) || Holds(edit.Body, lineBreaks: true))
        {
            return PullRequestRefusal.HiddenCharacters;
        }

        if (string.IsNullOrWhiteSpace(edit.Title))
        {
            return PullRequestRefusal.TitleEmpty;
        }

        if (edit.Title.Length > PullRequestText.MostTitleCharacters)
        {
            return PullRequestRefusal.TitleTooLong;
        }

        return edit.Body.Length > PullRequestText.MostBodyCharacters ? PullRequestRefusal.BodyTooLong : null;
    }

    /// <summary>A <c>body_from</c> value's text: a string as it is, anything else as compact JSON; null for null or nothing.</summary>
    public static string? TextOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        _ => JsonSerializer.Serialize(value, PullRequestTextJson.Default.JsonElement),
    };

    /// <summary>Each line without trailing white space, runs of blank lines as one, and the whole trimmed.</summary>
    private static string Tidy(string text)
    {
        StringBuilder tidied = new(text.Length);
        bool blank = false;
        foreach (string line in text.Split('\n'))
        {
            string kept = line.TrimEnd();
            if (kept.Length == 0)
            {
                blank = tidied.Length > 0;
                continue;
            }

            if (tidied.Length > 0)
            {
                tidied.Append(blank ? BlankLine : "\n");
            }

            tidied.Append(kept);
            blank = false;
        }

        return tidied.ToString();
    }

    /// <summary><paramref name="text"/> up to <see cref="MostBodyFromBytes"/> UTF-8 bytes, never splitting a character; and whether it was cut.</summary>
    private static (string Kept, bool Cut) Cut(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MostBodyFromBytes)
        {
            return (text, false);
        }

        int bytes = 0;
        int end = 0;
        while (end < text.Length)
        {
            int width = char.IsSurrogatePair(text, end) ? 2 : 1;
            int size = Encoding.UTF8.GetByteCount(text.AsSpan(end, width));
            if (bytes + size > MostBodyFromBytes)
            {
                break;
            }

            bytes += size;
            end += width;
        }

        return (text[..end].TrimEnd(), true);
    }

    private static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary><paramref name="text"/> with every hidden character but a line feed and a tab left out.</summary>
    private static string Strip(string text)
    {
        // Hidden characters are drawn as U+FFFD first, by the one rule, and those marks then dropped; a U+FFFD the text had goes too.
        string drawn = HiddenCharacters.Replace(text, keepLineBreaksAndTabs: true);
        StringBuilder kept = new(drawn.Length);
        foreach (char character in drawn)
        {
            if (character != HiddenCharacters.Replacement)
            {
                kept.Append(character);
            }
        }

        return kept.ToString();
    }

    private static bool Holds(string text, bool lineBreaks)
    {
        string drawn = HiddenCharacters.Replace(text, keepLineBreaksAndTabs: true);
        return !string.Equals(drawn, text, StringComparison.Ordinal) || (!lineBreaks && text.Contains('\n', StringComparison.Ordinal));
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(JsonElement))]
internal sealed partial class PullRequestTextJson : System.Text.Json.Serialization.JsonSerializerContext;
