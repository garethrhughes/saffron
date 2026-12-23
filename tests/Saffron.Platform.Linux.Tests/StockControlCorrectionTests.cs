using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>The decisions of the stock Button, Entry and Editor corrections (spike S6), which need no display.</summary>
public sealed class StockControlCorrectionTests
{
    private const int Frames = 3;

    [Fact]
    public void A_control_given_a_class_gets_the_base_class_and_that_class()
    {
        CssClassChange change = StockControlsHaveNoCssClass.Plan("sf", applied: null, wanted: "raised");

        Describe(change).ShouldBe("-[] +[sf,raised]");
    }

    [Fact]
    public void A_changed_class_replaces_the_one_applied_before()
    {
        CssClassChange change = StockControlsHaveNoCssClass.Plan("sf", applied: "raised", wanted: "ghost");

        Describe(change).ShouldBe("-[raised] +[sf,ghost]");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_control_whose_class_is_taken_away_loses_it_and_the_base_class(string? wanted)
    {
        CssClassChange change = StockControlsHaveNoCssClass.Plan("sf", applied: "raised", wanted);

        Describe(change).ShouldBe("-[raised,sf] +[]");
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "")]
    [InlineData("raised", "raised")]
    public void Nothing_changes_when_the_class_is_what_was_applied(string? applied, string? wanted)
    {
        CssClassChange change = StockControlsHaveNoCssClass.Plan("sf", applied, wanted);

        Describe(change).ShouldBe("-[] +[]");
    }

    [Fact]
    public void A_widget_is_claimed_once_however_often_the_mapper_runs()
    {
        OncePerInstance<object> once = new();
        object widget = new();
        once.TryClaim(widget);

        once.TryClaim(widget).ShouldBeFalse();
    }

    [Fact]
    public void Each_widget_is_claimed_on_its_own()
    {
        OncePerInstance<object> once = new();
        once.TryClaim(new object());

        once.TryClaim(new object()).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Remove notes", "Remove notes")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_accessible_name_is_the_description_when_there_is_one(string? description, string? name)
    {
        EntryAndEditorHaveNoAccessibleName.NameFor(description).ShouldBe(name);
        ButtonIsNamedByItsTextAlone.NameFor(description).ShouldBe(name);
    }

    [Fact]
    public void Only_a_masked_field_is_a_password_to_an_input_method()
    {
        PasswordFieldSaysNoPurpose.PurposeFor(isPassword: true).ShouldBe(Gtk.InputPurpose.Password);
        PasswordFieldSaysNoPurpose.PurposeFor(isPassword: false).ShouldBeNull();
    }

    [Fact]
    public void A_text_change_asks_for_a_frame_callback()
    {
        EditorRemeasure remeasure = new(Frames);

        remeasure.Arm().ShouldBeTrue();
    }

    [Fact]
    public void A_second_text_change_while_frames_are_pending_adds_no_second_callback()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.Arm();
        remeasure.Tick();

        remeasure.Arm().ShouldBeFalse();
    }

    [Fact]
    public void The_callback_stays_for_three_frames_and_is_done_after_the_third()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.Arm();

        bool[] kept = [remeasure.Tick(), remeasure.Tick(), remeasure.Tick()];

        kept.ShouldBe([true, true, false]);
    }

    [Fact]
    public void A_second_text_change_while_frames_are_pending_starts_the_count_again()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.Arm();
        remeasure.Tick();
        remeasure.Tick();
        remeasure.Arm();

        bool[] kept = [remeasure.Tick(), remeasure.Tick(), remeasure.Tick()];

        kept.ShouldBe([true, true, false]);
    }

    [Fact]
    public void A_text_change_after_the_count_ran_out_asks_for_a_callback_again()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.Arm();
        remeasure.Tick();
        remeasure.Tick();
        remeasure.Tick();

        remeasure.Arm().ShouldBeTrue();
    }

    [Fact]
    public void A_frame_nobody_armed_keeps_no_callback()
    {
        new EditorRemeasure(Frames).Tick().ShouldBeFalse();
    }

    [Fact]
    public void A_measure_started_inside_a_measure_is_refused()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.TryEnter();

        remeasure.TryEnter().ShouldBeFalse();
    }

    [Fact]
    public void A_measure_is_allowed_again_once_the_one_before_it_has_left()
    {
        EditorRemeasure remeasure = new(Frames);
        remeasure.TryEnter();
        remeasure.Exit();

        remeasure.TryEnter().ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(18, true)]
    public void When_the_text_fits_a_scrolled_view_goes_back_to_the_top_at_once(double value, bool reset)
    {
        EditorDoesNotGrowWithItsText.ShouldResetNow(value).ShouldBe(reset);
    }

    [Theory]
    [InlineData(20, 40, 40, true)] // still scrolled, and the box has grown to hold everything
    [InlineData(20, 40.4, 40, true)] // within the half pixel GTK's whole-pixel sizes can differ by
    [InlineData(0, 40, 40, false)] // already at the top
    [InlineData(20, 140, 120, false)] // more text than the box: the scroll position is the user's
    public void After_the_next_dispatch_the_view_goes_back_to_the_top_only_if_everything_still_fits(double value, double upper, double pageSize, bool reset)
    {
        EditorDoesNotGrowWithItsText.ShouldResetAfterDispatch(value, upper, pageSize).ShouldBe(reset);
    }

    [Theory]
    [InlineData(638, 638)]
    [InlineData(0, double.PositiveInfinity)]
    [InlineData(-1, double.PositiveInfinity)]
    public void The_editor_is_measured_at_its_current_width_when_it_has_one(double currentWidth, double constraint)
    {
        EditorDoesNotGrowWithItsText.WidthConstraint(currentWidth).ShouldBe(constraint);
    }

    [Theory]
    [InlineData(40, 638, true)] // first laid out narrow, then given its real width (CI run 47016839797)
    [InlineData(638, 400, true)] // the window made narrower: the text wraps again
    [InlineData(638, 638, false)] // only the height changed, which the measure itself causes
    [InlineData(638, 638.4, false)] // within half a pixel
    public void The_editor_is_measured_again_when_its_width_changes(double measuredAt, double width, bool again)
    {
        EditorDoesNotGrowWithItsText.ShouldRemeasureForWidth(measuredAt, width).ShouldBe(again);
    }

    private static string Describe(CssClassChange change) =>
        $"-[{string.Join(',', change.Remove)}] +[{string.Join(',', change.Add)}]";
}
