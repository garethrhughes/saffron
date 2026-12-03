using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using IElementHandler = Microsoft.Maui.IElementHandler;
using IViewHandler = Microsoft.Maui.IViewHandler;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>What a semantics change does to one accessible text property of a widget.</summary>
public enum TextChange
{
    /// <summary>Nothing was set and nothing is to be: left alone.</summary>
    None,

    /// <summary>Set to the text.</summary>
    Set,

    /// <summary>The text cleared after being set: set to the empty string, never reset.</summary>
    Clear,
}

/// <summary>
/// Found by the live drive (scripts/fidelity/check-live.sh, 2026-12-03): GTK 4.22's AT-SPI bridge crashes the app with
/// SIGSEGV when an accessible text property that was set is reset after an AT-SPI client (a screen reader) has read the
/// widget. The reset's change notice is built from no string (<c>gtk_string_accessible_value_get</c> refuses the "undefined"
/// value, then <c>g_variant_new_string(NULL)</c>). The backend resets the description and the help text whenever
/// <c>SemanticProperties.Description</c> or <c>Hint</c> is empty (<c>GtkViewHandler.MapSemantics</c>), so the top bar's
/// "needs you" pill, whose hint clears when no thread waits, took the app down the moment a request was answered with a
/// screen reader running. This maps semantics as the backend does, but a text that clears after being set is set to the
/// empty string instead of reset, and one never set is left alone. A view with a heading level keeps the backend's own
/// mapping (the app has none). Applied to every handler the app's views use. Delete when GTK or the backend stops resetting
/// through the bridge.
/// </summary>
public static partial class AccessibleTextResetCrashes
{
    /// <summary>GTK_ACCESSIBLE_PROPERTY_DESCRIPTION in gtkenums.h.</summary>
    public const int DescriptionProperty = 1;

    /// <summary>GTK_ACCESSIBLE_PROPERTY_HELP_TEXT in gtkenums.h (GTK 4.16 and later).</summary>
    public const int HelpTextProperty = 19;

    private const int FirstMinorWithHelpText = 16;
    private const string HintSeparator = " — ";

    private static readonly ConditionalWeakTable<Gtk.Widget, SetTexts> Written = new();

    /// <summary>What to do to a property whose new text is <paramref name="value"/>, given whether it holds one this correction set.</summary>
    public static TextChange ChangeFor(string? value, bool wasSet) =>
        !string.IsNullOrWhiteSpace(value) ? TextChange.Set : wasSet ? TextChange.Clear : TextChange.None;

    /// <summary>The description a GTK without help text gets: the description and the hint, as the backend joins them.</summary>
    public static string JoinedDescription(string? description, string? hint) =>
        string.Join(HintSeparator, new[] { description, hint }.Where(text => !string.IsNullOrWhiteSpace(text)));

    public static void Register()
    {
        LabelHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        ContentViewHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        BorderHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        ButtonHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        EntryHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        EditorHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        LayoutHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        ScrollViewHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        ImageHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        GraphicsViewHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
        BoxViewHandler.Mapper.ModifyMapping(nameof(IView.Semantics), (handler, view, backend) => Map(handler, view, backend));
    }

    /// <summary>The mapping, for a handler built on its own mapper (<see cref="ContentButtonHandler{TButton}"/>).</summary>
    public static void Map(IViewHandler handler, IView view) => Map(handler, view, backend: null);

    private static void Map(IElementHandler handler, IElement element, Action<IElementHandler, IElement>? backend)
    {
        if (handler.PlatformView is not Gtk.Widget widget || element is not IView view)
        {
            return;
        }

        Semantics? semantics = view.Semantics;
        if (semantics is { HeadingLevel: not SemanticHeadingLevel.None })
        {
            backend?.Invoke(handler, element);
            return;
        }

        SetTexts written = Written.GetOrCreateValue(widget);
        if (Gtk.Functions.GetMinorVersion() >= FirstMinorWithHelpText)
        {
            written.Description = Apply(widget, DescriptionProperty, semantics?.Description, written.Description);
            written.HelpText = Apply(widget, HelpTextProperty, semantics?.Hint, written.HelpText);
        }
        else
        {
            written.Description = Apply(widget, DescriptionProperty, JoinedDescription(semantics?.Description, semantics?.Hint), written.Description);
        }

        string tooltip = JoinedDescription(semantics?.Description, semantics?.Hint);
        if (tooltip.Length > 0)
        {
            widget.SetTooltipText(tooltip);
        }
    }

    /// <summary>Applies one property's change; returns whether it now holds a text this correction set.</summary>
    private static bool Apply(Gtk.Widget widget, int property, string? value, bool wasSet)
    {
        switch (ChangeFor(value, wasSet))
        {
            case TextChange.Set:
                Gtk4Accessibility.SetText(widget, property, value!);
                return true;
            case TextChange.Clear:
                Gtk4Accessibility.SetText(widget, property, string.Empty);
                return false;
            default:
                return wasSet;
        }
    }

    /// <summary>Which of a widget's text properties hold a text this correction set.</summary>
    private sealed class SetTexts
    {
        public bool Description { get; set; }

        public bool HelpText { get; set; }
    }
}
