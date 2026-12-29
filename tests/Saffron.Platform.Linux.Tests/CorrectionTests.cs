using Microsoft.Maui;
using Microsoft.Maui.Graphics;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

public sealed class CorrectionTests
{
    private static readonly Dictionary<string, PangoFont> Fonts = new()
    {
        ["Geist600"] = new PangoFont("Geist", 600),
        ["GeistMono400"] = new PangoFont("Geist Mono", 400),
    };

    [Theory]
    [InlineData(LineBreakMode.TailTruncation, false, Pango.EllipsizeMode.End)]
    [InlineData(LineBreakMode.HeadTruncation, false, Pango.EllipsizeMode.Start)]
    [InlineData(LineBreakMode.MiddleTruncation, false, Pango.EllipsizeMode.Middle)]
    [InlineData(LineBreakMode.NoWrap, false, Pango.EllipsizeMode.None)]
    [InlineData(LineBreakMode.WordWrap, true, Pango.EllipsizeMode.None)]
    [InlineData(LineBreakMode.CharacterWrap, true, Pango.EllipsizeMode.None)]
    public void A_line_break_mode_becomes_native_wrap_and_ellipsize(LineBreakMode mode, bool wrap, Pango.EllipsizeMode ellipsize)
    {
        LabelIgnoresLineBreakMode.Translate(mode).ShouldBe((wrap, ellipsize));
    }

    /// <summary>
    /// Feature 0003, section 6.2: the approval card's command is never cut, so a word longer than the box (a path, an
    /// escaped string) breaks between characters; text that has spaces still breaks at them.
    /// </summary>
    [Theory]
    [InlineData(LineBreakMode.CharacterWrap, Pango.WrapMode.WordChar)]
    [InlineData(LineBreakMode.WordWrap, Pango.WrapMode.Word)]
    public void Character_wrap_falls_back_to_characters_only_where_a_word_does_not_fit(LineBreakMode mode, Pango.WrapMode wrapMode)
    {
        LabelIgnoresLineBreakMode.WrapModeOf(mode).ShouldBe(wrapMode);
    }

    [Fact]
    public void A_span_names_the_real_family_and_numeric_weight_not_the_maui_alias()
    {
        string markup = SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText("ok", FontAlias: "Geist600")], Fonts);

        markup.ShouldBe("<span font_family=\"Geist\" weight=\"600\">ok</span>");
    }

    [Fact]
    public void A_span_size_and_spacing_are_pixels_converted_to_pango_units()
    {
        // 12.5 px is 9.375 pt, 9600 Pango units; the stock markup wrote 12800 (12.5 pt, drawn at 16.7 px).
        string markup = SpanMarkupUsesAliasAndPoints.BuildMarkup(
            [new SpanText("x", FontAlias: "GeistMono400", FontSize: 12.5, CharacterSpacing: 1)], Fonts);

        markup.ShouldBe("<span font_family=\"Geist Mono\" weight=\"400\" size=\"9600\" letter_spacing=\"768\">x</span>");
    }

    [Fact]
    public void A_span_keeps_its_colour_and_plain_bold()
    {
        SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText("a", ColorHex: "#FF0000", Bold: true)], Fonts)
            .ShouldBe("<span foreground=\"#FF0000\" weight=\"bold\">a</span>");
    }

    [Fact]
    public void Text_is_escaped_so_it_is_never_read_as_markup()
    {
        SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText("a < b && \"c\" > 'd'")], Fonts)
            .ShouldBe("a &lt; b &amp;&amp; &quot;c&quot; &gt; &apos;d&apos;");
    }

    [Fact]
    public void Empty_spans_are_dropped_and_plain_spans_stay_plain()
    {
        SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText(string.Empty, Bold: true), new SpanText("plain")], Fonts).ShouldBe("plain");
    }

    [Fact]
    public void An_unknown_alias_is_passed_through_as_a_family_at_regular_weight()
    {
        SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText("a", FontAlias: "Serif")], Fonts)
            .ShouldBe("<span font_family=\"Serif\" weight=\"400\">a</span>");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, false)]
    public void A_whole_pixel_solid_stroke_needs_no_correction(double thickness, bool dashed)
    {
        BorderStrokeIsWholePixels.CssFor(thickness, dashed).ShouldBeNull();
    }

    [Fact]
    public void A_fractional_stroke_gets_its_exact_width()
    {
        BorderStrokeIsWholePixels.CssFor(1.5, dashed: false).ShouldBe("* { border-width: 1.5px; border-style: solid; }");
    }

    [Fact]
    public void A_dashed_stroke_is_dashed_at_any_width()
    {
        BorderStrokeIsWholePixels.CssFor(1, dashed: true).ShouldBe("* { border-width: 1px; border-style: dashed; }");
    }

    [Theory]
    [InlineData(38, double.PositiveInfinity, 500, 18, 38)]
    [InlineData(-1, double.PositiveInfinity, 500, 18, 18)]
    [InlineData(38, double.PositiveInfinity, 30, 18, 30)]
    [InlineData(-1, 440, 1076.5, 900, 440)]
    [InlineData(-1, 440, 300, 900, 300)]
    public void A_border_takes_its_requested_size_within_its_maximum_and_the_space_offered(double request, double maximum, double constraint, double measured, double expected)
    {
        SizedBorderHandler.Requested(request, maximum, constraint, measured).ShouldBe(expected);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(1.5, 1.5)]
    [InlineData(0.5, 0.5)]
    public void The_stroke_inset_to_undo_is_what_gtk_draws(double thickness, double inset)
    {
        SizedBorderHandler.NativeStrokeInset(thickness).ShouldBe(inset);
    }

    [Fact]
    public void An_italic_span_is_marked_italic_and_an_upright_one_is_not()
    {
        string markup = SpanMarkupUsesAliasAndPoints.BuildMarkup(
            [new SpanText("upright "), new SpanText("slanted", Italic: true)],
            new Dictionary<string, PangoFont>());

        markup.ShouldBe("upright <span style=\"italic\">slanted</span>");
    }

    [Fact]
    public void A_struck_through_span_is_marked_so() =>
        SpanMarkupUsesAliasAndPoints.BuildMarkup([new SpanText("old ", Strikethrough: true), new SpanText("new")], new Dictionary<string, PangoFont>())
            .ShouldBe("<span strikethrough=\"true\">old </span>new");

    [Theory]
    [InlineData(Microsoft.Maui.TextAlignment.Start, Gtk.Justification.Left)]
    [InlineData(Microsoft.Maui.TextAlignment.Center, Gtk.Justification.Center)]
    [InlineData(Microsoft.Maui.TextAlignment.End, Gtk.Justification.Right)]
    public void Each_line_of_a_wrapped_label_follows_its_alignment(Microsoft.Maui.TextAlignment alignment, Gtk.Justification justification) =>
        SelectableLabelHandler.JustifyOf(alignment).ShouldBe(justification);

    /// <summary>Feature 0050, AC-4 (issue #21): a fade to the right, as the diff's, the strip's and the terminal's tabs' are.</summary>
    [Fact]
    public void A_gradient_from_left_to_right_is_css_that_goes_to_the_right()
    {
        LinearGradientPaint fade = new(
            [new PaintGradientStop(1, Color.FromRgba(0x21, 0x25, 0x2b, 0xff)), new PaintGradientStop(0, Color.FromRgba(0x21, 0x25, 0x2b, 0x00))], new Point(0, 0), new Point(1, 0));

        ABorderPaintsNoGradient.CssFor(fade).ShouldBe("* { background-image: linear-gradient(90deg, rgba(33, 37, 43, 0) 0%, rgba(33, 37, 43, 1) 100%); }");
    }

    [Fact]
    public void Any_other_background_is_the_backends()
    {
        ABorderPaintsNoGradient.CssFor(new SolidPaint(Colors.Red)).ShouldBeNull();
        ABorderPaintsNoGradient.CssFor(null).ShouldBeNull();
    }
}
