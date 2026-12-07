using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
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
        thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(Working, items, items[0].Seq, HasOlder: false, Free))));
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
    public void A_steps_header_is_drawn_before_its_message_with_its_number_agent_and_model()
    {
        ThreadViewModel thread = Shown(
            new UserMessageItem(1, "Add a provider"),
            Plan,
            new AgentMessageItem(4, [], IsStreaming: false, WasInterrupted: false, "opus"));

        thread.Rows.Rows.Select(row => row.GetType().Name).ShouldBe(["UserMessageRow", "StepHeaderRow", "ModelLineRow"]);
        StepHeaderRow header = thread.Rows.Rows.OfType<StepHeaderRow>().Single();
        (header.StepText, header.Agent, header.Model, header.OutcomeText).ShouldBe(("Step 1", "architect", "opus", string.Empty));
    }

    [Fact]
    public void A_header_appended_live_changes_its_outcome_in_place()
    {
        ThreadViewModel thread = Shown(new UserMessageItem(1, "Add a provider"));
        thread.Apply(Batch(new ItemsAppended([Plan])));
        StepHeaderRow header = thread.Rows.Rows.OfType<StepHeaderRow>().Single();
        List<string> seen = [];

        foreach (StepOutcome outcome in new[] { StepOutcome.HandedOff, StepOutcome.None, StepOutcome.Failed, StepOutcome.Done })
        {
            thread.Apply(Batch(new ItemReplaced(Plan with { Outcome = outcome })));
            seen.Add(thread.Rows.Rows.OfType<StepHeaderRow>().Single() == header ? header.OutcomeText : "replaced");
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
        thread.Activate();
        await _harness.Ui.Until(() => thread.Rows.Count == ThreadViewModel.PageSize);

        await thread.LoadOlderAsync();
        await _harness.Ui.Until(() => thread.Rows.Count == items.Length);

        thread.Rows[1].ShouldBeOfType<StepHeaderRow>().OutcomeText.ShouldBe("Handed off");
    }

    [Fact]
    public void The_row_draws_step_n_in_capitals_the_agent_the_model_and_a_rule()
    {
        View view = Bound(new StepHeaderRow(Plan));

        All<Label>(view).Where(IsShown).Select(label => label.Text).ShouldBe(["STEP 1", "architect", "opus"]);
        BoxView rule = All<BoxView>(view).Single();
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
    public void A_running_step_shows_no_outcome()
    {
        View view = Bound(new StepHeaderRow(Plan));

        All<Microsoft.Maui.Controls.Shapes.Path>(view).Where(IsShown).ShouldBeEmpty();
        All<Label>(view).Where(IsShown).Select(label => label.Text).ShouldNotContain(string.Empty);
    }

    [Fact]
    public void The_drawn_row_follows_its_outcome_and_says_it_to_a_screen_reader()
    {
        StepHeaderRow row = new(Plan);
        View view = Bound(row);
        string running = SemanticProperties.GetDescription(view);

        row.Update(Plan with { Outcome = StepOutcome.HandedOff });

        (running, SemanticProperties.GetDescription(view)).ShouldBe(("Step 1, architect, opus", "Step 1, architect, opus, Handed off"));
        IsShown(LabelOf(view, "Handed off")).ShouldBeTrue();
    }

    [Fact]
    public void The_event_log_shows_a_handoff_as_its_two_step_ids()
    {
        EventLogRowViewModel row = new(new EventLogRow(
            12, DateTimeOffset.UnixEpoch, "handoff", null, [new EventLogField("from", "plan"), new EventLogField("to", "build")]));

        row.FieldsText.ShouldBe("plan → build");
    }

    [Fact]
    public void Another_kinds_from_and_to_fields_keep_their_names()
    {
        EventLogRowViewModel row = new(new EventLogRow(
            13, DateTimeOffset.UnixEpoch, "state_changed", null, [new EventLogField("from", "working"), new EventLogField("to", "done")]));

        row.FieldsText.ShouldBe("from working · to done");
    }
}
