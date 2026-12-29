using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0013, section 6 (AC-8, AC-11): a workflow step's header row and the event log's handoff row.</summary>
public sealed class StepHeaderRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Working = new(Id, "Provider", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true);
    private static readonly StepHeaderItem Plan = new(2, 1, "plan", "architect", "opus");

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private ThreadViewModel Shown(params ThreadItem[] items)
    {
        _harness.World.Threads.AddThread(Working, items, Free);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Working, items, items[0].Seq, HasOlder: false, Free)))));
        return thread;
    }

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        ContentView host = new() { Content = view };
        Themes.Apply(host.Resources, SaffronPalette.Dark);
        TextStyles.AddTo(host.Resources, TextRendering.Standard);
        return view;
    }

    private static IEnumerable<T> All<T>(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<T>();

    private static bool IsShown(Element element)
    {
        for (Element? at = element; at is not null; at = at.Parent)
        {
            if (at is VisualElement { IsVisible: false })
            {
                return false;
            }
        }

        return true;
    }

    private static Label LabelOf(View view, string text) => All<Label>(view).Single(label => label.Text == text);

    [Fact]
    public void A_header_whose_loop_stopped_says_why_after_its_outcome()
    {
        // Feature 0028, AC-6; DQ-236, as built.
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.Done });

        row.Update(Plan with { Outcome = StepOutcome.Done, LoopEnd = LoopEndReason.Unchanged }).ShouldBeTrue();

        row.OutcomeText.ShouldBe("Done · loop stopped: no change");
    }

    /// <summary>DQ-236 (LoopsAndStages): the outcome keeps its colour, and why the loop stopped is after it in the secondary ink.</summary>
    [Fact]
    public void Why_a_loop_stopped_is_drawn_quietly_after_the_outcome_and_only_when_it_did()
    {
        View stopped = Bound(new StepHeaderRow(Plan with { Outcome = StepOutcome.Done, LoopEnd = LoopEndReason.Blocked }));
        View went = Bound(new StepHeaderRow(Plan with { Outcome = StepOutcome.Done }));

        ResourceDictionary dark = [];
        Themes.Apply(dark, SaffronPalette.Dark);
        (LabelOf(stopped, "Done").TextColor, LabelOf(stopped, "· loop stopped: blocked").TextColor).ShouldBe(((Color)dark["Color.Ok"], (Color)dark["Color.TextSecondary"]));
        All<Label>(went).Where(label => label.IsVisible && label.Text.StartsWith('·')).ShouldBeEmpty();
    }

    [Fact]
    public void A_steps_header_is_drawn_before_its_message_with_its_number_agent_and_model()
    {
        ThreadViewModel thread = Shown(
            new UserMessageItem(1, "Add a provider"),
            Plan,
            new AgentMessageItem(4, [], IsStreaming: false, WasInterrupted: false, "opus"));

        _harness.Ui.Run(() => thread.Rows.Rows.Select(row => row.GetType().Name).ToList()).ShouldBe(["UserMessageRow", "StepHeaderRow", "ModelLineRow"]);
        StepHeaderRow header = _harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Single());
        _harness.Ui.Run(() => (header.StepText, header.Agent, header.Model, header.OutcomeText)).ShouldBe(("Step 1", "architect", "opus", string.Empty));
    }

    [Fact]
    public void A_header_appended_live_changes_its_outcome_in_place()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(new UserMessageItem(1, "Add a provider")));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemsAppended([Plan]))));
        StepHeaderRow header = _harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Single());
        List<string> seen = [];

        foreach (StepOutcome outcome in new[] { StepOutcome.HandedOff, StepOutcome.None, StepOutcome.Failed, StepOutcome.Done })
        {
            _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = outcome }))));
            _harness.Ui.Post(() => seen.Add(thread.Rows.Rows.OfType<StepHeaderRow>().Single() == header ? header.OutcomeText : "replaced"));
        }

        seen.ShouldBe(["Handed off", string.Empty, "Failed", "Done"]);
    }

    [Fact]
    public async Task Headers_paged_in_from_older_items_are_drawn()
    {
        ThreadItem[] items =
        [
            new UserMessageItem(1, "Add a provider"),
            Plan with { Outcome = StepOutcome.HandedOff },
            .. Enumerable.Range(3, ThreadViewModel.PageSize).Select(seq => (ThreadItem)new UserMessageItem(seq, $"m{seq}")),
        ];
        _harness.World.Threads.AddThread(Working, items, Free);
        using ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        await _harness.Ui.Until(() => thread.Rows.Count == items.Length);

        _harness.Ui.Run(() => thread.Rows[1]).ShouldBeOfType<StepHeaderRow>().OutcomeText.ShouldBe("Handed off");
    }

    [Fact]
    public void A_step_in_a_loop_reads_step_n_round_r_and_is_drawn_in_capitals()
    {
        // Feature 0016, section 4 (WsRounds.dc.html, "Step 3 · round 3").
        StepHeaderRow header = new(new StepHeaderItem(2, 3, "reviewer", "reviewer", "sonnet", Round: 3));

        (header.StepText, header.StepLabel).ShouldBe(("Step 3 · round 3", "STEP 3 · ROUND 3"));
        header.AccessibleName.ShouldStartWith("Step 3 · round 3, reviewer");
        new StepHeaderRow(Plan).StepText.ShouldBe("Step 1");
    }

    [Fact]
    public void The_row_draws_step_n_in_capitals_the_agent_the_model_and_a_rule()
    {
        View view = Bound(new StepHeaderRow(Plan));

        All<Label>(view).Where(IsShown).Select(label => label.Text).ShouldBe(["STEP 1", "architect", "opus"]);
        BoxView rule = All<BoxView>(view).Single(box => DesignId.GetId(box) == TranscriptRowTemplate.StepRuleId);
        (rule.HeightRequest, rule.Color).ShouldBe((1, SaffronPalette.Dark.BorderColor));
    }

    [Fact]
    public void Step_n_is_10px_bold_tracked_secondary_the_agent_semibold_title_ink_the_model_mono_11_secondary()
    {
        View view = Bound(new StepHeaderRow(Plan));

        Label step = LabelOf(view, "STEP 1");
        Label agent = LabelOf(view, "architect");
        Label model = LabelOf(view, "opus");
        (step.FontFamily, step.FontSize, step.CharacterSpacing, step.TextColor).ShouldBe((Fonts.Geist700, 10, 0.8, SaffronPalette.Dark.TextSecondary));
        (agent.FontFamily, agent.FontSize, agent.TextColor).ShouldBe((Fonts.Geist600, 13, SaffronPalette.Dark.TitleInk));
        (model.FontFamily, model.FontSize, model.TextColor).ShouldBe((Fonts.GeistMono400, 11, SaffronPalette.Dark.TextSecondary));
    }

    [Theory]
    [InlineData(StepOutcome.HandedOff, "Handed off")]
    [InlineData(StepOutcome.Done, "Done")]
    public void A_finished_step_says_so_in_ok_after_the_check(StepOutcome outcome, string words)
    {
        View view = Bound(new StepHeaderRow(Plan with { Outcome = outcome }));

        Label said = LabelOf(view, words);
        (IsShown(said), said.FontSize, said.TextColor).ShouldBe((true, 12, SaffronPalette.Dark.Ok));
        All<Microsoft.Maui.Controls.Shapes.Path>(view).Where(IsShown).Select(path => ((Microsoft.Maui.Controls.SolidColorBrush)path.Stroke!).Color)
            .ShouldBe([SaffronPalette.Dark.Ok]);
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepCheckId);
    }

    /// <summary>DQ-484 (infosec H-S25, H-S26): the agent's own word, in the colour of what it means; and the mark goes with the colour (DQ-536).</summary>
    [Theory]
    [InlineData(StepWordMeaning.Met, "Color.Ok", TranscriptRowTemplate.StepCheckId)]
    [InlineData(StepWordMeaning.Danger, "Color.Danger", TranscriptRowTemplate.StepCrossId)]
    [InlineData(StepWordMeaning.Blocked, "Color.Warn", TranscriptRowTemplate.StepWarnId)]
    [InlineData(StepWordMeaning.Plain, "Color.TextSecondary", null)]
    public void An_agents_word_is_drawn_in_place_of_saffrons_and_said_to_be_the_agents(StepWordMeaning meaning, string role, string? mark)
    {
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.HandedOff, Word = new StepWord("Not sure", meaning) });
        View view = Bound(row);

        ResourceDictionary dark = [];
        Themes.Apply(dark, SaffronPalette.Dark);
        Label said = LabelOf(view, "Not sure");
        (IsShown(said), said.TextColor).ShouldBe((true, (Color)dark[role]));
        All<Microsoft.Maui.Controls.Shapes.Path>(view).Where(IsShown).Select(DesignId.GetId).ShouldBe(mark is null ? [] : [mark]);
        All<Label>(view).ShouldNotContain(label => IsShown(label) && label.Text == "Handed off");
        SemanticProperties.GetDescription(view).ShouldBe("Step 1, architect, opus, the agent said Not sure");
        row.Announcement.ShouldBe("Step 1, architect, the agent said Not sure");
    }

    /// <summary>DQ-537: that an agent says it failed is its own word, never Saffron's outcome.</summary>
    [Fact]
    public void An_agent_that_says_it_failed_has_the_triangle()
    {
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.HandedOff, Word = new StepWord("Says it failed", StepWordMeaning.SaysFailed) });
        View view = Bound(row);

        LabelOf(view, "Says it failed").TextColor.ShouldBe(SaffronPalette.Dark.Warn);
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepWarnId);
        row.Announcement.ShouldBe("Step 1, architect, the agent says it failed");
    }

    /// <summary>Feature 0050, AC-7: what the step returned goes against its loop, and it gave no word for it.</summary>
    [Fact]
    public void A_step_against_the_workflow_without_a_word_keeps_saffrons_in_danger()
    {
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.Done, Word = new StepWord(string.Empty, StepWordMeaning.Danger) });
        View view = Bound(row);

        LabelOf(view, "Done").TextColor.ShouldBe(SaffronPalette.Dark.Danger);
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepCrossId);
        row.Announcement.ShouldBe("Step 1, architect, Done, its loop's condition isn't met");
    }

    /// <summary>"Failed" is Saffron's alone, and a step that runs again has no word yet.</summary>
    [Fact]
    public void A_word_is_drawn_for_a_step_that_completed_only()
    {
        StepWord word = new("Approved", StepWordMeaning.Met);
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.Done, Word = word });
        View view = Bound(row);

        row.Update(Plan with { Outcome = StepOutcome.Failed, Word = word }).ShouldBeTrue();
        (row.OutcomeText, row.OutcomeColourRole).ShouldBe(("Failed", "Color.Danger"));
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepCrossId);

        row.Update(Plan).ShouldBeTrue();
        row.OutcomeText.ShouldBeEmpty();

        row.Update(Plan with { Outcome = StepOutcome.Done, LoopEnd = LoopEndReason.Blocked, Word = new StepWord("Blocked", StepWordMeaning.Blocked) }).ShouldBeTrue();
        row.OutcomeText.ShouldBe("Blocked · loop stopped: blocked");
        LabelOf(view, "Blocked").TextColor.ShouldBe(SaffronPalette.Dark.Warn);
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepWarnId);
    }

    /// <summary>A declared value can have 64 characters: the line is one, and the step's names keep their room.</summary>
    [Fact]
    public void A_long_word_is_cut_in_a_narrow_thread()
    {
        StepHeaderRow row = new(Plan with { Outcome = StepOutcome.Done, Word = new StepWord(new string('W', 64), StepWordMeaning.Plain) });

        string outcome = row.TextAt(480)!.Find(Saffron.UI.Selecting.DividerTexts.Outcome)!.Text;

        (outcome.Length < 40, outcome[^1], row.TextAt(480)!.Find(Saffron.UI.Selecting.DividerTexts.More)!.Text).ShouldBe((true, '…', "architect"));
        row.TextAt(2_000)!.Find(Saffron.UI.Selecting.DividerTexts.Outcome)!.Text.Length.ShouldBe(64);
    }

    [Fact]
    public void A_failed_step_says_failed_in_danger_after_the_cross()
    {
        View view = Bound(new StepHeaderRow(Plan with { Outcome = StepOutcome.Failed }));

        Label said = LabelOf(view, "Failed");
        (IsShown(said), said.TextColor).ShouldBe((true, SaffronPalette.Dark.Danger));
        DesignId.GetId(All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown)).ShouldBe(TranscriptRowTemplate.StepCrossId);
        ((Microsoft.Maui.Controls.SolidColorBrush)All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown).Stroke!).Color.ShouldBe(SaffronPalette.Dark.Danger);
    }

    [Fact]
    public void A_step_with_no_outcome_that_is_not_running_shows_nothing_after_the_rule()
    {
        View view = Bound(new StepHeaderRow(Plan));

        All<Microsoft.Maui.Controls.Shapes.Path>(view).Where(IsShown).ShouldBeEmpty();
        All<Label>(view).Where(IsShown).Select(label => label.Text).ShouldBe(["STEP 1", "architect", "opus"]);
        BoxView rule = All<BoxView>(view).Single(IsShown);
        All<Border>(view).Where(IsShown).ShouldBeEmpty();
        // The rule runs to the row's end: no column spacing is left for an outcome that is not there.
        (DesignId.GetId(rule), Grid.GetColumnSpan(rule)).ShouldBe((TranscriptRowTemplate.StepRuleId, 2));
    }

    [Fact]
    public void A_running_step_says_working_in_warn_after_a_7px_dot_5_apart()
    {
        StepHeaderRow row = new(Plan) { IsRunning = true };
        View view = _harness.Ui.Run(() => Bound(row));

        Label working = LabelOf(view, "Working");
        Border dot = All<Border>(view).Single(box => DesignId.GetId(box) == TranscriptRowTemplate.StepWorkingDotId);
        (IsShown(working), working.FontSize, working.TextColor).ShouldBe((true, 12, SaffronPalette.Dark.Warn));
        (IsShown(dot), dot.WidthRequest, dot.HeightRequest, dot.StrokeThickness, dot.BackgroundColor).ShouldBe((true, 7, 7, 0, SaffronPalette.Dark.Warn));
        ((Microsoft.Maui.Controls.Shapes.RoundRectangle)dot.StrokeShape!).CornerRadius.ShouldBe(new CornerRadius(Metrics.FullyRounded));
        ((HorizontalStackLayout)working.Parent).Spacing.ShouldBe(5);
        All<Microsoft.Maui.Controls.Shapes.Path>(view).Where(IsShown).ShouldBeEmpty();
        SemanticProperties.GetDescription(view).ShouldBe("Step 1, architect, opus, Working");
    }

    [Fact]
    public void Only_the_newest_header_of_a_working_thread_is_running()
    {
        StepHeaderItem build = new(7, 2, "build", "developer", "sonnet");
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(new UserMessageItem(1, "Add a provider"), Plan, build));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Select(row => row.IsRunning).ToList()).ShouldBe([false, true]);
    }

    [Fact]
    public void A_header_appended_live_runs_and_the_one_before_stops()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(new UserMessageItem(1, "Add a provider"), Plan));

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = StepOutcome.HandedOff }), new ItemsAppended([new StepHeaderItem(7, 2, "build", "developer", "sonnet")]))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Select(row => row.IsRunning).ToList()).ShouldBe([false, true]);
    }

    [Theory]
    [InlineData(ThreadState.Stopped)]
    [InlineData(ThreadState.Failed)]
    [InlineData(ThreadState.NeedsYou)]
    public void A_step_with_no_outcome_in_a_thread_that_is_not_working_is_not_running(ThreadState state)
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(new UserMessageItem(1, "Add a provider"), Plan));

        _harness.Ui.Post(() => thread.Apply(Batch(new HeaderChanged(Working with { State = state }))));

        _harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Single().IsRunning).ShouldBeFalse();
    }

    [Fact]
    public async Task The_running_header_paged_in_from_older_items_runs()
    {
        ThreadItem[] items =
        [
            new UserMessageItem(1, "Add a provider"),
            Plan,
            .. Enumerable.Range(3, ThreadViewModel.PageSize).Select(seq => (ThreadItem)new UserMessageItem(seq, $"m{seq}")),
        ];
        _harness.World.Threads.AddThread(Working, items, Free);
        using ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Activate());
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);

        await _harness.Ui.RunAsync(() => thread.LoadOlderAsync());
        await _harness.Ui.Until(() => thread.Rows.Count == items.Length);

        _harness.Ui.Run(() => thread.Rows[1]).ShouldBeOfType<StepHeaderRow>().IsRunning.ShouldBeTrue();
    }

    [Fact]
    public void A_steps_end_is_announced_with_its_number_agent_and_outcome()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(new UserMessageItem(1, "Add a provider"), Plan));
        List<string> said = [];
        _harness.Ui.Post(() => thread.Announced += said.Add);

        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = StepOutcome.HandedOff }))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = StepOutcome.Failed }))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = StepOutcome.Failed }))));
        _harness.Ui.Post(() => thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = StepOutcome.Done }))));

        said.ShouldBe(["Step 1, architect, Handed off", "Step 1, architect, Failed", "Step 1, architect, Done"]);
    }

    [Theory]
    [InlineData(StepOutcome.HandedOff, "div:step-header-handed-off")]
    [InlineData(StepOutcome.Done, "div:step-header-done")]
    [InlineData(StepOutcome.Failed, "div:step-header-failed")]
    [InlineData(StepOutcome.None, "div:step-header-none")]
    public void The_rows_line_is_named_by_its_state_so_the_geometry_check_finds_each_one(StepOutcome outcome, string id)
    {
        // WorkflowRows draws one row per state, at its real height (DQ-150).
        View view = Bound(new StepHeaderRow(Plan with { Outcome = outcome }));

        DesignId.GetId(All<Grid>(view).Single()).ShouldBe(id);
    }

    [Fact]
    public void A_running_rows_line_is_named_working()
    {
        View view = Bound(new StepHeaderRow(Plan) { IsRunning = true });

        DesignId.GetId(All<Grid>(view).Single()).ShouldBe("div:step-header-working");
    }

    [Fact]
    public void The_parts_are_10_apart_in_the_rows_padding()
    {
        View view = Bound(new StepHeaderRow(Plan));

        Grid line = All<Grid>(view).Single();
        HorizontalStackLayout names = (HorizontalStackLayout)LabelOf(view, "architect").Parent;
        (((ContentView)view).Padding, line.ColumnSpacing, names.Spacing).ShouldBe((Metrics.Transcript.RowPadding, 10, 10));
    }

    [Theory]
    [InlineData(StepOutcome.HandedOff, "Handed off", TranscriptRowTemplate.StepCheckId, 11, 3, 5)]
    [InlineData(StepOutcome.Done, "Done", TranscriptRowTemplate.StepCheckId, 11, 3, 5)]
    [InlineData(StepOutcome.Failed, "Failed", TranscriptRowTemplate.StepCrossId, 12, 3, 6)]
    public void The_outcomes_icon_has_the_frames_size_stroke_and_gap(StepOutcome outcome, string words, string iconId, double size, double stroke, double gap)
    {
        View view = Bound(new StepHeaderRow(Plan with { Outcome = outcome }));

        Microsoft.Maui.Controls.Shapes.Path icon = All<Microsoft.Maui.Controls.Shapes.Path>(view).Single(IsShown);
        (DesignId.GetId(icon), Icon.GetSize(icon), Icon.GetStrokeWidth(icon), ((HorizontalStackLayout)LabelOf(view, words).Parent).Spacing)
            .ShouldBe((iconId, size, stroke, gap));
    }

    [Theory]
    [InlineData(StepOutcome.HandedOff, false, "Handed off")]
    [InlineData(StepOutcome.Done, false, "Done")]
    [InlineData(StepOutcome.None, true, "Working")]
    public void The_row_ends_at_the_transcript_columns_right_edge_after_its_outcome_changes_in_place(StepOutcome outcome, bool running, string words)
    {
        // The live check of 2026-12-07: the list measures a row once and arranges it again without measuring it when its
        // outcome changes in place, so the row lays its parts out afresh at the width it is given.
        const double RowWidth = 1136;
        StepHeaderRow row = new(Plan);
        View view = _harness.Ui.Run(() => Bound(row));
        LaidOut.Attach(view);
        Size measured = ((IView)view).Measure(RowWidth, double.PositiveInfinity);
        ((IView)view).Arrange(new Rect(0, 0, RowWidth, measured.Height));

        _harness.Ui.Post(() => row.Update(Plan with { Outcome = outcome }));
        _harness.Ui.Post(() => row.IsRunning = running);
        ((IView)view).Arrange(new Rect(0, 0, RowWidth, measured.Height));

        double column = RowWidth - Metrics.Transcript.PaddingHorizontal;
        Label said = LabelOf(view, words);
        LaidOut.RightIn(said, view).ShouldBe(column, 0.5);
        LaidOut.RightIn(All<BoxView>(view).Single(box => DesignId.GetId(box) == TranscriptRowTemplate.StepRuleId), view)
            .ShouldBeLessThan(column - said.Width);
    }

    [Fact]
    public void A_header_with_no_model_leaves_no_second_gap()
    {
        View view = Bound(new StepHeaderRow(Plan with { Model = string.Empty }));

        Label model = All<Label>(view).Single(label => label.Text.Length == 0 && label.Parent is HorizontalStackLayout { Spacing: 10 });
        // A stack lays out only its visible children, and puts its spacing only between them.
        (model.IsVisible, model.Parent).ShouldBe((false, LabelOf(view, "architect").Parent));
    }

    [Fact]
    public void The_header_is_a_heading_for_a_screen_reader()
    {
        View view = Bound(new StepHeaderRow(Plan));

        SemanticProperties.GetHeadingLevel(view).ShouldBe(SemanticHeadingLevel.Level2);
    }

    [Fact]
    public void The_drawn_row_follows_its_outcome_and_says_it_to_a_screen_reader()
    {
        StepHeaderRow row = new(Plan);
        View view = _harness.Ui.Run(() => Bound(row));
        string running = SemanticProperties.GetDescription(view);

        _harness.Ui.Post(() => row.Update(Plan with { Outcome = StepOutcome.HandedOff }));

        (running, SemanticProperties.GetDescription(view)).ShouldBe(("Step 1, architect, opus", "Step 1, architect, opus, Handed off"));
        IsShown(LabelOf(view, "Handed off")).ShouldBeTrue();
    }

    [Fact]
    public void The_event_log_shows_a_handoff_as_its_two_step_ids()
    {
        EventLogRowViewModel row = new(new EventLogRow(
            12, DateTimeOffset.UnixEpoch, "handoff", null, [new EventLogField("from", "plan"), new EventLogField("to", "build")]));

        _harness.Ui.Run(() => row.FieldsText).ShouldBe("plan → build");
    }

    [Fact]
    public void Another_kinds_from_and_to_fields_keep_their_names()
    {
        EventLogRowViewModel row = new(new EventLogRow(
            13, DateTimeOffset.UnixEpoch, "state_changed", null, [new EventLogField("from", "working"), new EventLogField("to", "done")]));

        _harness.Ui.Run(() => row.FieldsText).ShouldBe("from working · to done");
    }
}
