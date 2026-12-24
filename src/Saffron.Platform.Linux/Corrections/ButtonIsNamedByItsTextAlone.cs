using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// A stock <c>Button</c> with a text reaches a screen reader by that text alone, whatever its <c>SemanticProperties.Description</c> says, so
/// each Remove on a page is only "Remove" (found by feature 0040's drive). GTK names a button by the label inside it, a relation that wins over
/// the button's own name. So the label is given the description as its accessible name, again whenever the text changes, as the label then names
/// itself by the text. What is drawn stays the text. Delete when the backend names a button from its description.
/// </summary>
public static class ButtonIsNamedByItsTextAlone
{
    public static void Register()
    {
        ButtonHandler.Mapper.AppendToMapping(SemanticProperties.DescriptionProperty.PropertyName, (handler, button) => Apply(handler.PlatformView, button));
        ButtonHandler.Mapper.AppendToMapping(nameof(IText.Text), (handler, button) => Apply(handler.PlatformView, button));
    }

    /// <summary>The name to give the button's label; null leaves it to its text, which is right when there is no description.</summary>
    public static string? NameFor(string? description) => string.IsNullOrEmpty(description) ? null : description;

    private static void Apply(Gtk.Button? native, object view)
    {
        if (native?.GetChild() is Gtk.Label label && view is BindableObject bindable && NameFor(SemanticProperties.GetDescription(bindable)) is { } name)
        {
            Gtk4Accessibility.SetLabel(label, name);
        }
    }
}
