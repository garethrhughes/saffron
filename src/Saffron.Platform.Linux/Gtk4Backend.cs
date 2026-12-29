using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Saffron.Contracts.Input;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Input;
using Saffron.Platform.Linux.Windowing;

namespace Saffron.Platform.Linux;

/// <summary>
/// What the corrections for stock <c>Button</c>, <c>Entry</c> and <c>Editor</c> need to know about the UI,
/// supplied by the head so this project never references Saffron.UI.
/// </summary>
/// <param name="CssClassOf">The stylesheet class of a control's variant, or null when it is not restyled.</param>
/// <param name="CssClassProperty">The name of the UI property that carries that class; the class is re-applied when it changes.</param>
/// <param name="EditorKey">Given an editor and a key pressed in it, before the editor handles it; true swallows the key.</param>
/// <param name="EditorNaturalHeight">Given an editor and the height all its text needs; applies it and returns true when all the text then fits.</param>
/// <param name="EditorGutter">The line gutter an editor shows (numbers, changed lines, a refused line), or null for none.</param>
/// <param name="EditorFrontMatter">The colours of an editor's front matter (fences and keys), or null for an editor not coloured.</param>
/// <param name="FinishesShortScrolls">True for the scroll views whose clamped programmatic scrolls are finished (feature 0027: the transcript); null registers none.</param>
/// <param name="IsRead">True for a border that takes the keyboard itself, before the buttons in it (issue #86); null registers none.</param>
/// <param name="ReadFocusChanged">Told when such a border itself gets or loses the keyboard; one with keys of its own needs it (a reply's table).</param>
/// <param name="WheelMoves">The list that a wheel over a view moves, though the view lies over it; null registers none (feature 0050).</param>
public sealed record Gtk4ControlAdapters(
    Func<BindableObject, string?> CssClassOf,
    string CssClassProperty,
    Func<BindableObject, KeyChord, bool> EditorKey,
    Func<BindableObject, double, bool> EditorNaturalHeight,
    Func<BindableObject, Gtk4EditorGutter?>? EditorGutter = null,
    Func<BindableObject, Gtk4FrontMatterColours?>? EditorFrontMatter = null,
    Func<BindableObject, bool>? FinishesShortScrolls = null,
    Action<BindableObject>? TextFieldLeft = null,
    Func<BindableObject, bool>? IsRead = null,
    Action<BindableObject, bool>? ReadFocusChanged = null,
    Func<BindableObject, Action<bool>?>? PressBegan = null,
    string? PressBeganProperty = null,
    Func<BindableObject, Microsoft.Maui.Controls.View?>? WheelMoves = null);

/// <summary>
/// Registers the whole GTK4 correction layer. Each line is one named gap in the experimental backend
/// (<c>Microsoft.Maui.Platforms.Linux.Gtk4</c> 0.1.0-preview.16) and can be deleted on its own when upstream
/// closes it; the numbers are those in spikes/s1-s2-gtk4/RESULT.md, "Backend bugs and missing handlers hit".
/// Call one overload, once: the corrections are additions to the handlers' static mappers.
/// </summary>
public static class Gtk4Backend
{
    /// <summary>The corrections that need nothing from the UI.</summary>
    public static MauiAppBuilder UseSaffronGtk4Corrections(this MauiAppBuilder builder, IReadOnlyDictionary<string, PangoFont> fontsByAlias)
    {
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Border, SizedBorderHandler>()); // gap 1, and the S6 stroke offset
        builder.ConfigureMauiHandlers(handlers => handlers.AddHandler<Entry, WholePixelEntryHandler>().AddHandler<Editor, WholePixelEditorHandler>()); // gap 31
        BorderStrokeIsWholePixels.Register(); // gap 2
        ABorderPaintsNoGradient.Register(); // feature 0050: the fades of the strip and the tabs were never painted
        LabelIgnoresLineBreakMode.Register(); // gap 4
        LabelHyphenatesAtCharacterWraps.Register();
        SelectableLabelHandler.Register(); // a very long text is not selectable
        LabelPartsCannotBePressed.Register(); // a reply's links (feature 0041)
        ReusedViewsAreReadOutOfOrder.Register(); // feature 0041: a list's rows and a table's cells, for a screen reader
        SpanMarkupUsesAliasAndPoints.Register(fontsByAlias); // gap 7
        Gtk4WindowFrame.Register(); // gap 20, and the app's own window frame
        EntryCompletedNeverFires.Register(); // gaps 19, 24
        EntryAndEditorHaveNoAccessibleName.Register(); // gap 26
        PasswordFieldSaysNoPurpose.Register(); // feature 0040: an input method is told that a masked field is a password
        ButtonIsNamedByItsTextAlone.Register(); // feature 0040: a stock button's description names it
        GenericContainersHaveNoAccessibleName.Register(); // gap 28: a named container is a group
        LabelsCannotLeaveTheAccessibleTree.Register(); // feature 0044: a label the UI takes out of the accessible tree isn't read out
        AccessibleTextResetCrashes.Register(); // live drive, 2026-12-03: a reset text crashes GTK 4.22's AT-SPI bridge
        EditorTrapsTab.Register(); // gap 25
        EditorReportsAPassingEmptyText.Register(); // issue #84: text set from code over other text never ended
        EditorIgnoresArrangedHeight.Register(); // gap 18
        AHiddenBarStopsTheScrolling.Register(); // feature 0050: a scroll view with no bar didn't scroll
        EditorWithoutScrollerIgnoresTheWheel.Register(); // 2026-12-07: a text view with no scrolled window ignores the wheel

        // Gap 24's icon slot (EntryIconSlotAddsHeight) is a stylesheet rule: Gtk4Stylesheet writes it.
        return builder;
    }

    /// <summary>Every correction, including those that ask the UI something through <paramref name="controls"/>.</summary>
    public static MauiAppBuilder UseSaffronGtk4Corrections(this MauiAppBuilder builder, IReadOnlyDictionary<string, PangoFont> fontsByAlias, Gtk4ControlAdapters controls)
    {
        builder.UseSaffronGtk4Corrections(fontsByAlias);
        StockControlsHaveNoCssClass.Register(controls.CssClassOf, controls.CssClassProperty); // S6: variants are stylesheet classes
        EditorRaisesNoKeyEvents.Register(controls.EditorKey); // gap 18
        EditorDoesNotGrowWithItsText.Register(controls.EditorNaturalHeight); // gaps 25, 27
        if (controls.EditorGutter is { } gutter)
        {
            EditorHasNoLineGutter.Register(gutter); // DQ-88: MAUI's Editor has no line gutter
        }

        if (controls.EditorFrontMatter is { } frontMatter)
        {
            EditorHasNoSyntaxColour.Register(frontMatter); // AgentsMarkdown: the front matter's fences and keys are coloured
        }

        if (controls.FinishesShortScrolls is { } marked)
        {
            ScrollIsClampedBeforeTheExtentArrives.Register(marked); // feature 0027: a scroll asked for before GTK has the new extent stops short
            FocusScrollsPastWhatIsTall.Register(marked); // feature 0041: Tab to a long table showed its end
        }

        if (controls.IsRead is { } isRead)
        {
            ContainersAreNotKeyboardStops.Register(isRead, controls.ReadFocusChanged); // issue #86: a card that takes the keyboard before its buttons do
        }

        if (controls is { PressBegan: { } began, PressBeganProperty: { } property })
        {
            ButtonPressBeginsUnseen.Register(began, property); // feature 0041: a press that began before a dialog could be read
        }

        if (controls.WheelMoves is { } listOf)
        {
            WhatLiesOverAListStopsTheWheel.Register(listOf); // feature 0050: the header at the top of the diff
        }

        if (controls.TextFieldLeft is { } left)
        {
            TextFieldSaysNoFocusLost.Register(left); // issue #86: nothing raises Unfocused
        }

        return builder;
    }
}
