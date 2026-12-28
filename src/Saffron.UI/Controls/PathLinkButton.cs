using System.Windows.Input;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Controls;

/// <summary>
/// The one link control for a path a step returned (feature 0018, AC-7; WorkflowCards, the sign-off card's plan row): the
/// path in Geist Mono 12.5 in <c>link</c>, underlined, as a <see cref="ButtonVariant.Link"/> button named for its path. It
/// is a keyboard stop; Enter or Space opens it, as a click does. A path too long for its column is cut in the middle, and
/// its tooltip says it whole.
/// </summary>
public static class PathLinkButton
{
    /// <summary>The design id of a path link: the frame's <c>a</c> and its path.</summary>
    public static string DesignIdOf(string path) => "a:" + path;

    public static ContentButton Create(string path, ICommand? command) => Create(path, command, new Label());

    /// <param name="words">What the path is drawn in: a text that can be selected with what is around it, whose cut is the text's own (feature 0048, AC-18).</param>
    internal static ContentButton Create(string path, ICommand? command, Label words)
    {
        ArgumentNullException.ThrowIfNull(path);
        LinkFace face = new(TextStyles.PathLink, words) { Text = path };
        face.Words.LineBreakMode = LineBreakMode.MiddleTruncation;
        ContentButton button = new()
        {
            Variant = ButtonVariant.Link,
            Content = face,
            Command = command,
            HorizontalOptions = LayoutOptions.Start,
        };
        SemanticProperties.SetDescription(button, path);
        Tooltip.SetText(button, path);
        DesignId.SetId(button, DesignIdOf(path));
        return button;
    }
}
