using Microsoft.Maui.Controls;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// The decisions of the correction for GTK 4.22's AT-SPI bridge, which crashes the app when an accessible text property
/// is reset after a screen reader has read the widget (found by the live drive, scripts/fidelity/check-live.sh). What it
/// does to a live widget is checked there, on real AT-SPI: answering a request while the "needs you" pill is read.
/// </summary>
public sealed class AccessibleTextResetTests
{
    [Fact]
    public void A_text_is_set_when_there_is_one()
    {
        AccessibleTextResetCrashes.ChangeFor("1 thread needs you", wasSet: false).ShouldBe(TextChange.Set);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void A_text_that_clears_after_being_set_is_set_to_empty_not_reset(string? value)
    {
        AccessibleTextResetCrashes.ChangeFor(value, wasSet: true).ShouldBe(TextChange.Clear);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_text_never_set_is_left_alone(string? value)
    {
        AccessibleTextResetCrashes.ChangeFor(value, wasSet: false).ShouldBe(TextChange.None);
    }

    [Fact]
    public void A_container_whose_description_clears_has_its_label_cleared_not_reset()
    {
        GenericContainersHaveNoAccessibleName.LabelChangeFor(inAccessibleTree: true, description: null).ShouldBe(LabelChange.Clear);
    }

    /// <summary>Without help text (GTK before 4.16) the hint joins the description, as the backend does.</summary>
    [Theory]
    [InlineData("Needs you", "Two threads", "Needs you — Two threads")]
    [InlineData("Needs you", null, "Needs you")]
    [InlineData(null, "Two threads", "Two threads")]
    [InlineData(null, null, "")]
    public void Without_help_text_the_hint_joins_the_description(string? description, string? hint, string joined)
    {
        AccessibleTextResetCrashes.JoinedDescription(description, hint).ShouldBe(joined);
    }

    /// <summary>Feature 0041, D-41: a button named by its own text has no description, so what is to be said after its name is one; screen readers read that sooner than a help text.</summary>
    [Theory]
    [InlineData("Remove notes", "It asks first.", true, "Remove notes", "It asks first.")]
    [InlineData(null, "Site: example.com.", true, "Site: example.com.", null)]
    [InlineData("Remove notes", null, true, "Remove notes", null)]
    [InlineData("Remove notes", "It asks first.", false, "Remove notes \u2014 It asks first.", null)]
    public void A_hint_with_no_name_beside_it_is_the_description(string? name, string? hint, bool hasHelpText, string description, string? helpText)
    {
        AccessibleTextResetCrashes.TextsFor(name, hint, hasHelpText).ShouldBe((description, helpText));
    }

    /// <summary>
    /// Only a button with nothing but an icon says its name in a tooltip. On anything else the name repeats what is drawn, and lies over it: over
    /// an approval card's own words (2026-12-23).
    /// </summary>
    [Fact]
    public void Only_a_button_with_only_an_icon_has_its_name_as_a_tooltip()
    {
        View[] none =
        [
            new Border { Content = new Border() }, new Grid { Children = { new Border() } }, new Label { Text = "Text" }, new Entry(), new Image(),
            new Button { Text = "Save" }, new ContentView { Content = new Border() },
        ];

        none.ShouldAllBe(view => AccessibleTextResetCrashes.TooltipFor(Named(view), false) == null);
        AccessibleTextResetCrashes.TooltipFor(Named(new ContentView { Content = new Grid { Children = { new Border() } } }), isContentButton: true).ShouldBe("Name \u2014 Hint");
        AccessibleTextResetCrashes.TooltipFor(Named(new ContentView { Content = new Grid { Children = { new Border(), new Label { Text = "Save" } } } }), isContentButton: true).ShouldBeNull();
        AccessibleTextResetCrashes.TooltipFor(new ContentView { Content = new Border() }, isContentButton: true).ShouldBeNull();
    }

    /// <summary>One set on purpose (<c>ToolTipProperties.Text</c>) stays, on whatever it is set, in place of the name; set to nothing it is none.</summary>
    [Theory]
    [InlineData("Its own", "Its own")]
    [InlineData("", null)]
    public void A_tooltip_set_on_purpose_stays(string text, string? shown)
    {
        foreach (View view in (View[])[new ContentView { Content = new Border() }, new Label { Text = "Text" }])
        {
            ToolTipProperties.SetText(Named(view), text);
            AccessibleTextResetCrashes.TooltipFor(view, isContentButton: view is ContentView).ShouldBe(shown);
        }
    }

    private static View Named(View view)
    {
        SemanticProperties.SetDescription(view, "Name");
        SemanticProperties.SetHint(view, "Hint");
        return view;
    }
}
