using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Saffron.UI.Controls;

/// <summary>
/// A control's tooltip, drawn in the window by a <see cref="TooltipLayer"/> rather than by the platform (DQ-92, frame
/// Details): GTK's own tooltip has no delay to set, is placed by the toolkit and can't carry the keys as a second part.
/// <c>Tooltip.Text</c> is the name; <c>Tooltip.KeyShortcuts</c> the keys as the menus spell them, also given to the
/// platform as the control's accessible key shortcuts (aria-keyshortcuts), so a screen reader doesn't depend on the
/// tooltip.
/// </summary>
public static class Tooltip
{
    public static readonly BindableProperty TextProperty = BindableProperty.CreateAttached(
        "Text", typeof(string), typeof(Tooltip), string.Empty, propertyChanged: (element, _, _) => Watch((VisualElement)element));

    public static readonly BindableProperty KeyShortcutsProperty = BindableProperty.CreateAttached(
        "KeyShortcuts", typeof(string), typeof(Tooltip), string.Empty);

    /// <summary>The name is a literal, a link's site: it is drawn in Geist Mono (feature 0047, DQ-369).</summary>
    public static readonly BindableProperty IsLiteralProperty = BindableProperty.CreateAttached(
        "IsLiteral", typeof(bool), typeof(Tooltip), false);

    /// <summary>What of the control the tooltip stands under, in the control's own space: a link that wraps has its stop on its first line, and its site under its last (DQ-517). Null: all of it.</summary>
    public static readonly BindableProperty UnderProperty = BindableProperty.CreateAttached("Under", typeof(Rect?), typeof(Tooltip), null);

    private static readonly BindableProperty IsWatchedProperty = BindableProperty.CreateAttached(
        "IsWatched", typeof(bool), typeof(Tooltip), false);

    /// <summary>
    /// The window's presenter, set by the head when it composes the session (after the window is built, so the
    /// <see cref="TooltipLayer"/> follows <see cref="PresenterChanged"/>); null draws no tooltips.
    /// </summary>
    public static TooltipPresenter? Presenter
    {
        get;
        set
        {
            field = value;
            PresenterChanged?.Invoke();
        }
    }

    /// <summary>Raised when <see cref="Presenter"/> is set.</summary>
    public static event Action? PresenterChanged;

    public static string GetText(BindableObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(BindableObject element, string value) => element.SetValue(TextProperty, value);

    public static string GetKeyShortcuts(BindableObject element) => (string)element.GetValue(KeyShortcutsProperty);

    public static void SetKeyShortcuts(BindableObject element, string value) => element.SetValue(KeyShortcutsProperty, value);

    public static bool GetIsLiteral(BindableObject element) => (bool)element.GetValue(IsLiteralProperty);

    public static void SetIsLiteral(BindableObject element, bool value) => element.SetValue(IsLiteralProperty, value);

    public static Rect? GetUnder(BindableObject element) => (Rect?)element.GetValue(UnderProperty);

    public static void SetUnder(BindableObject element, Rect? value) => element.SetValue(UnderProperty, value);

    // The handlers ask for the presenter when the pointer or focus moves, so it may be set after the control is built.
    private static void Watch(VisualElement element)
    {
        if ((bool)element.GetValue(IsWatchedProperty))
        {
            return;
        }

        element.SetValue(IsWatchedProperty, true);
        TooltipPresenter.Wire(element, () => Presenter);
    }
}
