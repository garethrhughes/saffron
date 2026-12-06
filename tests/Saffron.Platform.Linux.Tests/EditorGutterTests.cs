using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>The decisions of the editor's line gutter (DQ-88); what it draws on a live text view is checked in the headless session.</summary>
public sealed class EditorGutterTests
{
    private static readonly Gtk4Colour Ink = new(1, 1, 1, 1);

    private static Gtk4EditorGutter Gutter(int? marked = null) => new(
        [3, 7], marked, Ink, Ink, Ink, Ink, Width: 41, BarLeft: 4, BarWidth: 3, NumberEnd: 29);

    [Fact]
    public void A_changed_line_is_marked_with_the_bar_and_an_unchanged_one_is_not()
    {
        (EditorHasNoLineGutter.MarkOf(Gutter(), 3), EditorHasNoLineGutter.MarkOf(Gutter(), 4)).ShouldBe((GutterMark.Changed, GutterMark.None));
    }

    [Fact]
    public void The_line_a_refusal_names_is_marked_as_refused_even_when_it_also_changed()
    {
        EditorHasNoLineGutter.MarkOf(Gutter(marked: 7), 7).ShouldBe(GutterMark.Refused);
    }

    [Fact]
    public void A_number_is_centred_on_the_glyphs_of_its_lines_first_row_below_the_lines_leading()
    {
        EditorHasNoLineGutter.NumberTop(lineTop: 100, rowOffset: 3, rowHeight: 16, height: 14).ShouldBe(104);
    }

    [Fact]
    public void A_number_ends_at_the_gutters_number_edge_whatever_its_width()
    {
        (EditorHasNoLineGutter.NumberLeft(Gutter(), 8), EditorHasNoLineGutter.NumberLeft(Gutter(), 15)).ShouldBe((21, 14));
    }
}
