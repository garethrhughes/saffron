using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

public sealed class Gtk4StylesheetTests
{
    private static readonly Gtk4StylesheetSpec Spec = new(
        Buttons: [new Gtk4ButtonStyle("rail", 10, "#e6e9ef"), new Gtk4ButtonStyle("window-control", 999, "#e6e9ef")],
        FocusRingHex: "#61afef",
        FocusRingAlpha: 0.35,
        FocusRingWidth: 2,
        HoverWashAlpha: 0.08,
        PressedWashAlpha: 0.16,
        DisabledOpacity: 0.5,
        WindowCornerRadius: 10);

    private static readonly string[] Rules = Gtk4Stylesheet.Build(Spec).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Removes_the_backends_transition_from_every_widget()
    {
        Rules.ShouldContain("* { transition: none; }");
    }

    [Fact]
    public void Makes_the_window_background_transparent_and_rounds_it_by_the_given_radius()
    {
        Rules.ShouldContain("window.sf-window { background: none; background-color: transparent; border-radius: 10px; }");
    }

    [Theory]
    [InlineData("maximized")]
    [InlineData("tiled")]
    [InlineData("tiled-left")]
    [InlineData("fullscreen")]
    [InlineData("solid-csd")]
    public void Squares_the_window_when_it_is_maximised_tiled_fullscreen_or_not_composited(string state)
    {
        string square = Rules.Single(rule => rule.EndsWith("{ border-radius: 0; }", StringComparison.Ordinal));

        square.ShouldContain($"window.sf-window.{state}");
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
    public void Gives_each_variant_its_radius_and_placeholder_states_from_the_spec()
    {
        Rules.ShouldContain("button.sf.rail { border-radius: 10px; }");
        Rules.ShouldContain("button.sf.rail:hover { background-color: alpha(#e6e9ef, 0.08); }");
        Rules.ShouldContain("button.sf.rail:active { background-color: alpha(#e6e9ef, 0.16); }");
        Rules.ShouldContain("button.sf.rail:focus-visible { box-shadow: 0 0 0 2px alpha(#61afef, 0.35); }");
        Rules.ShouldContain("button.sf.window-control { border-radius: 999px; }");
        Rules.ShouldContain("button.sf:disabled { opacity: 0.5; }");
    }

    [Fact]
    public void Writes_numbers_the_same_way_whatever_the_machines_language()
    {
        System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Gtk4Stylesheet.Build(Spec).ShouldContain("alpha(#e6e9ef, 0.08)");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }
}
