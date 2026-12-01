using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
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
}
