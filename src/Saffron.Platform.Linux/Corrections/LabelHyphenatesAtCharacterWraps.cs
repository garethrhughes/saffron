using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// Pango draws a hyphen where it breaks a line inside a word, so a character-wrapped label shows hyphens that are not in
/// its text (re-review of 4c stream D, 6: the file view's long lines). For a label in the style class <c>no-hyphens</c>
/// this sets Pango's insert-hyphens attribute off. It is set again after each mapping that may replace the label's
/// attributes. Such a label sets no character spacing or decoration, so nothing of the backend's is lost. Delete when
/// MAUI or the backend can say this.
/// </summary>
public static class LabelHyphenatesAtCharacterWraps
{
    /// <summary>Saffron.UI's <c>ControlClasses.NoHyphens</c>; this project does not see Saffron.UI.</summary>
    public const string NoHyphensClass = "no-hyphens";

    private static readonly string[] Replaced =
    [
        nameof(Label.Text), nameof(Label.FormattedText), nameof(Label.LineBreakMode), nameof(Label.CharacterSpacing),
        nameof(Label.TextDecorations), nameof(Microsoft.Maui.ITextStyle.Font),
    ];

    public static void Register()
    {
        foreach (string property in Replaced)
        {
            LabelHandler.Mapper.AppendToMapping(property, (handler, label) =>
            {
                if (label is Label mauiLabel && mauiLabel.StyleClass?.Contains(NoHyphensClass) == true && handler.PlatformView is { } native)
                {
                    native.SetAttributes(NoHyphens());
                }
            });
        }
    }

    private static Pango.AttrList NoHyphens()
    {
        Pango.AttrList attributes = Pango.AttrList.New();
        attributes.Insert(Pango.Functions.AttrInsertHyphensNew(false));
        return attributes;
    }
}
