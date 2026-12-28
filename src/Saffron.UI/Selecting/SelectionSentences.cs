using System.Globalization;

namespace Saffron.UI.Selecting;

/// <summary>What Saffron says of a selection (feature 0048): counts, never the text.</summary>
internal static class SelectionSentences
{
    public const string Copied = "Copied";

    public static string TooLarge { get; } = string.Create(CultureInfo.CurrentCulture, $"Not copied: that is more than {PlainText.MostCharacters / 1_000_000} million characters. Select less of it.");

    /// <summary>As it is selected, before a copy is asked for.</summary>
    public static string TooLargeToCopy { get; } = string.Create(CultureInfo.CurrentCulture, $"That is more than {PlainText.MostCharacters / 1_000_000} million characters, too much to copy. Select less of it.");

    public const string NotCopied = "Couldn't copy. The clipboard is unchanged.";

    /// <summary>Ctrl+A, and the thread's older rows didn't come.</summary>
    public const string NotAllLoaded = "Couldn't load the whole thread, so not all of it is selected.";

    public const string Copy = "Copy";
    public const string CopyAsMarkdown = "Copy as Markdown";
    public const string CopyCommand = "Copy command";
    public const string CopyOutput = "Copy output";
    public const string CopyReply = "Copy reply";
    public const string CopyReplyAsMarkdown = "Copy reply as Markdown";
    public const string CopyMessage = "Copy message";
    public const string CopyCall = "Copy call";
    public const string SelectAll = "Select all";

    /// <summary>Why Copy command is dimmed: it waits, or was denied or refused.</summary>
    public const string CommandDidNotRun = "The command hasn't run.";

    /// <summary>The same: it is too long, or what the agent sent can't be read.</summary>
    public const string CommandIsNotWhole = "The whole command isn't kept.";

    /// <summary>What the menu was opened on has gone, or is another text now (AC-4f).</summary>
    public const string HasChanged = "Not copied: the text has changed.";

    public const string OutputWasCut = "The output was cut: some of it isn't in the copy.";

    public const string HoldsCodes = "It holds codes for hidden characters, so it isn't the command as it ran.";

    /// <summary>The same of a text that isn't a command by itself (AC-14).</summary>
    public const string TextHoldsCodes = "It holds codes in place of hidden characters.";

    /// <summary>One line, longer than its row draws.</summary>
    public const string CopiedWholeCommand = "Copied the whole command, more than the row shows.";

    /// <summary>A command of several lines, which its row draws as one.</summary>
    public static string CopiedMoreThanTheRow(int lines) => string.Create(CultureInfo.CurrentCulture, $"Copied {lines:N0} lines, more than the row shows.");

    /// <summary>There is an answer and no text: "No output kept."</summary>
    public static string NothingCopied(string why) => "Not copied. " + why;

    /// <summary>Two notices, or the one there is.</summary>
    public static string Join(string one, string other) => one.Length == 0 ? other : other.Length == 0 ? one : $"{one} {other}";

    /// <summary>"42 words selected".</summary>
    public static string Selected(int words) => string.Create(CultureInfo.CurrentCulture, $"{words:N0} {(words == 1 ? "word" : "words")} selected");

    /// <summary>After Ctrl+A, which took all there is of it (DQ-465).</summary>
    public static string CopiedWholeThread(int lines) => string.Create(CultureInfo.CurrentCulture, $"Copied the whole thread, {lines:N0} {(lines == 1 ? "line" : "lines")}.");

    /// <summary>AC-4b: what is on the clipboard is more than could be read.</summary>
    public static string CopiedMoreThanShown(int lines) => string.Create(CultureInfo.CurrentCulture, $"Copied {lines:N0} {(lines == 1 ? "line" : "lines")}, more than the screen shows.");
}
