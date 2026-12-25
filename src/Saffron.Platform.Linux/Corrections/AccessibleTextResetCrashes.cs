using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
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
/// mapping. Applied to every handler the app's views use. Delete when GTK or the backend stops resetting
/// through the bridge.
/// <para>
/// The backend also shows the description and the hint as a native tooltip, on whatever has one. Here only a button with nothing but an icon
/// has it (<see cref="TooltipFor"/>): on a card, a container or a text it lay over what it names, once over the line that says why an approval
/// is asked for (2026-12-23). One set on purpose stays: from <c>ToolTipProperties</c>, or
/// drawn by Saffron itself (DQ-92).
/// </para>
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

    /// <summary>The accessible description and help text for a view's own: a hint alone is the description.</summary>
    public static (string? Description, string? HelpText) TextsFor(string? description, string? hint, bool hasHelpText) =>
        hasHelpText && !string.IsNullOrWhiteSpace(description) ? (description, hint) : (JoinedDescription(description, hint), null);

    /// <summary>
    /// The native tooltip a change of the accessible name or hint leaves <paramref name="view"/> with: the one set on purpose
    /// (<c>ToolTipProperties.Text</c>), else the name and the hint of a button with only an icon, else none.
    /// </summary>
    /// <param name="isContentButton">It is a button whose content the app draws; a stock button has its text.</param>
    public static string? TooltipFor(IView view, bool isContentButton)
    {
        ArgumentNullException.ThrowIfNull(view);
        string? text = view is BindableObject bindable && ToolTipProperties.GetText(bindable) is object set ? set.ToString()
            : isContentButton && view is IVisualTreeElement button && !button.GetVisualTreeDescendants().OfType<Label>().Any() ? JoinedDescription(view.Semantics?.Description, view.Semantics?.Hint)
            : null;
        return string.IsNullOrEmpty(text) ? null : text;
    }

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

        // The backend's handlers for a label and the others do not look at a tooltip set on purpose.
        LabelHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        ContentViewHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        BorderHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        ButtonHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        EntryHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        EditorHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        LayoutHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        ImageHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        GraphicsViewHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
        BoxViewHandler.Mapper.AppendToMapping(nameof(IToolTipElement.ToolTip), MapTooltip);
    }

    /// <summary>The mapping, for a handler built on its own mapper (<see cref="ContentButtonHandler{TButton}"/>).</summary>
    public static void Map(IViewHandler handler, IView view) => Map(handler, view, backend: null, isContentButton: true);

    private static void Map(IElementHandler handler, IElement element, Action<IElementHandler, IElement>? backend, bool isContentButton = false)
    {
        if (handler.PlatformView is not Gtk.Widget widget || element is not IView view)
        {
            return;
        }

        Semantics? semantics = view.Semantics;
        if (semantics is { HeadingLevel: not SemanticHeadingLevel.None })
        {
            backend?.Invoke(handler, element);

            // The backend gives a heading its name as a tooltip.
            widget.SetTooltipText(TooltipFor(view, isContentButton));

            return;
        }

        ApplyTexts(widget, semantics);
        ShowTooltip(widget, view, isContentButton);
    }

    /// <summary>
    /// The description and the hint as they are now, for a handler that maps a change of the name itself: that mapping stands in place of the one by
    /// which MAUI maps the semantics again, and without this the widget keeps the texts it was made with, whatever has been bound since.
    /// </summary>
    public static void MapTexts(IViewHandler handler, IView view)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(view);
        if (handler.PlatformView is not Gtk.Widget widget)
        {
            return;
        }

        ApplyTexts(widget, view.Semantics);
        if (widget.GetTooltipText() is not null)
        {
            // One that shows the name follows it; a change of the name alone gives a button none.
            ShowTooltip(widget, view, isContentButton: true);
        }
    }

    private static void ApplyTexts(Gtk.Widget widget, Semantics? semantics)
    {
        SetTexts written = Written.GetOrCreateValue(widget);
        bool hasHelpText = Gtk.Functions.GetMinorVersion() >= FirstMinorWithHelpText;
        (string? description, string? helpText) = TextsFor(semantics?.Description, semantics?.Hint, hasHelpText);
        written.Description = Apply(widget, DescriptionProperty, description, written.Description);
        if (hasHelpText)
        {
            written.HelpText = Apply(widget, HelpTextProperty, helpText, written.HelpText);
        }
    }

    /// <summary>A view's tooltip after <c>ToolTipProperties.Text</c> changed, which can be after its name did.</summary>
    public static void MapTooltip(IViewHandler handler, IView view)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (handler.PlatformView is Gtk.Widget widget)
        {
            // Only one set on purpose: an icon's name is shown from its change on, as it was before this correction said which have one.
            ShowTooltip(widget, view, isContentButton: false);
        }
    }

    private static void ShowTooltip(Gtk.Widget widget, IView view, bool isContentButton)
    {
        string? tooltip = TooltipFor(view, isContentButton);
        if (!string.Equals(widget.GetTooltipText(), tooltip, StringComparison.Ordinal))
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
