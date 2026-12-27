using Shouldly;
using Xunit;

namespace Saffron.Fidelity.Compare.Tests;

public sealed class GeometryComparisonTests
{
    private static readonly ReferenceFile Reference = new("Main.dc.html",
    [
        new ReferenceElement("header", "Top", 0, 0, 1440, 44),
        new ReferenceElement("header", "Thread", 304, 44, 1136, 58),
        new ReferenceElement("span", "Running", 278, 258.5, 8, 8),
        new ReferenceElement("span", "Running", 75, 490, 8, 8),
        new ReferenceElement("button", "sonnet", 443, 844.5, 79, 27.5),
    ]);

    private static ComparedElement Judge(Box app, string id = "header:Top") =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement(id, true, app.X, app.Y, app.W, app.H)],
            new ExpectationFile("Main.dc.html", [new Expectation(id)])).Elements.ShouldHaveSingleItem();

    [Fact]
    public void An_exact_box_is_ok()
    {
        Judge(new Box(0, 0, 1440, 44)).Verdict.ShouldBe(Verdict.Ok);
    }

    [Theory]
    [InlineData(1, 0, 0, 0)]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, 1, 0, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(0, 0, 1, 0)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(0, 0, 0, 1)]
    [InlineData(0, 0, 0, -1)]
    [InlineData(1, 1, 1, 1)]
    public void One_pixel_on_any_edge_position_or_size_is_ok(double dx, double dy, double dw, double dh)
    {
        Judge(new Box(0 + dx, 0 + dy, 1440 + dw, 44 + dh)).Verdict.ShouldBe(Verdict.Ok);
    }

    [Theory]
    [InlineData(1.01, 0, 0, 0)]
    [InlineData(-1.01, 0, 0, 0)]
    [InlineData(0, 1.01, 0, 0)]
    [InlineData(0, -1.01, 0, 0)]
    [InlineData(0, 0, 1.01, 0)]
    [InlineData(0, 0, -1.01, 0)]
    [InlineData(0, 0, 0, 1.01)]
    [InlineData(0, 0, 0, -1.01)]
    public void Anything_over_one_pixel_is_a_defect(double dx, double dy, double dw, double dh)
    {
        Judge(new Box(0 + dx, 0 + dy, 1440 + dw, 44 + dh)).Verdict.ShouldBe(Verdict.Miss);
    }

    private static ComparedElement JudgeTextSized(Box app) =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("button:sonnet", true, app.X, app.Y, app.W, app.H)],
            new ExpectationFile("Main.dc.html", [new Expectation("button:sonnet", TextSized: true)])).Elements.ShouldHaveSingleItem();

    [Theory]
    [InlineData(3, 0, 0, 0)]
    [InlineData(-3, 0, 0, 0)]
    [InlineData(0, 0, 3, 0)]
    [InlineData(0, 0, -3, 0)]
    [InlineData(3, 1, -3, 1)]
    public void A_control_sized_by_its_text_may_be_three_pixels_off_on_x_and_w(double dx, double dy, double dw, double dh)
    {
        // DQ-111: GTK's whole-pixel text widens a header control whose width comes from its words.
        JudgeTextSized(new Box(443 + dx, 844.5 + dy, 79 + dw, 27.5 + dh)).Verdict.ShouldBe(Verdict.Ok);
    }

    [Theory]
    [InlineData(3.01, 0, 0, 0)]
    [InlineData(0, 0, -3.01, 0)]
    [InlineData(0, 1.01, 0, 0)]
    [InlineData(0, 0, 0, -1.01)]
    public void A_control_sized_by_its_text_keeps_one_pixel_on_y_and_h_and_three_on_x_and_w(double dx, double dy, double dw, double dh)
    {
        JudgeTextSized(new Box(443 + dx, 844.5 + dy, 79 + dw, 27.5 + dh)).Verdict.ShouldBe(Verdict.Miss);
    }

    [Fact]
    public void Whole_pixel_text_run_rounding_along_a_row_is_inside_the_tolerance()
    {
        // Spike S6: "sonnet" is 43.2 px in the browser and 44 in GTK, so the chip is 80 wide and starts 1 px late.
        Judge(new Box(444, 844, 80, 28), id: "button:sonnet").Verdict.ShouldBe(Verdict.Ok);
    }

    [Fact]
    public void The_second_element_with_the_same_tag_and_label_is_selected_with_a_number()
    {
        ComparisonResult result = GeometryComparison.Compare(
            Reference,
            [new DumpElement("dot", true, 75, 490, 8, 8)],
            new ExpectationFile("Main.dc.html", [new Expectation("dot", "span:Running#2")]));

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public void An_expected_element_absent_from_the_dump_fails_the_run()
    {
        ComparisonResult result = GeometryComparison.Compare(
            Reference, [], new ExpectationFile("Main.dc.html", [new Expectation("header:Top")]));

        result.Elements.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.Missing);
        result.Succeeded.ShouldBeFalse();
    }

    [Fact]
    public void An_expected_element_absent_from_the_reference_fails_the_run()
    {
        Judge(new Box(0, 0, 1, 1), id: "header:Nowhere").Verdict.ShouldBe(Verdict.Missing);
    }

    [Fact]
    public void An_element_that_is_not_visible_fails_even_with_the_right_box()
    {
        ComparisonResult result = GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Top", false, 0, 0, 1440, 44)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Top")]));

        result.Elements.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.Missing);
    }

    [Fact]
    public void Two_dump_elements_with_one_id_fail_instead_of_picking_one()
    {
        ComparisonResult result = GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Top", true, 0, 0, 1440, 44), new DumpElement("header:Top", true, 0, 0, 1440, 44)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Top")]));

        result.Elements.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.Missing);
    }

    [Fact]
    public void A_run_that_expects_nothing_does_not_succeed()
    {
        GeometryComparison.Compare(Reference, [], new ExpectationFile("Main.dc.html", []))
            .Succeeded.ShouldBeFalse();
    }

    private static ComparedElement JudgeOnly(Box app, params string[] compare) =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Top", true, app.X, app.Y, app.W, app.H)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Top", Compare: compare)])).Elements.ShouldHaveSingleItem();

    [Theory]
    [InlineData(9, 0, 0, 0, "y", "w", "h")]
    [InlineData(0, 9, 0, 0, "x", "w", "h")]
    [InlineData(0, 0, 9, 0, "x", "y", "h")]
    [InlineData(0, 0, 0, 9, "x", "y", "w")]
    public void A_value_that_is_not_listed_never_causes_a_miss(double dx, double dy, double dw, double dh, params string[] compare)
    {
        JudgeOnly(new Box(0 + dx, 0 + dy, 1440 + dw, 44 + dh), compare).Verdict.ShouldBe(Verdict.Ok);
    }

    [Theory]
    [InlineData(9, 0, 0, 0, "x")]
    [InlineData(0, 9, 0, 0, "y")]
    [InlineData(0, 0, 9, 0, "w")]
    [InlineData(0, 0, 0, 9, "h")]
    public void A_listed_value_outside_the_tolerance_is_a_defect(double dx, double dy, double dw, double dh, string compare)
    {
        JudgeOnly(new Box(0 + dx, 0 + dy, 1440 + dw, 44 + dh), compare).Verdict.ShouldBe(Verdict.Miss);
    }

    [Fact]
    public void Values_that_were_not_judged_are_shown_in_parentheses()
    {
        JudgeOnly(new Box(3, 0, 1456, 40.5), "x", "y").Detail.ShouldBe("+3, 0, (+16), (-3.5)");
    }

    [Fact]
    public void Every_value_is_judged_and_shown_bare_when_no_list_is_given()
    {
        Judge(new Box(0, 0, 1456, 44)).Detail.ShouldBe("0, 0, +16, 0");
    }

    [Fact]
    public void An_empty_list_of_values_is_refused_naming_the_element()
    {
        Should.Throw<FidelityInputException>(() => JudgeOnly(new Box(0, 0, 1440, 44)))
            .Message.ShouldContain("header:Top");
    }

    [Theory]
    [InlineData("z")]
    [InlineData("X")]
    [InlineData("width")]
    [InlineData("")]
    public void An_unknown_value_is_refused_naming_the_element(string value)
    {
        Should.Throw<FidelityInputException>(() => JudgeOnly(new Box(0, 0, 1440, 44), "x", value))
            .Message.ShouldContain("header:Top");
    }

    [Fact]
    public void A_bad_list_is_refused_even_when_its_element_is_absent_from_the_dump()
    {
        Should.Throw<FidelityInputException>(() => GeometryComparison.Compare(
            Reference, [], new ExpectationFile("Main.dc.html", [new Expectation("header:Top", Compare: [])])));
    }

    // Review of slice 5a stream B: a panel that sits a little lower or higher as a whole is judged inside itself.

    private static ComparedElement JudgeAnchored(double anchorY, double appY) =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Top", true, 0, anchorY, 1440, 44), new DumpElement("header:Thread", true, 304, appY, 1136, 58)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Thread", Anchor: "header:Top")])).Elements.ShouldHaveSingleItem();

    [Fact]
    public void An_anchored_box_is_judged_on_its_y_from_its_anchor()
    {
        JudgeAnchored(anchorY: 2.1, appY: 46.1).Verdict.ShouldBe(Verdict.Ok);
    }

    [Fact]
    public void An_anchored_box_out_of_place_inside_its_anchor_is_a_defect()
    {
        JudgeAnchored(anchorY: 2.1, appY: 44).Verdict.ShouldBe(Verdict.Miss);
    }

    [Fact]
    public void An_anchor_missing_from_the_dump_is_missing()
    {
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Thread", true, 304, 44, 1136, 58)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Thread", Anchor: "header:Top")])).Elements.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.Missing);
    }

    // Review of feature 0035 stream C: a box in its place can still lie below the edge it must be over (a clipped warning).

    private static ComparedElement JudgeAbove(double belowY) =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Thread", true, 304, 44, 1136, 58), new DumpElement("div:footer", true, 304, belowY, 1136, 40)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Thread", Above: "div:footer")])).Elements.ShouldHaveSingleItem();

    [Fact]
    public void A_box_that_ends_at_or_over_the_edge_it_must_be_over_is_judged_as_usual()
    {
        JudgeAbove(belowY: 102).Verdict.ShouldBe(Verdict.Ok);
    }

    [Fact]
    public void A_box_in_its_place_that_runs_past_the_edge_it_must_be_over_is_a_defect()
    {
        ComparedElement judged = JudgeAbove(belowY: 101);

        (judged.Verdict, judged.Detail.Contains("div:footer", StringComparison.Ordinal)).ShouldBe((Verdict.Miss, true));
    }

    [Fact]
    public void An_edge_missing_from_the_dump_is_missing()
    {
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Thread", true, 304, 44, 1136, 58)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Thread", Above: "div:footer")])).Elements.ShouldHaveSingleItem().Verdict.ShouldBe(Verdict.Missing);
    }

    // Final review of feature 0035 stream C: a strip pushed up over what is above it must fail too.

    private static ComparedElement JudgeBelow(double aboveBottom) =>
        GeometryComparison.Compare(
            Reference,
            [new DumpElement("header:Thread", true, 304, 44, 1136, 58), new DumpElement("div:body", true, 304, aboveBottom - 30, 1136, 30)],
            new ExpectationFile("Main.dc.html", [new Expectation("header:Thread", Below: "div:body")])).Elements.ShouldHaveSingleItem();

    [Fact]
    public void A_box_that_starts_at_or_under_the_bottom_of_the_element_it_must_be_under_is_judged_as_usual()
    {
        JudgeBelow(aboveBottom: 44).Verdict.ShouldBe(Verdict.Ok);
    }

    [Fact]
    public void A_box_in_its_place_that_starts_over_the_element_it_must_be_under_is_a_defect()
    {
        ComparedElement judged = JudgeBelow(aboveBottom: 45);

        (judged.Verdict, judged.Detail.Contains("div:body", StringComparison.Ordinal)).ShouldBe((Verdict.Miss, true));
    }

    [Fact]
    public void The_reviewers_strip_moved_up_to_263_over_a_body_starting_at_322_is_a_defect()
    {
        // The strip's own reference is where the dump puts it, so only the edge can fail it.
        ReferenceFile reference = new("WsDoneWarningsStopMinimum", [new ReferenceElement("div", "commit status", 541, 263, 419, 245)]);
        ComparedElement judged = GeometryComparison.Compare(
            reference,
            [new DumpElement("div:commit body", true, 541, 322.4, 419, 1), new DumpElement("div:commit status", true, 541, 263, 419, 245)],
            new ExpectationFile("WsDoneWarningsStopMinimum", [new Expectation("div:commit status", Below: "div:commit body")])).Elements.ShouldHaveSingleItem();

        judged.Verdict.ShouldBe(Verdict.Miss);
    }

    /// <summary>A guard measured from the app once took a dialog whose buttons were under the window's edge for right (feature 0047, review of round A).</summary>
    [Theory]
    [InlineData(0, 607, true)]
    [InlineData(0, 608, false)]
    [InlineData(-1, 600, false)]
    [InlineData(860, 600, false)]
    public void A_dialogs_button_outside_the_window_is_a_defect_whatever_the_reference_says(double x, double y, bool isWithin)
    {
        ReferenceFile reference = new("Asked", [new ReferenceElement("div", "dialog", 0, 0, 10, 10), new ReferenceElement("button", "dialog Cancel", x, y, 101, 33)], new Viewport(960, 640));
        DumpElement[] dump = [new("div:dialog", true, 0, 0, 10, 10), new("button:dialog Cancel", true, x, y, 101, 33)];

        foreach (string expected in (string[])["div:dialog", "button:dialog Cancel"])
        {
            GeometryComparison.Compare(reference, dump, new ExpectationFile("Asked", [new Expectation(expected)])).Succeeded.ShouldBe(isWithin);
        }
    }
}
