using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0008, section 6: the returned block and the asked-again line (PLACEHOLDERS, DQ-86).</summary>
public sealed class ReturnedRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);
    private static readonly ThreadHeader Done = new(Id, "Change", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);

    private static readonly ReturnedItem Returned = new(
        9,
        [
            new ReturnedField("summary", ReturnedValueKind.Text, ["Both findings fixed."]),
            new ReturnedField("tests", ReturnedValueKind.Status, ["passed"]),
            new ReturnedField("files_changed", ReturnedValueKind.Paths, ["src/a.cs", "b.md"], PathLines: 2),
            new ReturnedField("score", ReturnedValueKind.Value, ["3.5"]),
        ]);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private ThreadViewModel Shown(params ThreadItem[] items)
    {
        _harness.World.Threads.AddThread(Done, items, Free);
        ThreadViewModel thread = new(_harness.Services, Id);
        thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(Done, items, items[0].Seq, HasOlder: false, Free))]));
        return thread;
    }

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static IEnumerable<Label> Labels(View view) => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<Label>();

    [Fact]
    public void A_miss_is_one_divider_with_its_time_and_the_returned_block_follows_the_agents_message()
    {
        DateTimeOffset at = new(2026, 12, 7, 14, 41, 0, TimeSpan.Zero);
        ThreadViewModel thread = Shown(
            new UserMessageItem(1, "Change it"),
            new AgentMessageItem(4, [], IsStreaming: false, WasInterrupted: false, "sonnet"),
            new AskedAgainItem(6, at),
            new AgentMessageItem(8, [], IsStreaming: false, WasInterrupted: false, "sonnet"),
            Returned);

        thread.Rows.Rows.Select(row => row.GetType().Name).ShouldBe(
            ["UserMessageRow", "ModelLineRow", "AskedAgainRow", "ModelLineRow", "ReturnedRow"]);
        AskedAgainRow asked = thread.Rows.Rows.OfType<AskedAgainRow>().Single();
        asked.Text.ShouldBe("Asked again: the reply didn't match the declared fields.");
        asked.Time.ShouldBe(RunSentences.ClockTime(at, _harness.Services.Time.LocalTimeZone));
    }

    [Fact]
    public void The_asked_again_divider_draws_its_icon_sentence_rule_and_time()
    {
        View view = Bound(new AskedAgainRow(6, "14:41"));

        Labels(view).Select(label => label.Text).ShouldBe(["Asked again: the reply didn't match the declared fields.", "14:41"]);
        SemanticProperties.GetDescription(view).ShouldBe("Asked again: the reply didn't match the declared fields. 14:41");
    }

    [Fact]
    public void The_header_row_names_the_block_counts_its_fields_and_offers_json()
    {
        ReturnedRow row = new(Returned);

        (row.Title, row.CountText, row.JsonLabel).ShouldBe(("Returned", "4 fields", "{ } JSON"));
        new ReturnedRow(new ReturnedItem(2, [new ReturnedField("summary", ReturnedValueKind.Text, ["Hi"])])).CountText.ShouldBe("1 field");
    }

    [Fact]
    public void The_block_lists_each_field_in_order_and_is_read_as_one()
    {
        ReturnedRow row = new(Returned);
        View view = Bound(row);

        Labels(view).Where(label => label.IsVisible).Select(label => label.Text).ShouldBe(
            ["RETURNED", "4 fields", "{ } JSON", "summary", "Both findings fixed.", "tests", "passed", "files_changed", "src/a.cs", "b.md", "score", "3.5"]);
        SemanticProperties.GetDescription(view).ShouldBe("Returned, 4 fields. summary: Both findings fixed. tests: passed. files_changed: src/a.cs, b.md. score: 3.5.");
    }

    [Fact]
    public void A_rebound_block_shows_only_the_new_fields()
    {
        View view = Bound(new ReturnedRow(Returned));

        view.BindingContext = new ReturnedRow(new ReturnedItem(12, [new ReturnedField("summary", ReturnedValueKind.Text, ["Hello"])]));

        Labels(view).Where(label => label.IsVisible).Select(label => label.Text).ShouldBe(["RETURNED", "1 field", "{ } JSON", "summary", "Hello"]);
    }

    [Fact]
    public void An_empty_list_says_none_and_a_field_not_returned_says_so()
    {
        // DQ-86: both in secondary ink.
        ReturnedRow row = new(new ReturnedItem(
            3,
            [
                new ReturnedField("follow_ups", ReturnedValueKind.List, []),
                new ReturnedField("notes", ReturnedValueKind.Text, [], IsReturned: false),
            ]));

        row.Fields.Select(field => field.Placeholder).ShouldBe(["None", "Not returned"]);
        Labels(Bound(row)).Where(label => label.IsVisible).Select(label => label.Text).ShouldContain("Not returned");
        row.AccessibleName.ShouldBe("Returned, 2 fields. follow_ups: None. notes: Not returned.");
    }

    [Fact]
    public void A_run_steps_output_kept_to_its_last_lines_says_so_in_the_secondary_ink_above_them()
    {
        // Review of c90393f, M2: the count is a note, never drawn as a line of the output.
        ReturnedRow row = new(new ReturnedItem(3, [new ReturnedField("output", ReturnedValueKind.Text, ["49", "50"], Note: "And 48 earlier lines.")]));

        Label[] shown = [.. Labels(Bound(row)).Where(label => label.IsVisible).SkipWhile(label => label.Text != "output").Skip(1)];

        shown.Select(label => label.Text).ShouldBe(["And 48 earlier lines.", "49", "50"]);
        row.Fields[0].AccessibleName.ShouldBe("output: And 48 earlier lines., 49, 50");
    }

    [Fact]
    public void A_literal_value_with_no_note_draws_only_its_line()
    {
        // Review round 2, Minor 7: a returned block's value field is drawn as before the note was drawn for values.
        ReturnedRow row = new(new ReturnedItem(3, [new ReturnedField("exit_code", ReturnedValueKind.Value, ["0"])]));

        Label[] shown = [.. Labels(Bound(row)).Where(label => label.IsVisible).SkipWhile(label => label.Text != "exit_code").Skip(1)];

        shown.Select(label => label.Text).ShouldBe(["0"]);
    }

    [Fact]
    public void A_literal_values_note_is_drawn_in_the_secondary_ink_above_it()
    {
        // Feature 0034, AC-7: the acceptance card says where each command came from as its field's note.
        ReturnedRow row = new(new ReturnedItem(3, [new ReturnedField("test", ReturnedValueKind.Value, ["npm test"], Note: "Named by an agent.")]));

        Label[] shown = [.. Labels(Bound(row)).Where(label => label.IsVisible).SkipWhile(label => label.Text != "test").Skip(1)];

        shown.Select(label => label.Text).ShouldBe(["Named by an agent.", "npm test"]);
    }

    [Theory]
    [InlineData(ReturnedMeaning.Ok, StatusMarkKind.Done, "Color.Ok")]
    [InlineData(ReturnedMeaning.Danger, StatusMarkKind.Stopped, "Color.Danger")]
    [InlineData(ReturnedMeaning.NeedsYou, StatusMarkKind.NeedsYou, "Color.Warn")]
    [InlineData(ReturnedMeaning.Plain, StatusMarkKind.None, "Color.TextPrimary")]
    public void A_one_of_value_takes_its_meanings_mark_and_colour(ReturnedMeaning meaning, StatusMarkKind mark, string role)
    {
        ReturnedFieldRow field = new(new ReturnedField("status", ReturnedValueKind.Status, ["changes_requested"], meaning), FileViewReason.ToRead);

        (field.Mark, field.ColourRole).ShouldBe((mark, role));
    }

    [Fact]
    public void Json_swaps_the_rows_for_the_raw_reply_and_back()
    {
        ReturnedRow row = new(Returned with { Json = "{\n  \"summary\": \"Both findings fixed.\"\n}" });
        View view = Bound(row);

        row.ToggleJsonCommand.Execute(null);

        row.ShowsJson.ShouldBeTrue();
        Labels(view).Where(label => label.IsVisible && IsShown(label)).Select(label => label.Text).ShouldBe(
            ["RETURNED", "4 fields", "{ } JSON", "{\n  \"summary\": \"Both findings fixed.\"\n}"]);
        row.ToggleJsonCommand.Execute(null);
        row.ShowsJson.ShouldBeFalse();
        Labels(view).Where(label => label.IsVisible && IsShown(label)).Select(label => label.Text).ShouldContain("Both findings fixed.");
    }

    [Fact]
    public void The_json_toggle_on_has_the_open_look_an_accent_border_and_title_ink()
    {
        ReturnedRow row = new(Returned);
        ContentView host = new() { Content = Bound(row) };
        Themes.Apply(host.Resources, SaffronPalette.Dark);
        ContentButton toggle = Toggle(host);

        row.ToggleJsonCommand.Execute(null);

        Look(toggle).ShouldBe((SaffronPalette.Dark.Accent, SaffronPalette.Dark.TitleInk));
        row.ToggleJsonCommand.Execute(null);
        Look(toggle).ShouldBe((SaffronPalette.Dark.BorderColor, SaffronPalette.Dark.TextSecondary));
    }

    [Fact]
    public void The_json_toggle_says_whether_it_is_pressed()
    {
        ReturnedRow row = new(Returned);
        string off = row.ToggleName;

        row.ToggleJsonCommand.Execute(null);

        (off, row.ToggleName).ShouldBe(("Returned JSON", "Returned JSON, selected"));
    }

    [Fact]
    public void The_json_is_padded_10_by_14_with_12_at_the_foot_and_breaks_anywhere_it_must()
    {
        ReturnedRow row = new(Returned with { Json = "{\n  \"summary\": \"Both findings fixed.\"\n}" });
        View view = Bound(row);
        row.ToggleJsonCommand.Execute(null);

        SelectableLabel json = ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<SelectableLabel>().Single(label => label.Text.StartsWith('{'));

        (((ContentView)json.Parent).Padding, json.LineBreakMode).ShouldBe((new Thickness(14, 10, 14, 12), LineBreakMode.CharacterWrap));
    }

    private static ContentButton Toggle(View view) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Single(button => DesignId.GetId(button) == TranscriptRowTemplate.JsonToggleId);

    private static (Microsoft.Maui.Graphics.Color Border, Microsoft.Maui.Graphics.Color Ink) Look(ContentButton toggle)
    {
        Border face = (Border)toggle.Content;
        return (((SolidColorBrush)face.Stroke!).Color, ((Label)face.Content!).TextColor);
    }

    [Fact]
    public void Turning_json_on_has_the_thread_measure_the_block_again()
    {
        ThreadViewModel thread = Shown(new UserMessageItem(1, "Change it"), Returned);
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Rows.Rows.OfType<ReturnedRow>().Single().ToggleJsonCommand.Execute(null);

        invalidated.ShouldBe([1]);
    }

    [Fact]
    public void A_second_miss_says_the_agent_was_asked_twice()
    {
        string body = RunSentences.ForFailureCard(new FailureCard(RunErrorKind.OutputInvalid, CanRetry: true, null, ToolCallsFinished: 3), _harness.Services.Providers.Words, TimeZoneInfo.Utc);

        body.ShouldBe("The agent didn't return the fields it declares. It was asked twice.");
    }

    [Fact]
    public void A_first_miss_with_no_session_does_not_say_it_was_asked_twice()
    {
        // Review 0001, 3b n6 (DQ-132).
        FailureCard card = new(RunErrorKind.OutputInvalid, CanRetry: true, null, ToolCallsFinished: 0, AskedAgain: false);

        RunSentences.ForFailureCard(card, _harness.Services.Providers.Words, TimeZoneInfo.Utc).ShouldBe("The agent didn't return the fields it declares.");
    }

    [Theory]
    [InlineData(true, "Saffron couldn't read this thread's copy of its workflow before, but it can now. Retry carries on from here.")]
    [InlineData(false, "Saffron can't read this thread's copy of its workflow. Start a new thread to run the workflow.")]
    public void A_workflow_copy_that_reads_again_says_so_beside_Retry(bool canRetry, string body)
    {
        // Issue #76: an earlier build left the card.
        FailureCard card = new(RunErrorKind.WorkflowCopyUnreadable, canRetry, null, ToolCallsFinished: 1);

        RunSentences.ForFailureCard(card, _harness.Services.Providers.Words, TimeZoneInfo.Utc).ShouldBe(body);
    }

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
}
