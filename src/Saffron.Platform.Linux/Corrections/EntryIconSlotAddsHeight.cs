namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Backend gap 24: a <c>GtkEntry</c> always has its icon slots (the <c>image</c> nodes), and the theme gives
/// an empty one a minimum size, so a field with 8 px of padding around 12 px text came out 40 px high where
/// the frame's is 34 (spike S6, RESULT.md "2. Entry"). The rule takes the slot's room away. It is a stylesheet
/// rule, so <see cref="Gtk4Stylesheet"/> writes it for each field class instead of <c>Gtk4Backend</c>
/// registering it. Delete, with its call, when a field measures its design height without it.
/// </summary>
public static class EntryIconSlotAddsHeight
{
    /// <summary>The rule for the entry matched by <paramref name="entrySelector"/>.</summary>
    public static string RuleFor(string entrySelector) =>
        $"{entrySelector} > image {{ min-width: 0; min-height: 0; padding: 0; margin: 0; }}";
}
