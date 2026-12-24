using System.Text.RegularExpressions;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// The stylesheet rules for restyled stock Button, Entry and Editor (spike S6). Every value in the spec is
/// distinct, so each one in the output can be traced to the member that supplied it.
/// </summary>
public sealed partial class Gtk4ControlStylesheetTests
{
    private static readonly Gtk4SelectionStyle Selection = new(BackgroundHex: "#61afef", BackgroundAlpha: 0.28, InkHex: "#f0f1f2");

    private static readonly Gtk4StylesheetSpec Spec = new(
        Buttons: [new Gtk4ButtonStyle("rail", 10, HoverColour: "rgba(255, 255, 255, 0.1)", PressColour: "rgba(255, 255, 255, 0.16)", FocusColour: "#61afef")],
        FocusRingColour: "#61afee",
        FocusRingWidth: 2,
        FocusRingGap: 3,
        DisabledOpacity: 0.5,
        WindowCornerRadius: 11,
        WindowEdgeColour: "rgba(215, 220, 229, 0.1)",
        TextButtons:
        [
            new Gtk4TextButtonStyle("raised", PaddingVertical: 6, PaddingHorizontal: 12, CornerRadius: 8, BorderWidth: 1, BorderHex: "#3a3f4b", FillHex: "#3e4451", InkHex: "#e6e9ee", LabelLineHeight: 1.25, HoverColour: "#4a505d", PressColour: "#545966"),
            new Gtk4TextButtonStyle("ghost", PaddingVertical: 5, PaddingHorizontal: 13, CornerRadius: 7, BorderWidth: 1.5, BorderHex: "#3a3f4c", FillHex: null, InkHex: "#e06c75", LabelLineHeight: 1.125, HoverColour: "rgba(224, 108, 117, 0.12)", PressColour: "rgba(224, 108, 117, 0.2)"),
        ],
        Fields:
        [
            new Gtk4FieldStyle("field", PaddingVertical: 9, PaddingHorizontal: 14, CornerRadius: 4, BorderWidth: 3, BorderHex: "#3a3f4d", FillHex: "#21252b", InkHex: "#e6e9ed", PlaceholderHex: "#9da5b4", CaretHex: "#528bff", Selection: Selection, FocusBorderHex: "#61afed"),
            new Gtk4FieldStyle("bare", PaddingVertical: 19, PaddingHorizontal: 20, CornerRadius: 21, BorderWidth: 22, BorderHex: "#2c313b", FillHex: "#2c313a", InkHex: "#d7dce5", PlaceholderHex: "#9da5b5", CaretHex: "#61afe0", Selection: Selection, FocusBorderHex: "#2c313c", DrawsFocusRing: false),
        ],
        TextAreas:
        [
            new Gtk4TextAreaStyle("composer", PaddingVertical: 15, PaddingHorizontal: 16, InkHex: "#e6e9ec", CaretHex: "#528bfe", Selection: Selection, LineHeight: 1.375),
            new Gtk4TextAreaStyle("gutter-editor", PaddingVertical: 12, PaddingHorizontal: 14, InkHex: "#e6e9ec", CaretHex: "#528bfe", Selection: Selection, LineHeight: 1.7, PaddingLeft: 0),
        ],
        ScrollBar: new Gtk4ScrollBarStyle(ThumbColour: "rgba(92, 99, 112, 0.4)", Width: 17, CornerRadius: 18, LastingRoom: 60),
        Selection: new Gtk4SelectionStyle(BackgroundHex: "#61afea", BackgroundAlpha: 0.29, InkHex: "#f0f1f3"));

    private static readonly Gtk4StylesheetSpec WithoutTheOptionalParts = Spec with { TextButtons = null, Fields = null, TextAreas = null, ScrollBar = null, Selection = null };

    private static readonly string Css = Gtk4Stylesheet.Build(Spec);
    private static readonly string[] Rules = Css.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void A_filled_text_button_rests_with_its_padding_border_radius_fill_and_ink()
    {
        Rules.ShouldContain("button.sf.raised { padding: 6px 12px; border: 1px solid #3a3f4b; border-radius: 8px; background-color: #3e4451; color: #e6e9ee; }");
    }

    [Fact]
    public void A_text_button_without_a_fill_rests_transparent()
    {
        Rules.ShouldContain("button.sf.ghost { padding: 5px 13px; border: 1.5px solid #3a3f4c; border-radius: 7px; background-color: transparent; color: #e06c75; }");
    }

    [Theory]
    [InlineData("raised", "1.25")]
    [InlineData("ghost", "1.125")]
    public void A_text_buttons_label_gets_the_line_height_from_the_spec_and_no_spacing_of_its_own(string cssClass, string lineHeight)
    {
        Rules.ShouldContain($"button.sf.{cssClass} > label {{ line-height: {lineHeight}; padding: 0; margin: 0; }}");
    }

    [Theory]
    [InlineData("raised", "hover", "#4a505d")]
    [InlineData("raised", "active", "#545966")]
    [InlineData("ghost", "hover", "rgba(224, 108, 117, 0.12)")]
    [InlineData("ghost", "active", "rgba(224, 108, 117, 0.2)")]
    public void A_text_button_takes_its_hover_and_pressed_fills_from_the_spec(string cssClass, string state, string fill)
    {
        Rules.ShouldContain($"button.sf.{cssClass}:{state} {{ background-color: {fill}; }}");
    }

    [Fact]
    public void A_text_button_shows_the_focus_ring_for_keyboard_focus_only()
    {
        Rules.ShouldContain("button.sf.raised:focus-visible { outline: 2px solid #61afee; outline-offset: 3px; }");
    }

    [Fact]
    public void A_field_loses_the_themes_frame_and_takes_its_box_and_colours_from_the_spec()
    {
        Rules.ShouldContain("entry.sf.field { min-width: 0; min-height: 0; margin: 0; padding: 9px 14px; border: 3px solid #3a3f4d; border-radius: 4px; background-image: none; background-color: #21252b; color: #e6e9ed; caret-color: #528bff; box-shadow: none; outline: none; }");
    }

    [Fact]
    public void A_fields_text_node_adds_no_height_or_spacing()
    {
        Rules.ShouldContain("entry.sf.field > text { min-height: 0; padding: 0; margin: 0; }");
    }

    [Fact]
    public void A_fields_empty_icon_slot_takes_no_room()
    {
        Rules.ShouldContain("entry.sf.field > image { min-width: 0; min-height: 0; padding: 0; margin: 0; }");
    }

    [Fact]
    public void A_fields_placeholder_is_drawn_in_its_own_colour_at_full_opacity()
    {
        Rules.ShouldContain("entry.sf.field > text > placeholder { color: #9da5b4; opacity: 1; }");
    }

    [Fact]
    public void A_fields_selection_is_the_given_colour_at_the_given_alpha_with_its_own_ink()
    {
        Rules.ShouldContain("entry.sf.field > text > selection { background-color: alpha(#61afef, 0.28); color: #f0f1f2; }");
    }

    [Fact]
    public void A_focused_field_takes_the_focus_border_colour_and_the_focus_ring()
    {
        Rules.ShouldContain("entry.sf.field:focus-within { border-color: #61afed; outline: 2px solid #61afee; outline-offset: 3px; }");
    }

    [Fact]
    public void A_field_inside_a_box_that_shows_its_focus_draws_no_ring_of_its_own()
    {
        // DQ-48: the popover's filter field sits in a box drawn by its owner.
        Rules.ShouldContain("entry.sf.bare:focus-within { border-color: #2c313c; }");
    }

    [Fact]
    public void A_text_area_is_transparent_with_the_given_ink_and_caret()
    {
        Rules.ShouldContain("textview.sf.composer, textview.sf.composer > text { background: none; background-color: transparent; color: #e6e9ec; caret-color: #528bfe; }");
    }

    [Fact]
    public void A_text_area_takes_its_padding_and_line_height_from_the_spec_and_draws_no_outline()
    {
        Rules.ShouldContain("textview.sf.composer { padding: 15px 16px; line-height: 1.375; outline: none; }");
    }

    [Fact]
    public void A_text_area_with_a_gutter_takes_its_own_left_padding()
    {
        Rules.ShouldContain("textview.sf.gutter-editor { padding: 12px 14px 12px 0px; line-height: 1.7; outline: none; }");
    }

    [Fact]
    public void A_text_area_with_a_gutter_draws_the_gutter_on_its_own_background()
    {
        Rules.ShouldContain("textview.sf.gutter-editor > border { background: none; background-color: transparent; }");
    }

    [Fact]
    public void A_text_area_without_a_gutter_has_no_gutter_rule()
    {
        Css.ShouldNotContain("textview.sf.composer > border");
    }

    [Fact]
    public void A_text_areas_selection_is_the_given_colour_at_the_given_alpha_with_its_own_ink()
    {
        Rules.ShouldContain("textview.sf.composer > text > selection { background-color: alpha(#61afef, 0.28); color: #f0f1f2; }");
    }

    /// <summary>In Saffron's own window alone: GTK's own dialogs, the folder picker for one, keep the theme's colours for theirs.</summary>
    [Fact]
    public void Selected_text_anywhere_in_the_window_has_the_specs_colours_and_nothing_of_the_themes()
    {
        Rules.ShouldContain("window.sf-window selection { background-image: none; background-color: alpha(#61afea, 0.29); color: #f0f1f3; text-shadow: none; }");
    }

    [Fact]
    public void Every_scroll_bar_in_the_window_has_no_trough_background_or_border()
    {
        Rules.ShouldContain("window.sf-window scrolledwindow > scrollbar, window.sf-window scrolledwindow > scrollbar > range > trough { background: none; border: none; box-shadow: none; }");
    }

    [Fact]
    public void Every_scroll_thumb_takes_its_colour_and_radius_from_the_spec_and_nothing_of_the_themes()
    {
        Rules.ShouldContain("window.sf-window scrolledwindow > scrollbar > range > trough > slider { margin: 0; border: none; border-radius: 18px; background-image: none; background-color: rgba(92, 99, 112, 0.4); box-shadow: none; }");
    }

    [Theory]
    [InlineData("vertical", "min-width")]
    [InlineData("horizontal", "min-height")]
    public void A_scroll_thumb_is_as_thick_as_the_spec_says_across_the_way_it_moves(string way, string across)
    {
        Rules.ShouldContain($"window.sf-window scrolledwindow > scrollbar.{way} > range > trough > slider {{ {across}: 17px; }}");
    }

    /// <summary>Feature 0041: the bar under a wide table takes the room the table leaves for it, whatever the theme says.</summary>
    [Fact]
    public void A_bar_that_stays_has_exactly_the_room_the_spec_gives()
    {
        const string Bar = "window.sf-window scrolledwindow.sf-bar-stays > scrollbar.horizontal";

        Rules.ShouldContain($"{Bar}, {Bar} > range, {Bar} > range > trough {{ margin: 0; padding: 0; min-height: 0; }}");
        Rules.ShouldContain($"{Bar} {{ padding-top: 43px; }}");
    }

    [Fact]
    public void Every_colour_in_the_stylesheet_was_supplied_by_the_spec()
    {
        string[] supplied = ["#4a505d", "#545966", "#61afee", "#3a3f4b", "#3e4451", "#e6e9ee", "#3a3f4c", "#e06c75", "#3a3f4d", "#21252b", "#e6e9ed", "#9da5b4", "#528bff", "#61afef", "#f0f1f2", "#61afea", "#f0f1f3", "#61afed", "#e6e9ec", "#528bfe", "#2c313b", "#2c313a", "#d7dce5", "#61afe0", "#9da5b5", "#2c313c"];

        Hex().Matches(Css).Select(match => match.Value).Distinct().ShouldBe(supplied, ignoreOrder: true);
    }

    [Fact]
    public void Every_length_in_the_stylesheet_was_supplied_by_the_spec()
    {
        string[] supplied = ["10px", "2px", "11px", "6px", "12px", "8px", "1px", "5px", "13px", "7px", "1.5px", "9px", "14px", "4px", "3px", "15px", "16px", "17px", "18px", "19px", "20px", "21px", "22px", "0px", "43px"];

        Length().Matches(Css).Select(match => match.Value).Distinct().ShouldBe(supplied, ignoreOrder: true);
    }

    [Theory]
    [InlineData("entry")]
    [InlineData("textview")]
    [InlineData("scrolledwindow")]
    [InlineData("label")]
    public void A_spec_without_the_optional_parts_writes_no_rule_for_them(string node)
    {
        Gtk4Stylesheet.Build(WithoutTheOptionalParts).ShouldNotContain(node);
    }

    [Fact]
    public void The_optional_parts_leave_the_rules_that_were_there_before_as_they_were()
    {
        Css.ShouldStartWith(Gtk4Stylesheet.Build(WithoutTheOptionalParts));
    }

    [GeneratedRegex("#[0-9a-fA-F]{3,8}")]
    private static partial Regex Hex();

    [GeneratedRegex(@"\d+(\.\d+)?px")]
    private static partial Regex Length();
}
