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

    /// <summary>"42 words selected".</summary>
    public static string Selected(int words) => string.Create(CultureInfo.CurrentCulture, $"{words:N0} {(words == 1 ? "word" : "words")} selected");

    /// <summary>AC-4b: what is on the clipboard is more than could be read.</summary>
    public static string CopiedMoreThanShown(int lines) => string.Create(CultureInfo.CurrentCulture, $"Copied {lines:N0} {(lines == 1 ? "line" : "lines")}, more than the screen shows.");
}
