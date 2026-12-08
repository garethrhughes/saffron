using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

public sealed class Gtk4StylesheetTests
{
    private static readonly Gtk4StylesheetSpec Spec = new(
        Buttons:
        [
            new Gtk4ButtonStyle("rail", 10, HoverColour: "rgba(255, 255, 255, 0.1)", PressColour: "rgba(255, 255, 255, 0.16)", FocusColour: "#61afef"),
            new Gtk4ButtonStyle("window-control", 999, HoverColour: "rgba(255, 255, 255, 0.2)", PressColour: "rgba(255, 255, 255, 0.28)", FocusColour: "#61afef", FocusInset: true),
            new Gtk4ButtonStyle("primary", 8, HoverColour: null, PressColour: null, FocusColour: "#61afee"),
            new Gtk4ButtonStyle("popover-row", 7, HoverColour: "rgba(255, 255, 255, 0.1)", PressColour: "rgba(255, 255, 255, 0.16)", FocusColour: "#61afef", DisabledOpacity: 1),
        ],
        FocusRingColour: "#61afef",
        FocusRingWidth: 2,
        FocusRingGap: 3,
        DisabledOpacity: 0.5,
        WindowCornerRadius: 10,
        WindowEdgeColour: "rgba(215, 220, 229, 0.1)");

    private static readonly string[] Rules = Gtk4Stylesheet.Build(Spec).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void A_variant_that_dims_its_own_content_keeps_its_opacity_when_disabled()
    {
        // WorkflowRows, DQ-124: a popover row that can't be chosen dims its words itself, so the button is not dimmed again.
        Rules.ShouldContain("button.sf:disabled { opacity: 0.5; }");
        Rules.ShouldContain("button.sf.popover-row:disabled { opacity: 1; }");
        Rules.ShouldNotContain("button.sf.rail:disabled { opacity: 1; }");
    }

    [Fact]
    public void Removes_the_backends_transition_from_every_widget()
    {
        Rules.ShouldContain("* { transition: none; }");
    }

    [Fact]
    public void Makes_the_window_background_transparent_and_rounds_it_by_the_given_radius()
    {
        Rules.ShouldContain("window.sf-window { background: none; background-color: transparent; border-radius: 10px; outline: 1px solid rgba(215, 220, 229, 0.1); outline-offset: -1px; }");
    }

    [Theory]
    [InlineData("maximized")]
    [InlineData("tiled")]
    [InlineData("tiled-left")]
    [InlineData("fullscreen")]
    [InlineData("solid-csd")]
    public void Squares_the_window_when_it_is_maximised_tiled_fullscreen_or_not_composited(string state)
    {
        string square = Rules.Single(rule => rule.EndsWith("{ border-radius: 0; outline: none; }", StringComparison.Ordinal));

        square.ShouldContain($"window.sf-window.{state}");
    }

    /// <summary>
    /// GTK 4.14's default theme (Ubuntu 24.04) pads a window drawn without a compositor and frames the padding, so the
    /// content was 10 px smaller than the window inside a 5 px light frame (CI run 47001504936). GTK 4.22 does not.
    /// </summary>
    [Fact]
    public void Takes_the_themes_frame_off_a_window_drawn_without_a_compositor()
    {
        Rules.ShouldContain("window.sf-window.solid-csd { margin: 0; padding: 0; border: none; box-shadow: none; }");
    }

    [Fact]
    public void Strips_every_piece_of_theme_chrome_from_a_saffron_button()
    {
        string reset = Rules.Single(rule => rule.StartsWith("button.sf {", StringComparison.Ordinal));

        foreach (string declaration in (string[])["min-width: 0", "min-height: 0", "margin: 0", "padding: 0", "border: none", "background-image: none", "background-color: transparent", "box-shadow: none", "outline: none"])
        {
            reset.ShouldContain(declaration);
        }
    }

    [Fact]
    public void Gives_each_variant_its_radius_and_states_from_the_spec()
    {
        Rules.ShouldContain("button.sf.rail { border-radius: 10px; }");
        Rules.ShouldContain("button.sf.rail:hover { background-color: rgba(255, 255, 255, 0.1); }");
        Rules.ShouldContain("button.sf.rail:active { background-color: rgba(255, 255, 255, 0.16); }");
        Rules.ShouldContain("button.sf.rail:focus-visible { outline: 2px solid #61afef; outline-offset: 3px; }");
        Rules.ShouldContain("button.sf.window-control { border-radius: 999px; }");
        Rules.ShouldContain("button.sf:disabled { opacity: 0.5; }");
    }

    [Fact]
    public void Draws_the_ring_inside_a_button_that_touches_the_windows_edge()
    {
        Rules.ShouldContain("button.sf.window-control:focus-visible { outline: 2px solid #61afef; outline-offset: -2px; }");
    }

    [Fact]
    public void Paints_no_hover_or_pressed_under_a_button_whose_content_draws_its_own_fill()
    {
        Rules.ShouldNotContain(rule => rule.StartsWith("button.sf.primary:hover", StringComparison.Ordinal) || rule.StartsWith("button.sf.primary:active", StringComparison.Ordinal));
        Rules.ShouldContain("button.sf.primary:focus-visible { outline: 2px solid #61afee; outline-offset: 3px; }");
    }

    [Fact]
    public void Writes_numbers_the_same_way_whatever_the_machines_language()
    {
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Gtk4Stylesheet.Build(Spec).ShouldContain("rgba(255, 255, 255, 0.16)");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }
}
