using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>The CSS classes to take off a native widget and to put on it.</summary>
public sealed record CssClassChange(IReadOnlyList<string> Remove, IReadOnlyList<string> Add);

/// <summary>
/// MAUI has no way to name a control's variant for a native stylesheet, and the backend styles each widget
/// with its own CSS provider. Spike S6 (RESULT.md "What the production correction layer needs", item 1)
/// showed one application stylesheet with a class per variant restyles stock <c>Button</c>, <c>Entry</c> and
/// <c>Editor</c> completely. This puts the class on the native widget: the head says which class a control
/// has (an attached property in the UI) and names that property, so the class follows it when it changes.
/// A control the head gives no class is left alone. Not a backend bug: it stays while stock controls are
/// restyled through the stylesheet.
/// </summary>
public static class StockControlsHaveNoCssClass
{
    private static readonly ConditionalWeakTable<Gtk.Widget, AppliedClass> Applied = [];

    /// <param name="cssClassOf">The variant class of a control, or null when it is not restyled.</param>
    /// <param name="cssClassProperty">The name of the UI property that carries the class.</param>
    public static void Register(Func<BindableObject, string?> cssClassOf, string cssClassProperty)
    {
        ButtonHandler.Mapper.AppendToMapping(cssClassProperty, (handler, button) =>
            Apply(handler.PlatformView, Gtk4Stylesheet.ButtonClass, cssClassOf, button));
        EntryHandler.Mapper.AppendToMapping(cssClassProperty, (handler, entry) =>
            Apply(handler.PlatformView, Gtk4Stylesheet.EntryClass, cssClassOf, entry));
        EditorHandler.Mapper.AppendToMapping(cssClassProperty, (handler, editor) =>
            Apply(handler.PlatformView, Gtk4Stylesheet.TextViewClass, cssClassOf, editor));
    }

    /// <summary>What to change on a widget that has <paramref name="applied"/> so that it has <paramref name="wanted"/>.</summary>
    public static CssClassChange Plan(string baseClass, string? applied, string? wanted)
    {
        string? next = string.IsNullOrEmpty(wanted) ? null : wanted;
        if (next == applied)
        {
            return new CssClassChange([], []);
        }

        if (next is null)
        {
            return new CssClassChange([applied!, baseClass], []);
        }

        return new CssClassChange(applied is null ? [] : [applied], [baseClass, next]);
    }

    private static void Apply(Gtk.Widget? native, string baseClass, Func<BindableObject, string?> cssClassOf, object view)
    {
        if (native is null || view is not BindableObject bindable)
        {
            return;
        }

        AppliedClass state = Applied.GetOrCreateValue(native);
        string? wanted = cssClassOf(bindable);
        CssClassChange change = Plan(baseClass, state.Name, wanted);
        foreach (string cssClass in change.Remove)
        {
            native.RemoveCssClass(cssClass);
        }

        foreach (string cssClass in change.Add)
        {
            native.AddCssClass(cssClass);
        }

        state.Name = string.IsNullOrEmpty(wanted) ? null : wanted;
    }

    private sealed class AppliedClass
    {
        public string? Name { get; set; }
    }
}
