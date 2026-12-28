using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The row views of section 6.2, built as the transcript builds them, for what a view model test cannot see:
/// the names assistive technology reads (AC-24), the start truncation and the buttons the card draws. The
/// accessibility tree itself is checked on Linux by scripts/fidelity/drive_slice2a.py.
/// </summary>
public sealed class ToolRowViewTests
{
    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Element> Tree(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Element>();

    private static FailureCardRow CardRow(FailureCard card) => new(card, "The run stopped unexpectedly. Retry continues from there.", () => Task.CompletedTask, () => Task.CompletedTask, new CommunityToolkit.Mvvm.Input.RelayCommand(() => { }));

    [Fact]
    public void A_tool_row_is_named_by_its_tool_target_and_status()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Edit", ToolKind.File, "notes.md", ToolCallStatus.Denied, "Outside the folder."), GroupPosition.Only));

        SemanticProperties.GetDescription(view).ShouldBe("Edit notes.md, denied");
    }

    [Fact]
    public void A_rebound_tool_row_takes_the_new_rows_name_and_height()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Edit", ToolKind.File, "notes.md", ToolCallStatus.Denied, "Outside."), GroupPosition.Only));
        ToolCallRow next = new(new ToolCallItem(2, "Read", ToolKind.File, "a.txt", ToolCallStatus.Running, null), GroupPosition.Middle);

        view.BindingContext = next;

        SemanticProperties.GetDescription(view).ShouldBe("Read a.txt, running");
        view.HeightRequest.ShouldBe(next.Height);
    }

    [Fact]
    public void A_status_change_renames_the_row()
    {
        ToolCallRow row = new(new ToolCallItem(1, "Read", ToolKind.File, "a.txt", ToolCallStatus.Running, null), GroupPosition.Only);
        View view = Bound(row);

        row.Update(new ToolCallItem(1, "Read", ToolKind.File, "a.txt", ToolCallStatus.Succeeded, null));

        SemanticProperties.GetDescription(view).ShouldBe("Read a.txt, done");
    }

    [Fact]
    public void A_commands_target_is_cut_at_its_end_and_its_tooltip_is_the_whole_command()
    {
        const string command = "npm test -- providers --reporter=dot --bail";
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Bash", ToolKind.Command, command, ToolCallStatus.Succeeded, "Done in 3.2s"), GroupPosition.Only));
        Label target = Tree(view).OfType<Label>().Single(label => label.Text == command);

        target.LineBreakMode.ShouldBe(LineBreakMode.TailTruncation);
        ToolTipProperties.GetText(target).ShouldBe(command);
    }

    [Fact]
    public void A_paths_tooltip_is_the_whole_path()
    {
        const string path = "src/providers/anthropic/provider.ts";
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Read", ToolKind.File, path, ToolCallStatus.Succeeded, null), GroupPosition.Only));

        Tree(view).OfType<Label>().Count(label => ToolTipProperties.GetText(label) as string == path).ShouldBe(1);
    }

    [Fact]
    public void The_tail_sits_beside_a_two_pixel_rule()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Bash", ToolKind.Command, "npm test", ToolCallStatus.Failed, "1 failed\nDone"), GroupPosition.Only));

        Tree(view).OfType<Label>().Single(label => label.Text == "1 failed").LineBreakMode.ShouldBe(LineBreakMode.TailTruncation);
        BoxView rule = Tree(view).OfType<BoxView>().Single(box => DesignId.GetId(box) == TranscriptRowTemplate.ToolTailRuleId);
        rule.WidthRequest.ShouldBe(2);
        rule.IsVisible.ShouldBeTrue();
    }

    [Fact]
    public void The_target_is_cut_at_its_start_and_the_tail_at_its_end()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Read", ToolKind.File, "very/long/path/notes/todo.md", ToolCallStatus.Failed, "Too large."), GroupPosition.Only));
        Label[] labels = [.. Tree(view).OfType<Label>()];

        labels.Single(label => label.Text == "very/long/path/notes/todo.md").LineBreakMode.ShouldBe(LineBreakMode.HeadTruncation);
        labels.Single(label => label.Text == "Too large.").LineBreakMode.ShouldBe(LineBreakMode.TailTruncation);
    }

    [Fact]
    public void A_retried_divider_has_its_rule_its_time_and_its_note()
    {
        View view = Bound(new RetriedRow(4, "Local models only, please.", "14:32"));

        Tree(view).OfType<BoxView>().ShouldContain(box => DesignId.GetId(box) == TranscriptRowTemplate.RetriedRuleId);
        Tree(view).OfType<Label>().Single(label => label.Text == "14:32").IsVisible.ShouldBeTrue();
        Tree(view).OfType<Label>().Single(label => label.Text == "Local models only, please.").IsVisible.ShouldBeTrue();
        SemanticProperties.GetDescription(view).ShouldBe("Retried at 14:32: Local models only, please.");
    }

    [Fact]
    public void A_retried_divider_with_no_note_hides_the_notes_line()
    {
        View view = Bound(new RetriedRow(4, string.Empty, "14:32"));

        Tree(view).OfType<Label>().Where(label => label.IsVisible).Select(label => label.Text).ShouldBe(["Retried", "14:32"]);
    }

    [Fact]
    public void The_card_is_a_group_named_by_its_title_with_keyboard_buttons()
    {
        View view = Bound(CardRow(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, null, 2)));

        Element group = Tree(view).Single(element => element is VisualElement visual && SemanticProperties.GetDescription(visual) == "The run stopped");
        ContentButton retry = Tree(view).OfType<ContentButton>().Single();
        SemanticProperties.GetDescription(retry).ShouldBe("Retry");
        DesignId.GetId(retry).ShouldBe("button:Retry");
        retry.IsVisible.ShouldBeTrue();
        Button stop = Tree(view).OfType<Button>().Single(button => button.Text == "Stop the thread");
        DesignId.GetId(stop).ShouldBe("button:Stop the thread");
        group.ShouldNotBeNull();
    }

    [Fact]
    public void The_card_never_draws_switch_provider()
    {
        View retryable = Bound(CardRow(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, null, 2)));
        View stuck = Bound(CardRow(new FailureCard(RunErrorKind.ModelUnavailable, CanRetry: false, null, 0)));

        foreach (View view in new[] { retryable, stuck })
        {
            Tree(view).OfType<Button>().Select(button => button.Text).ShouldNotContain("Switch provider");
            Tree(view).OfType<Label>().Select(label => label.Text).ShouldNotContain("Switch provider");
        }
    }

    [Fact]
    public void A_card_that_cannot_be_retried_shows_open_providers_and_hides_retry()
    {
        View view = Bound(CardRow(new FailureCard(RunErrorKind.ModelUnavailable, CanRetry: false, null, 0)));

        Tree(view).OfType<ContentButton>().Single().IsVisible.ShouldBeFalse();
        Tree(view).OfType<Button>().Single(button => button.Text == "Open Providers").IsVisible.ShouldBeTrue();
    }

    [Fact]
    public void The_cards_stopped_mark_carries_the_design_id_the_geometry_check_reads()
    {
        View view = Bound(CardRow(new FailureCard(RunErrorKind.ProcessExited, CanRetry: true, null, 2)));

        StatusMark mark = Tree(view).OfType<StatusMark>().Single();
        DesignId.GetId(mark).ShouldBe("svg:card-stopped");
        SemanticProperties.GetDescription(mark).ShouldBe("Failed");
    }

    private static ToolCallRow CommandRow(long seq, ToolCallStatus status, ToolCallDecision decision = ToolCallDecision.None) =>
        new(new ToolCallItem(seq, "run", ToolKind.Command, "dotnet test tests/Saffron.UI.Tests --no-build", status, null, decision), GroupPosition.Only);

    private static Grid LineOf(View view) => Tree(view).OfType<Grid>().Single(grid => grid.ColumnDefinitions.Count == 3);

    [Fact]
    public void A_command_row_is_a_button_that_opens_its_output()
    {
        ToolCallRow row = CommandRow(1, ToolCallStatus.Running);

        ContentButton button = Tree(Bound(row)).OfType<ContentButton>().Single();

        (button.Command, DesignId.GetId(button)).ShouldBe((row.ToggleCommand, TranscriptRowTemplate.CommandRowId));
    }

    [Fact]
    public void A_file_call_row_is_not_a_button()
    {
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "Read", ToolKind.File, "a.txt", ToolCallStatus.Succeeded, null), GroupPosition.Only));

        Tree(view).OfType<ContentButton>().ShouldBeEmpty();
    }

    [Fact]
    public void An_opened_rows_output_is_one_named_region_drawing_the_rows_lines()
    {
        ToolCallRow row = CommandRow(1, ToolCallStatus.Running);
        View view = Bound(row);

        row.ToggleCommand.Execute(null);

        VirtualList output = Tree(view).OfType<VirtualList>().Single();
        (output.IsVisible, ReferenceEquals(output.Source, row.OutputRows), SemanticProperties.GetDescription(output)).ShouldBe((true, true, "Output of dotnet test tests/Saffron.UI.Tests --no-build"));
    }

    [Fact]
    public void An_opened_refusal_is_a_region_named_as_the_reason_and_not_as_output()
    {
        // Issue #31: the command never ran.
        ToolCallRow row = new(new ToolCallItem(1, "run", ToolKind.Command, "dotnet test", ToolCallStatus.Refused, "why\nwho\nwhat to do"), GroupPosition.Only);
        View view = Bound(row);

        row.ToggleCommand.Execute(null);

        SemanticProperties.GetDescription(Tree(view).OfType<Label>().Single(label => DesignId.GetId(label) == TranscriptRowTemplate.ToolReasonId)).ShouldBe("Why dotnet test was not run: why\nwho\nwhat to do");
    }

    [Fact]
    public void An_opened_row_stays_open_when_its_view_is_given_another_row_and_given_it_back()
    {
        ToolCallRow open = CommandRow(1, ToolCallStatus.Running);
        open.ToggleCommand.Execute(null);
        View view = Bound(open);

        view.BindingContext = CommandRow(2, ToolCallStatus.Running);
        view.BindingContext = open;

        (Tree(view).OfType<VirtualList>().Single().IsVisible, view.HeightRequest, SemanticProperties.GetDescription(view))
            .ShouldBe((true, open.Height, "run dotnet test tests/Saffron.UI.Tests --no-build, running, output shown"));
    }

    [Fact]
    public void A_closed_rows_output_is_hidden()
    {
        View view = Bound(CommandRow(1, ToolCallStatus.Succeeded));

        Tree(view).OfType<VirtualList>().Single().IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void The_status_column_follows_the_word_as_the_status_changes_in_place()
    {
        ToolCallRow row = CommandRow(1, ToolCallStatus.Running);
        View view = Bound(row);

        row.Update(new ToolCallItem(1, "run", ToolKind.Command, row.Target, ToolCallStatus.WaitingForYou, null));

        LineOf(view).ColumnDefinitions[2].Width.ShouldBe(new GridLength(row.StatusWidth));
    }

    [Fact]
    public void A_recycled_view_given_a_row_with_a_longer_word_widens_its_status_column()
    {
        View view = Bound(CommandRow(1, ToolCallStatus.Succeeded));
        ToolCallRow longer = CommandRow(2, ToolCallStatus.Succeeded, ToolCallDecision.AllowedOnce);

        view.BindingContext = longer;

        LineOf(view).ColumnDefinitions[2].Width.ShouldBe(new GridLength(longer.StatusWidth));
    }

    /// <summary>A name longer than the frames' column has room of its own, up to the longest of Saffron's own; past that it is cut, and whole in its tooltip (infosec over e79b6919, L-3).</summary>
    [Theory]
    [InlineData("Write", "Write", 1136)]
    [InlineData("WebFetch", "WebFetch", 1136)]
    [InlineData("NotebookEdit", "NotebookEdit", 420)]
    [InlineData("a_name_the_agent_made_up", "a_name_the_…", 1136)]
    [InlineData("a_name_the_agent_made_up", "a_name_the_…", 420)]
    [InlineData("一二三四五六七八九十一二", "一二三四…", 1136)] // feature 0048, AC-4: cut by reckoning, so that what is copied is what is drawn
    [InlineData("abcdefghij😀zzz", "abcdefghij…", 1136)]
    [InlineData(@"no_such\u{A}tool", "no_such…", 1136)]
    public void A_tools_name_never_runs_over_what_the_call_was_for(string tool, string drawn, double rowWidth)
    {
        ToolCallRow row = new(new ToolCallItem(1, tool, ToolKind.Other, "notes.md", ToolCallStatus.Denied, null), GroupPosition.Only);
        View view = Bound(new ToolCallRow(new ToolCallItem(2, "Read", ToolKind.Other, "a.txt", ToolCallStatus.Denied, null), GroupPosition.Only));

        view.BindingContext = row;
        LaidOut.Attach(view);
        ((IView)view).Measure(rowWidth, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, rowWidth, row.Height));

        Label name = Tree(view).OfType<Label>().Single(label => label.Text == drawn);
        Label target = Tree(view).OfType<Label>().Single(label => label.Text == "notes.md");
        double wide = drawn.Length * Metrics.ToolBox.TargetFontSize * Metrics.ToolBox.MonoAdvanceEm;
        (LaidOut.RightIn(target, view) - target.Frame.Width - (LaidOut.RightIn(name, view) - name.Frame.Width)).ShouldBeGreaterThanOrEqualTo(wide + Metrics.ToolBox.ColumnGap);
        target.Frame.Width.ShouldBeGreaterThan(0);

        // The column counts characters as narrow ones; the label would cut what is wider than was reckoned.
        name.LineBreakMode.ShouldBe(LineBreakMode.TailTruncation);
        ToolTipProperties.GetText(name).ShouldBe(drawn == tool && System.Text.Ascii.IsValid(tool) ? null : tool);
        SemanticProperties.GetDescription(view).ShouldBe(tool + " notes.md, denied");

        // A name that fits has the frames' column, also in a view that had a longer one.
        view.BindingContext = new ToolCallRow(new ToolCallItem(3, "Write", ToolKind.File, "a.txt", ToolCallStatus.Denied, null), GroupPosition.Only);
        LineOf(view).ColumnDefinitions[0].Width.ShouldBe(new GridLength(Metrics.ToolBox.NameColumn));
        ToolTipProperties.GetText(name).ShouldBeNull();
    }

    [Theory]
    [InlineData(1136)]
    [InlineData(420)]
    public void The_status_word_is_never_cut_and_ends_inside_the_box_the_target_gives_way(double rowWidth)
    {
        // Feature 0022, AC-7: "waiting for yo" on GTK. The list arranges a row again without measuring it when its status
        // changes in place, so the row lays its parts out afresh at the width it is given.
        ToolCallRow row = CommandRow(1, ToolCallStatus.Running);
        View view = Bound(row);
        LaidOut.Attach(view);
        ((IView)view).Measure(rowWidth, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, rowWidth, row.Height));

        row.Update(new ToolCallItem(1, "run", ToolKind.Command, row.Target, ToolCallStatus.WaitingForYou, null));
        ((IView)view).Arrange(new Rect(0, 0, rowWidth, row.Height));

        HorizontalStackLayout status = Tree(view).OfType<HorizontalStackLayout>().Single(stack => stack.Children.OfType<Label>().Any());
        double right = rowWidth - Metrics.Transcript.PaddingHorizontal - Metrics.ToolBox.SideInset;
        (status.Frame.Width, LaidOut.RightIn(status, view)).ShouldBe((row.StatusWidth, right));
    }

    [Fact]
    public void A_refused_command_rows_button_is_off_and_not_dimmed()
    {
        // Review of c90393f: a command that never ran has nothing to open, and is not a tab stop; it looks as any row.
        ToolCallRow row = CommandRow(1, ToolCallStatus.Refused);

        ContentButton button = Tree(Bound(row)).OfType<ContentButton>().Single();

        (button.IsEnabled, ButtonStates.ShapeOf(ButtonVariant.CommandRow).DisabledOpacity).ShouldBe((false, 1));
    }

    /// <summary>
    /// DELTA-2026-12-27-tool-rows: a row draws its own part of the box, all of the row high, and a line only where the box ends. Under the end are the 16 to what
    /// comes after it; a row that goes on from another lies over it, its fill further than its border's colour, so that no screen's scale leaves a line between them.
    /// </summary>
    [Theory]
    [InlineData(GroupPosition.Only, 0, 42, 1, 41)]
    [InlineData(GroupPosition.First, 0, 34, 1, 34)]
    [InlineData(GroupPosition.Middle, -1, 23, -2, 23)]
    [InlineData(GroupPosition.Last, -1, 31, -2, 30)]
    public void A_row_draws_its_own_part_of_the_box(GroupPosition position, double top, double bottom, double fillTop, double fillBottom)
    {
        ToolCallRow row = new(new ToolCallItem(1, "Read", ToolKind.File, "a.txt", ToolCallStatus.Succeeded, null), position);
        View view = Bound(row);
        LaidOut.Attach(view);
        ((IView)view).Measure(600, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, 600, row.Height));

        Border box = Tree(view).OfType<Border>().Single(border => DesignId.GetId(border) == TranscriptRowTemplate.ToolBoxId);
        Border fill = Tree(view).OfType<Border>().Single(border => DesignId.GetId(border) == TranscriptRowTemplate.ToolBoxFillId);

        (box.Frame.Left, box.Frame.Top, box.Frame.Right, box.Frame.Bottom).ShouldBe((0, top, 600 - (2 * Metrics.Transcript.PaddingHorizontal), bottom));
        (fill.Frame.Left, fill.Frame.Top, fill.Frame.Right, fill.Frame.Bottom).ShouldBe((1, fillTop, box.Frame.Right - 1, fillBottom));
        (box.StrokeThickness, fill.StrokeThickness).ShouldBe((0, 0));
        double topRadius = position is GroupPosition.Only or GroupPosition.First ? 10 : 0;
        double bottomRadius = position is GroupPosition.Only or GroupPosition.Last ? 10 : 0;
        ((Microsoft.Maui.Controls.Shapes.RoundRectangle)box.StrokeShape!).CornerRadius.ShouldBe(new CornerRadius(topRadius, topRadius, bottomRadius, bottomRadius));
        ((Microsoft.Maui.Controls.Shapes.RoundRectangle)fill.StrokeShape!).CornerRadius
            .ShouldBe(new CornerRadius(Math.Max(0, topRadius - 1), Math.Max(0, topRadius - 1), Math.Max(0, bottomRadius - 1), Math.Max(0, bottomRadius - 1)));
    }

    private static (ToolCallRow Row, View View, ContentButton Link, Label Status) Command(ToolCallStatus status, bool network = false)
    {
        ToolCallItem item = new(1, "run", ToolKind.Command, "npm test", status, null) { Network = network, Run = new CommandRun("npm test", status == ToolCallStatus.Running ? CommandState.Running : CommandState.Exited, 0, CommandActor.Agent, "developer") };
        ToolCallRow row = new(item, GroupPosition.Only, openInTerminal: (_, _) => { });
        View view = Bound(row);
        ContentView page = new() { Content = view };
        Themes.Apply(page.Resources, Saffron.UI.Design.Generated.SaffronPalette.Dark);
        LaidOut.Attach(view);
        LayOut(view, row);
        return (row, view, Tree(view).OfType<ContentButton>().Single(button => DesignId.GetId(button) == TranscriptRowTemplate.OpenInTerminalId),
            Tree(view).OfType<Label>().Single(label => label.Text == row.StatusText));
    }

    private static void LayOut(View view, ToolCallRow row)
    {
        ((IView)view).Measure(600, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, 600, row.Height));
    }

    private static double Left(View view, VisualElement within)
    {
        double left = 0;
        for (Element? at = view; at is VisualElement element && !ReferenceEquals(at, within); at = at.Parent)
        {
            left += element.Frame.X;
        }

        return left;
    }

    /// <summary>DQ-394: a quiet, underlined link before the outcome, which stays where it is. Always there on a command that runs or failed.</summary>
    [Theory]
    [InlineData(ToolCallStatus.Running, true)]
    [InlineData(ToolCallStatus.Failed, true)]
    [InlineData(ToolCallStatus.Succeeded, false)]
    [InlineData(ToolCallStatus.Interrupted, false)]
    public void Open_in_terminal_is_before_the_outcome_and_always_shown_on_a_command_that_runs_or_failed(ToolCallStatus status, bool shows)
    {
        (ToolCallRow row, View view, ContentButton link, Label outcome) = Command(status);
        Label words = Tree(link).OfType<Label>().Single();

        (link.Opacity, link.IsVisible).ShouldBe((shows ? 1 : 0, true));
        (words.Text, words.TextDecorations).ShouldBe(("open in terminal", TextDecorations.Underline));
        words.GetValue(Label.TextColorProperty).ShouldBe(Saffron.UI.Design.Generated.SaffronPalette.Dark.TextSecondary, "never the outcome's");
        (Left(outcome, view) - (Left(link, view) + link.Width)).ShouldBeGreaterThanOrEqualTo(Metrics.ToolBox.ColumnGap - 0.001);

        // Room is kept for it only where it always shows, so that the outcome is at the same place in all of them.
        ToolCallRow plain = new(new ToolCallItem(1, "run", ToolKind.Command, "npm test", status, null), GroupPosition.Only);
        View other = Bound(plain);
        LaidOut.Attach(other);
        LayOut(other, plain);
        Left(outcome, view).ShouldBe(Left(Tree(other).OfType<Label>().Single(label => label.Text == plain.StatusText), other), 0.001);
        SemanticProperties.GetDescription(link).ShouldBe(row.TerminalName);
    }

    /// <summary>On the others it lies over the command's end while the pointer or the focus is on the row, and moves nothing; the network's label stays in view.</summary>
    [Fact]
    public void On_a_command_that_is_done_open_in_terminal_shows_under_the_pointer_or_the_focus()
    {
        (_, View view, ContentButton link, Label outcome) = Command(ToolCallStatus.Succeeded, network: true);
        ContentButton button = Tree(view).OfType<ContentButton>().Single(button => DesignId.GetId(button) == TranscriptRowTemplate.CommandRowId);
        Label network = Tree(view).OfType<Label>().Single(label => label.Text == RunSentences.NetworkLabel);
        double before = Left(outcome, view);
        List<double> shown = [link.Opacity];
        button.PointerState = ButtonPointerState.Hover;
        shown.Add(link.Opacity);
        (button.PointerState, link.PointerState) = (ButtonPointerState.Rest, ButtonPointerState.Hover);
        shown.Add(link.Opacity);
        link.PointerState = ButtonPointerState.Rest;
        shown.Add(link.Opacity);
        link.KeyboardFocusVisible = true;
        shown.Add(link.Opacity);
        link.KeyboardFocusVisible = false;
        button.KeyboardFocusVisible = true;
        shown.Add(link.Opacity);

        shown.ShouldBe([0, 1, 1, 0, 1, 1]);
        Left(outcome, view).ShouldBe(before);
        (Left(link, view) + link.Width).ShouldBeLessThanOrEqualTo(Left(network, view) + 0.001);
        Tree(link).OfType<Grid>().First().GetValue(VisualElement.BackgroundColorProperty).ShouldBe(Saffron.UI.Design.Generated.SaffronPalette.Dark.TermBg, "the command isn't seen through it");
    }

    /// <summary>The words at a row's right are on one line with each other and on the command's baseline; the pixels are check-tool-rows.sh's.</summary>
    [Fact]
    public void The_words_at_a_rows_right_are_all_lowered_to_the_commands_baseline()
    {
        ToolCallItem item = new(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null) { Network = true, Run = new CommandRun("npm test", CommandState.Exited, 0, CommandActor.Agent, "developer") };
        ToolCallRow row = new(item, GroupPosition.Only, openInTerminal: (_, _) => { });
        View view = Bound(row);

        double[] drops = [.. Tree(view).OfType<Label>().Where(label => label.Text == row.StatusText || label.Text == ToolCallRow.TerminalText).Select(Drop)];

        drops.ShouldBe([Metrics.ToolBox.StatusDrop, Metrics.ToolBox.StatusDrop]);

        double Drop(Element label)
        {
            double drop = 0;
            for (Element? at = label; at is VisualElement element && at != view; at = at.Parent)
            {
                // On GTK a button's content is where the button puts it.
                drop += at.Parent is ContentButton ? 0 : element.TranslationY;
            }

            return drop;
        }
    }
}
