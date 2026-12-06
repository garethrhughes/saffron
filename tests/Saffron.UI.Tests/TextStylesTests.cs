using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class TextStylesTests
{
    private const double Tolerance = 1e-9;

    private static TextStyleSpec Spec(string key) => TextStyles.All.Single(spec => spec.Key == key);

    [Fact]
    public void Standard_rendering_hands_over_the_css_numbers_unchanged()
    {
        ResolvedTextStyle body = TextStyles.Resolve(Spec(TextStyles.Body), TextRendering.Standard);

        body.FontFamily.ShouldBe("Geist400");
        body.FontSize.ShouldBe(13);
        body.LineHeight.ShouldBe(1.45);
        body.HeightRequest.ShouldBeNull();
        body.Bold.ShouldBeFalse();
    }

    [Theory]
    [InlineData(TextStyles.Body, 13, 1.45)]
    [InlineData(TextStyles.ThreadTitle, 17, 1.3)]
    [InlineData(TextStyles.ThreadText, 14, 1.6)]
    public void On_gtk4_the_line_height_factor_is_the_css_value_over_the_fonts_own_line_height(string key, double size, double cssLineHeight)
    {
        ResolvedTextStyle resolved = TextStyles.Resolve(Spec(key), TextRendering.Gtk4Pango);

        // Pango multiplies the font's line height (1.3 em for Geist), so the drawn line box is the CSS one.
        (resolved.LineHeight * 1.3 * size).ShouldBe(cssLineHeight * size, Tolerance);
    }

    [Theory]
    [InlineData(TextStyles.Body, 18.85)]
    [InlineData(TextStyles.ThreadTitle, 22.1)]
    [InlineData(TextStyles.Eyebrow, 14.5)]
    [InlineData(TextStyles.KeyCap, 11)]
    public void On_gtk4_a_single_line_style_asks_for_the_fractional_css_line_box(string key, double lineBox)
    {
        TextStyles.Resolve(Spec(key), TextRendering.Gtk4Pango).HeightRequest!.Value.ShouldBe(lineBox, Tolerance);
    }

    [Fact]
    public void A_wrapping_style_never_gets_a_fixed_height()
    {
        ResolvedTextStyle threadText = TextStyles.Resolve(Spec(TextStyles.ThreadText), TextRendering.Gtk4Pango);

        threadText.HeightRequest.ShouldBeNull();
        threadText.SingleLine.ShouldBeFalse();
    }

    [Fact]
    public void On_gtk4_only_the_700_weight_also_asks_for_bold()
    {
        string[] bold = [.. TextStyles.All.Where(spec => TextStyles.Resolve(spec, TextRendering.Gtk4Pango).Bold).Select(spec => spec.Key)];

        bold.ShouldBe([TextStyles.Eyebrow, TextStyles.Badge]);
        Fonts.Face(Spec(TextStyles.Eyebrow).FontAlias).Weight.ShouldBe(700);
    }

    [Theory]
    [InlineData(TextStyles.PanelTitle, 0.84)]
    [InlineData(TextStyles.Eyebrow, 0.8)]
    [InlineData(TextStyles.SectionLabel, 0.77)]
    [InlineData(TextStyles.TopBarName, -0.065)]
    [InlineData(TextStyles.Body, 0)]
    public void Tracking_is_the_css_em_value_times_the_font_size(string key, double pixels)
    {
        TextStyles.Resolve(Spec(key), TextRendering.Gtk4Pango).CharacterSpacing.ShouldBe(pixels, Tolerance);
    }

    [Fact]
    public void Every_style_uses_a_bundled_font_and_has_a_unique_key()
    {
        TextStyles.All.Select(spec => spec.Key).Distinct().Count().ShouldBe(TextStyles.All.Count);
        foreach (TextStyleSpec spec in TextStyles.All)
        {
            Should.NotThrow(() => Fonts.Face(spec.FontAlias), spec.Key);
        }
    }

    [Fact]
    public void Mono_is_used_only_by_the_styles_for_literal_things()
    {
        string[] mono = [.. TextStyles.All.Where(spec => Fonts.Face(spec.FontAlias).Family == "Geist Mono").Select(spec => spec.Key)];

        mono.ShouldBe([TextStyles.Mono11, TextStyles.Mono12, TextStyles.Mono12Wrap, TextStyles.MonoChip, TextStyles.KeyCap, TextStyles.TopBarShortcut, TextStyles.Code, TextStyles.ToolRow, TextStyles.ReturnedMono, TextStyles.ToolStatus, TextStyles.ToolTail, TextStyles.CommandBox, TextStyles.DiffLine, TextStyles.DiffMark, TextStyles.DiffDivider, TextStyles.DiffTag]);
    }

    [Fact]
    public void A_diff_line_is_twenty_point_four_pixels_on_gtk_and_is_not_rounded()
    {
        ResolvedTextStyle line = TextStyles.Resolve(Spec(TextStyles.DiffLine), TextRendering.Gtk4Pango);

        // Main.dc.html line 202: 12px at line height 1.7.
        (line.FontFamily, line.FontSize, line.SingleLine).ShouldBe(("GeistMono400", 12, true));
        line.HeightRequest!.Value.ShouldBe(20.4, Tolerance);
        Metrics.DiffPanel.DiffLineHeight.ShouldBe(20.4, Tolerance);
        Metrics.DiffPanel.FileRowHeight.ShouldBe(27.4, Tolerance);
    }

    [Theory]
    [InlineData(1136, 420)]
    [InlineData(776, 420)]
    [InlineData(700, 344)]
    [InlineData(656, 300)]
    [InlineData(500, 300)]
    public void The_changes_panel_is_the_frames_width_until_the_thread_would_lose_its_minimum(double mainWidth, double panel)
    {
        // Section 10.5: 1136 is the frame; 656 is the minimum window with the side panel shown.
        Metrics.DiffPanel.WidthFor(mainWidth).ShouldBe(panel);
    }

    [Fact]
    public void A_tool_row_line_is_twenty_pixels_on_gtk_so_its_rows_can_be_fixed_height()
    {
        ResolvedTextStyle row = TextStyles.Resolve(Spec(TextStyles.ToolRow), TextRendering.Gtk4Pango);

        row.FontSize.ShouldBe(12.5);
        row.HeightRequest.ShouldBe(Metrics.ToolBox.LineHeight);
    }

    [Fact]
    public void A_tool_rows_tail_is_mono_eleven_and_a_half_at_seventeen_and_a_quarter_a_line()
    {
        // States, DQ-31/39: 11.5px at line height 1.5; the status word is 11.5px in the row's 1.6.
        ResolvedTextStyle tail = TextStyles.Resolve(Spec(TextStyles.ToolTail), TextRendering.Gtk4Pango);
        ResolvedTextStyle status = TextStyles.Resolve(Spec(TextStyles.ToolStatus), TextRendering.Gtk4Pango);

        (tail.FontFamily, tail.FontSize).ShouldBe(("GeistMono400", 11.5));
        tail.HeightRequest!.Value.ShouldBe(Metrics.ToolBox.TailLineHeight, Tolerance);
        (status.FontFamily, status.FontSize).ShouldBe(("GeistMono400", 11.5));
    }
}
