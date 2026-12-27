using System.Globalization;
using System.Text;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// One content-button variant: its stylesheet class, its corner radius and its state colours, each a CSS colour.
/// A null <paramref name="HoverColour"/> or <paramref name="PressColour"/> writes no rule: the variant's content
/// draws a fill over the native button, so the content changes its own fill instead (a filled or raised button).
/// <paramref name="FocusInset"/> draws the ring inside the button, for one that touches the window's edge.
/// <paramref name="DisabledOpacity"/> replaces the sheet's disabled opacity for a variant whose content dims itself; null keeps it.
/// </summary>
public sealed record Gtk4ButtonStyle(
    string CssClass, double CornerRadius, string? HoverColour, string? PressColour, string FocusColour, bool FocusInset = false, double? DisabledOpacity = null);

/// <summary>
/// One text-only stock <c>Button</c> variant (Pause, Save token, Disconnect): unlike a content button, the
/// native button draws its own resting look. A null <paramref name="FillHex"/> is a transparent button.
/// <paramref name="LabelLineHeight"/> is the factor GTK multiplies the font's own line height by.
/// </summary>
public sealed record Gtk4TextButtonStyle(
    string CssClass,
    double PaddingVertical,
    double PaddingHorizontal,
    double CornerRadius,
    double BorderWidth,
    string BorderHex,
    string? FillHex,
    string InkHex,
    double LabelLineHeight,
    string HoverColour,
    string PressColour);

/// <summary>Selected text: the background colour and its alpha, and the ink drawn over it.</summary>
public sealed record Gtk4SelectionStyle(string BackgroundHex, double BackgroundAlpha, string InkHex);

/// <summary>
/// A bordered single-line field (stock <c>Entry</c>). Focused, its border takes
/// <paramref name="FocusBorderHex"/> and the spec's focus ring is drawn around it, unless <paramref name="DrawsFocusRing"/>
/// is false: a field inside a box its owner draws focused (the popover's filter, DQ-48).
/// </summary>
public sealed record Gtk4FieldStyle(
    string CssClass,
    double PaddingVertical,
    double PaddingHorizontal,
    double CornerRadius,
    double BorderWidth,
    string BorderHex,
    string FillHex,
    string InkHex,
    string PlaceholderHex,
    string CaretHex,
    Gtk4SelectionStyle Selection,
    string FocusBorderHex,
    bool DrawsFocusRing = true);

/// <summary>
/// A frameless multi-line text area (stock <c>Editor</c>): the composer's input, whose box MAUI draws around
/// it. <paramref name="LineHeight"/> is the factor GTK multiplies the font's own line height by.
/// <paramref name="PaddingLeft"/>, when given, replaces the horizontal padding on the left (a gutter is there).
/// </summary>
public sealed record Gtk4TextAreaStyle(
    string CssClass,
    double PaddingVertical,
    double PaddingHorizontal,
    string InkHex,
    string CaretHex,
    Gtk4SelectionStyle Selection,
    double LineHeight,
    double? PaddingLeft = null);

/// <summary>The scroll bar of everything that scrolls in the window: a thumb of one colour, a CSS colour, and no track.</summary>
/// <param name="LastingRoom">The room of a bar that is always there, under what it scrolls: its thumb is at the bottom of it.</param>
public sealed record Gtk4ScrollBarStyle(string ThumbColour, double Width, double CornerRadius, double LastingRoom);

/// <summary>
/// Everything the stylesheet draws, handed over by the head from the generated tokens and <c>Metrics</c>, so
/// no colour or size is written here. The states are the designer's (DELTA-2026-12-01-design-answers.md,
/// item 1): a solid ring <paramref name="FocusRingWidth"/> wide, <paramref name="FocusRingGap"/> outside the
/// control, for keyboard focus only. <paramref name="WindowEdgeColour"/> is the 1 px line inside the window's
/// rounded edge (item 2). An optional part that is absent writes no rule.
/// </summary>
public sealed record Gtk4StylesheetSpec(
    IReadOnlyList<Gtk4ButtonStyle> Buttons,
    string FocusRingColour,
    double FocusRingWidth,
    double FocusRingGap,
    double DisabledOpacity,
    double WindowCornerRadius,
    string WindowEdgeColour,
    IReadOnlyList<Gtk4TextButtonStyle>? TextButtons = null,
    IReadOnlyList<Gtk4FieldStyle>? Fields = null,
    IReadOnlyList<Gtk4TextAreaStyle>? TextAreas = null,
    Gtk4ScrollBarStyle? ScrollBar = null,
    Gtk4SelectionStyle? Selection = null);

/// <summary>
/// The one application stylesheet (spike S6): it removes GTK's own chrome from the widgets Saffron restyles
/// and removes the backend's 200 ms transition on every widget (backend gap 11), which the frames do not
/// have. Control variants are CSS classes; nothing is set per widget. The resting look of a content button is
/// drawn by its MAUI content, so only its state washes and focus ring live here; a text-only stock button, a
/// field and a text area are drawn by GTK, so their whole look does.
/// </summary>
public static class Gtk4Stylesheet
{
    /// <summary>On every native button Saffron creates, and on a stock button the head gives a class.</summary>
    public const string ButtonClass = "sf";

    /// <summary>On a stock entry the head gives a class (<see cref="StockControlsHaveNoCssClass"/>).</summary>
    public const string EntryClass = "sf";

    /// <summary>On a stock editor's text view the head gives a class.</summary>
    public const string TextViewClass = "sf";

    /// <summary>On the window when the app draws its own frame.</summary>
    public const string WindowClass = "sf-window";

    /// <summary>On a scroller whose bar is always there and has room of its own.</summary>
    public const string LastingBarClass = "sf-bar-stays";

    // Above the backend's per-widget providers (application priority), so these rules win.
    public const uint Priority = Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION + 50;

    public static string Build(Gtk4StylesheetSpec spec)
    {
        StringBuilder css = new();
        CultureInfo invariant = CultureInfo.InvariantCulture;

        // The backend adds a 200 ms transition to every widget; the frames specify none.
        css.Append("* { transition: none; }\n");

        // The app's own window frame: nothing of the theme's window background may show outside the rounded
        // corners, and a maximised, tiled or fullscreen window is square. Without a compositor (solid-csd)
        // there is no transparency to round into, so the window stays square there too.
        // The 1 px edge is an outline drawn inward: GTK draws an outline after the window's children, so it
        // stays visible over them and follows the corner radius.
        css.Append(invariant, $"window.{WindowClass} {{ background: none; background-color: transparent; border-radius: {spec.WindowCornerRadius}px; outline: 1px solid {spec.WindowEdgeColour}; outline-offset: -1px; }}\n");
        css.Append(invariant, $"window.{WindowClass}.maximized, window.{WindowClass}.tiled, window.{WindowClass}.tiled-top, window.{WindowClass}.tiled-bottom, window.{WindowClass}.tiled-left, window.{WindowClass}.tiled-right, window.{WindowClass}.fullscreen, window.{WindowClass}.solid-csd {{ border-radius: 0; outline: none; }}\n");

        // GTK 4.14's default theme (Ubuntu 24.04) pads and frames a window drawn without a compositor: the content was
        // 10 px smaller than the window inside a 5 px light frame (CI run 47001504936). The frames have no such frame.
        css.Append(invariant, $"window.{WindowClass}.solid-csd {{ margin: 0; padding: 0; border: none; box-shadow: none; }}\n");

        // Buttons: every piece of theme chrome is named, because 'all: unset' would also drop the font MAUI sets.
        css.Append(invariant, $"button.{ButtonClass} {{ min-width: 0; min-height: 0; margin: 0; padding: 0; border: none; background-image: none; background-color: transparent; box-shadow: none; text-shadow: none; outline: none; -gtk-icon-shadow: none; }}\n");
        css.Append(invariant, $"button.{ButtonClass}:disabled {{ opacity: {spec.DisabledOpacity}; }}\n");
        string focusRing = FocusRing(spec, spec.FocusRingColour, inset: false);
        foreach (Gtk4ButtonStyle button in spec.Buttons)
        {
            string selector = $"button.{ButtonClass}.{button.CssClass}";
            css.Append(invariant, $"{selector} {{ border-radius: {button.CornerRadius}px; }}\n");
            if (button.HoverColour is { } hover)
            {
                css.Append(invariant, $"{selector}:hover {{ background-color: {hover}; }}\n");
            }

            if (button.PressColour is { } press)
            {
                css.Append(invariant, $"{selector}:active {{ background-color: {press}; }}\n");
            }

            css.Append(invariant, $"{selector}:focus-visible {{ {FocusRing(spec, button.FocusColour, button.FocusInset)} }}\n");
            if (button.DisabledOpacity is { } disabled)
            {
                css.Append(invariant, $"{selector}:disabled {{ opacity: {disabled}; }}\n");
            }
        }

        foreach (Gtk4TextButtonStyle button in spec.TextButtons ?? [])
        {
            AppendTextButton(css, button, focusRing);
        }

        foreach (Gtk4FieldStyle field in spec.Fields ?? [])
        {
            AppendField(css, field, focusRing);
        }

        foreach (Gtk4TextAreaStyle area in spec.TextAreas ?? [])
        {
            AppendTextArea(css, area);
        }

        if (spec.ScrollBar is { } bar)
        {
            AppendScrollBar(css, bar);
        }

        if (spec.Selection is { } selection)
        {
            AppendSelection(css, selection);
        }

        return css.ToString();
    }

    /// <summary>Loads <paramref name="css"/> for the whole display. Call once GTK is running.</summary>
    public static void Load(string css, Action<string> onParsingError)
    {
        Gtk.CssProvider provider = Gtk.CssProvider.New();
        provider.OnParsingError += (_, args) => onParsingError(args.Error.Message ?? string.Empty);
        provider.LoadFromString(css);
        Gtk.StyleContext.AddProviderForDisplay(Gdk.Display.GetDefault()!, provider, Priority);
    }

    /// <summary>The keyboard focus ring: an outline, so it takes no room and follows the control's radius.</summary>
    private static string FocusRing(Gtk4StylesheetSpec spec, string colour, bool inset) => string.Create(
        CultureInfo.InvariantCulture,
        $"outline: {spec.FocusRingWidth}px solid {colour}; outline-offset: {(inset ? -spec.FocusRingWidth : spec.FocusRingGap)}px;");

    /// <summary>
    /// A text-only stock button draws its own resting look, over the reset every <c>button.sf</c> gets, and its
    /// hover and pressed fills. The disabled look is the rule every <c>button.sf</c> has.
    /// </summary>
    private static void AppendTextButton(StringBuilder css, Gtk4TextButtonStyle button, string focusRing)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        string selector = $"button.{ButtonClass}.{button.CssClass}";
        css.Append(invariant, $"{selector} {{ padding: {button.PaddingVertical}px {button.PaddingHorizontal}px; border: {button.BorderWidth}px solid {button.BorderHex}; border-radius: {button.CornerRadius}px; background-color: {button.FillHex ?? "transparent"}; color: {button.InkHex}; }}\n");
        css.Append(invariant, $"{selector} > label {{ line-height: {button.LabelLineHeight}; padding: 0; margin: 0; }}\n");
        css.Append(invariant, $"{selector}:hover {{ background-color: {button.HoverColour}; }}\n");
        css.Append(invariant, $"{selector}:active {{ background-color: {button.PressColour}; }}\n");
        css.Append(invariant, $"{selector}:focus-visible {{ {focusRing} }}\n");
    }

    private static void AppendField(StringBuilder css, Gtk4FieldStyle field, string focusRing)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        string selector = $"entry.{EntryClass}.{field.CssClass}";
        css.Append(invariant, $"{selector} {{ min-width: 0; min-height: 0; margin: 0; padding: {field.PaddingVertical}px {field.PaddingHorizontal}px; border: {field.BorderWidth}px solid {field.BorderHex}; border-radius: {field.CornerRadius}px; background-image: none; background-color: {field.FillHex}; color: {field.InkHex}; caret-color: {field.CaretHex}; box-shadow: none; outline: none; }}\n");
        css.Append(invariant, $"{selector} > text {{ min-height: 0; padding: 0; margin: 0; }}\n");
        css.Append(EntryIconSlotAddsHeight.RuleFor(selector)).Append('\n'); // gap 24
        css.Append(invariant, $"{selector} > text > placeholder {{ color: {field.PlaceholderHex}; opacity: 1; }}\n");
        css.Append(invariant, $"{selector} > text > selection {{ {SelectionDeclarations(field.Selection)} }}\n");
        if (field.DrawsFocusRing)
        {
            css.Append(invariant, $"{selector}:focus-within {{ border-color: {field.FocusBorderHex}; {focusRing} }}\n");
        }
        else
        {
            css.Append(invariant, $"{selector}:focus-within {{ border-color: {field.FocusBorderHex}; }}\n");
        }
    }

    private static void AppendTextArea(StringBuilder css, Gtk4TextAreaStyle area)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        string selector = $"textview.{TextViewClass}.{area.CssClass}";
        css.Append(invariant, $"{selector}, {selector} > text {{ background: none; background-color: transparent; color: {area.InkHex}; caret-color: {area.CaretHex}; }}\n");
        string padding = area.PaddingLeft is { } left
            ? string.Create(invariant, $"{area.PaddingVertical}px {area.PaddingHorizontal}px {area.PaddingVertical}px {left}px")
            : string.Create(invariant, $"{area.PaddingVertical}px {area.PaddingHorizontal}px");
        css.Append(invariant, $"{selector} {{ padding: {padding}; line-height: {area.LineHeight}; outline: none; }}\n");
        css.Append(invariant, $"{selector} > text > selection {{ {SelectionDeclarations(area.Selection)} }}\n");
        if (area.PaddingLeft is not null)
        {
            css.Append(invariant, $"{selector} > border {{ background: none; background-color: transparent; }}\n");
        }
    }

    /// <summary>
    /// The one scroll bar of every pane (DELTA-2026-12-01-design-answers.md, item 6). Breeze draws its thumb as an image with a shadow and a
    /// negative margin, over the colour given here, so those are taken away too. In Saffron's own window only: a dialog of GTK's own (the
    /// folder picker without a portal) keeps the theme's bars beside the theme's colours.
    /// </summary>
    private static void AppendScrollBar(StringBuilder css, Gtk4ScrollBarStyle bar)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;
        string scrollBar = $"window.{WindowClass} scrolledwindow > scrollbar";
        const string Slider = "> range > trough > slider";
        css.Append(invariant, $"{scrollBar}, {scrollBar} > range > trough {{ background: none; border: none; box-shadow: none; }}\n");
        css.Append(invariant, $"{scrollBar} {Slider} {{ margin: 0; border: none; border-radius: {bar.CornerRadius}px; background-image: none; background-color: {bar.ThumbColour}; box-shadow: none; }}\n");
        css.Append(invariant, $"{scrollBar}.vertical {Slider} {{ min-width: {bar.Width}px; }}\n");
        css.Append(invariant, $"{scrollBar}.horizontal {Slider} {{ min-height: {bar.Width}px; }}\n");

        // The theme has its own idea of the room round a bar, and the table is given exactly this much.
        string lasting = $"window.{WindowClass} scrolledwindow.{LastingBarClass} > scrollbar.horizontal";
        css.Append(invariant, $"{lasting}, {lasting} > range, {lasting} > range > trough {{ margin: 0; padding: 0; min-height: 0; }}\n");
        css.Append(invariant, $"{lasting} {{ padding-top: {bar.LastingRoom - bar.Width}px; }}\n");
        string beside = $"window.{WindowClass} scrolledwindow.{LastingBarClass} > scrollbar.vertical";
        css.Append(invariant, $"{beside}, {beside} > range, {beside} > range > trough {{ margin: 0; padding: 0; min-width: 0; }}\n");
        css.Append(invariant, $"{beside} {{ padding-left: {bar.LastingRoom - bar.Width}px; }}\n");
    }

    /// <summary>
    /// Selected text wherever it is, a label's most of all: without this the theme's own colour is drawn behind Saffron's ink (Breeze's pale
    /// blue behind grey text). In Saffron's own window only, as the scroll bars. Text whose colour is in its markup keeps that colour.
    /// </summary>
    private static void AppendSelection(StringBuilder css, Gtk4SelectionStyle selection) =>
        css.Append(CultureInfo.InvariantCulture, $"window.{WindowClass} selection {{ background-image: none; {SelectionDeclarations(selection)} text-shadow: none; }}\n");

    private static string SelectionDeclarations(Gtk4SelectionStyle selection) => string.Create(
        CultureInfo.InvariantCulture,
        $"background-color: alpha({selection.BackgroundHex}, {selection.BackgroundAlpha}); color: {selection.InkHex};");
}
