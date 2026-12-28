using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Tool rows (feature 0002, section 6.2): grouping, heights, status words, tails, names. AC-13's view-model part.</summary>
public sealed class ToolRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);

    /// <summary>DQ-31/39 (States): the 3 between lines, 1 above the tail, 17 a line (DELTA-2026-12-27-tool-rows: never a fraction), 4 under it.</summary>
    private const double OneTailLine = 3 + 1 + 17 + 4;
    private const double TwoTailLines = 3 + 1 + 17 + 17 + 4;

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ThreadDeltaBatch Reset(params ThreadItem[] items) => Batch(new ThreadReset(new ThreadSnapshot(
        new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
        items, items.Length == 0 ? 0 : items[0].Seq, HasOlder: false, Free)));

    private static ToolCallItem Call(long seq, string tool = "Read", ToolCallStatus status = ToolCallStatus.Succeeded, string target = "notes/todo.md", string? tail = null, ToolKind kind = ToolKind.File) =>
        new(seq, tool, kind, target, status, tail);

    private static AgentMessageItem Text(long seq) =>
        new(seq, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Reading the notes.")])], IsStreaming: false, WasInterrupted: false);

    private ThreadViewModel Create() => new(_harness.Services, Id);

    private static ToolCallRow[] ToolRows(ThreadViewModel thread) => [.. thread.Rows.Rows.OfType<ToolCallRow>()];

    [Fact]
    public void A_tool_call_is_one_tool_row_with_its_name_target_and_kind()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(new UserMessageItem(1, "Tidy my notes"), Text(2), Call(3, "Edit", target: "notes.md")));

        ToolCallRow row = thread.Rows[2].ShouldBeOfType<ToolCallRow>();
        row.Seq.ShouldBe(3);
        row.Tool.ShouldBe("Edit");
        row.Target.ShouldBe("notes.md");
        row.Kind.ShouldBe(ToolKind.File);
    }

    [Fact]
    public void Consecutive_calls_share_one_box_and_text_between_them_starts_a_new_one()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(Text(1), Call(2), Call(3), Call(4), Text(5), Call(6)));

        ToolRows(thread).Select(row => row.Position).ShouldBe([GroupPosition.First, GroupPosition.Middle, GroupPosition.Last, GroupPosition.Only]);
    }

    [Fact]
    public void A_row_is_twenty_a_line_plus_the_boxs_edge_at_the_top_of_the_first_and_the_bottom_of_the_last()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(Call(1), Call(2), Call(3), Text(4), Call(5)));

        // Border 1 + padding 10 at the box's top and bottom; 3 between rows; 16 to what is under the box (DELTA-2026-12-27-tool-rows).
        ToolRows(thread).Select(row => row.Height).ShouldBe([11 + 20 + 3, 20 + 3, 20 + 11 + 16, 11 + 20 + 11 + 16]);
        ToolRows(thread)[0].Height.ShouldBe(Metrics.ToolBox.Inset + Metrics.ToolBox.LineHeight + Metrics.ToolBox.Gap);
    }

    [Fact]
    public void Appending_a_call_after_the_last_row_turns_it_middle_and_measures_only_that_row_again()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Text(1), Call(2), Call(3)));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Apply(Batch(new ItemsAppended([Call(4)])));

        ToolRows(thread).Select(row => row.Position).ShouldBe([GroupPosition.First, GroupPosition.Middle, GroupPosition.Last]);
        invalidated.ShouldBe([2]);
    }

    [Fact]
    public void Appending_text_after_a_box_changes_no_tool_row()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Call(1), Call(2)));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Apply(Batch(new ItemsAppended([Text(3)])));

        ToolRows(thread).Select(row => row.Position).ShouldBe([GroupPosition.First, GroupPosition.Last]);
        invalidated.ShouldBeEmpty();
    }

    [Fact]
    public async Task Older_calls_paged_in_above_a_box_join_it()
    {
        ThreadHeader header = new(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
        _harness.World.Threads.AddThread(header, [Text(3), Call(4), Call(5), Call(6)], Free);
        ThreadViewModel thread = Create();
        thread.Apply(Batch(new ThreadReset(new ThreadSnapshot(header, [Call(5), Call(6)], 5, HasOlder: true, Free))));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        await thread.LoadOlderAsync();

        ToolRows(thread).Select(row => row.Position).ShouldBe([GroupPosition.First, GroupPosition.Middle, GroupPosition.Last]);
        invalidated.ShouldBe([2]);
    }

    [Theory]
    [InlineData(ToolCallStatus.Succeeded, "done", "Color.Ok")]
    [InlineData(ToolCallStatus.Running, "running", "Color.Warn")]
    [InlineData(ToolCallStatus.Failed, "failed", "Color.Danger")]
    [InlineData(ToolCallStatus.Denied, "denied", "Color.Warn")]
    [InlineData(ToolCallStatus.Interrupted, "interrupted", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.WaitingForYou, "waiting for you", "Color.Warn")]
    public void The_status_at_the_right_is_a_word_in_its_colour(ToolCallStatus status, string text, string role)
    {
        ToolCallRow row = new(Call(1, status: status), GroupPosition.Only);

        row.StatusText.ShouldBe(text);
        row.StatusColourRole.ShouldBe(role);
    }

    [Theory]
    [InlineData(ToolCallStatus.Running, ToolStatusMark.Working)]
    [InlineData(ToolCallStatus.WaitingForYou, ToolStatusMark.NeedsYou)]
    [InlineData(ToolCallStatus.Succeeded, ToolStatusMark.None)]
    [InlineData(ToolCallStatus.Refused, ToolStatusMark.None)]
    public void Running_and_waiting_rows_draw_their_mark_before_the_word(ToolCallStatus status, ToolStatusMark mark)
    {
        // States, "Tool rows": the working dot before running, the needs-you diamond before waiting for you.
        new ToolCallRow(Call(1, status: status), GroupPosition.Only).StatusMark.ShouldBe(mark);
    }

    [Theory]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AllowedOnce, "allowed once · done", "Color.Ok")]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AlwaysAllowed, "always allowed · done", "Color.Ok")]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AllowedForThread, "allowed for this thread · done", "Color.Ok")]
    [InlineData(ToolCallStatus.Failed, ToolCallDecision.AllowedOnce, "allowed once · failed", "Color.Danger")]
    [InlineData(ToolCallStatus.Interrupted, ToolCallDecision.AlwaysAllowed, "always allowed · interrupted", "Color.TextSecondary")]
    [InlineData(ToolCallStatus.Running, ToolCallDecision.AllowedOnce, "allowed once · running", "Color.Warn")]
    [InlineData(ToolCallStatus.Denied, ToolCallDecision.DeniedByYou, "denied by you", "Color.Warn")]
    [InlineData(ToolCallStatus.Refused, ToolCallDecision.None, "refused", "Color.Warn")]
    public void The_status_word_says_who_decided(ToolCallStatus status, ToolCallDecision decision, string text, string role)
    {
        ToolCallRow row = new(Call(1, "Bash", status, "npm test", kind: ToolKind.Command) with { Decision = decision }, GroupPosition.Only);

        row.StatusText.ShouldBe(text);
        row.StatusColourRole.ShouldBe(role);
        row.AccessibleName.ShouldBe($"Bash npm test, {text}");
    }

    [Fact]
    public void A_refused_file_call_shows_why_as_its_tail()
    {
        ToolCallRow row = new(Call(1, "Edit", ToolCallStatus.Refused, ".git/config", "The repository's git folder is out of an agent's reach in Saffron."), GroupPosition.Only);

        row.TailLines.ShouldBe(["The repository's git folder is out of an agent's reach in Saffron."]);
    }

    [Fact]
    public void An_answer_that_arrives_later_changes_the_rows_word()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Call(1, "Bash", ToolCallStatus.WaitingForYou, "ls", kind: ToolKind.Command)));

        thread.Apply(Batch(new ItemReplaced(Call(1, "Bash", ToolCallStatus.Running, "ls", kind: ToolKind.Command) with { Decision = ToolCallDecision.AllowedOnce })));

        ((ToolCallRow)thread.Rows[0]).StatusText.ShouldBe("allowed once · running");
    }

    [Theory]
    [InlineData(ToolKind.File, "Color.Ok")]
    [InlineData(ToolKind.Command, "Color.Warn")]
    [InlineData(ToolKind.Connection, "Color.Ok")]
    [InlineData(ToolKind.Other, "Color.TextSecondary")]
    public void The_names_colour_comes_from_the_kind_never_the_name(ToolKind kind, string role)
    {
        new ToolCallRow(Call(1, "Bash", kind: kind), GroupPosition.Only).NameColourRole.ShouldBe(role);
    }

    [Theory]
    [InlineData(ToolCallStatus.Failed)]
    [InlineData(ToolCallStatus.Denied)]
    public void A_failed_or_denied_row_shows_its_tail_as_one_more_line(ToolCallStatus status)
    {
        ToolCallRow row = new(Call(1, status: status, tail: "Path is outside the thread's folder.\nNothing was read."), GroupPosition.Only);

        row.HasTail.ShouldBeTrue();
        row.TailText.ShouldBe("Path is outside the thread's folder. Nothing was read.");
        row.Height.ShouldBe(11 + 20 + OneTailLine + 11 + 16);
    }

    [Theory]
    [InlineData(ToolCallStatus.Succeeded)]
    [InlineData(ToolCallStatus.Running)]
    [InlineData(ToolCallStatus.Interrupted)]
    public void Only_failed_and_denied_rows_show_a_tail(ToolCallStatus status)
    {
        ToolCallRow row = new(Call(1, status: status, tail: "something"), GroupPosition.Only);

        row.HasTail.ShouldBeFalse();
        row.Height.ShouldBe(11 + 20 + 11 + 16);
    }

    [Fact]
    public void A_replaced_call_updates_its_row_in_place()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Call(1, status: ToolCallStatus.Running), Call(2, status: ToolCallStatus.Running)));
        ToolCallRow first = (ToolCallRow)thread.Rows[0];
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;
        int removed = 0;
        thread.Rows.Removed += (_, _) => removed++;

        thread.Apply(Batch(new ItemReplaced(Call(1, status: ToolCallStatus.Succeeded))));

        thread.Rows[0].ShouldBeSameAs(first);
        first.Status.ShouldBe(ToolCallStatus.Succeeded);
        first.StatusText.ShouldBe("done");
        removed.ShouldBe(0);
        invalidated.ShouldBeEmpty();
    }

    [Fact]
    public void A_call_that_is_denied_gains_its_tail_and_is_measured_again()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Call(1), Call(2, "Edit", ToolCallStatus.Running, "../x")));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Apply(Batch(new ItemReplaced(Call(2, "Edit", ToolCallStatus.Denied, "../x", "Path is outside the thread's folder."))));

        ToolCallRow row = (ToolCallRow)thread.Rows[1];
        row.Status.ShouldBe(ToolCallStatus.Denied);
        row.StatusText.ShouldBe("denied");
        row.TailText.ShouldBe("Path is outside the thread's folder.");
        row.Position.ShouldBe(GroupPosition.Last);
        invalidated.ShouldBe([1]);
    }

    [Theory]
    [InlineData(ToolCallStatus.Denied, "Edit notes.md, denied")]
    [InlineData(ToolCallStatus.Running, "Edit notes.md, running")]
    [InlineData(ToolCallStatus.Failed, "Edit notes.md, failed")]
    [InlineData(ToolCallStatus.Interrupted, "Edit notes.md, interrupted")]
    [InlineData(ToolCallStatus.Succeeded, "Edit notes.md, done")]
    [InlineData(ToolCallStatus.WaitingForYou, "Edit notes.md, waiting for you")]
    public void A_rows_accessible_name_is_the_tool_the_target_and_the_status(ToolCallStatus status, string name)
    {
        new ToolCallRow(Call(1, "Edit", status, "notes.md"), GroupPosition.Only).AccessibleName.ShouldBe(name);
    }

    [Fact]
    public void A_retry_message_is_a_retried_divider_not_a_bubble()
    {
        ThreadViewModel thread = Create();
        DateTimeOffset at = new(2026, 12, 1, 14, 32, 0, TimeSpan.Zero);

        thread.Apply(Reset(new UserMessageItem(1, "Tidy my notes"), new UserMessageItem(2, "Skip the archive folder", IsRetry: true, at)));

        thread.Rows[0].ShouldBeOfType<UserMessageRow>();
        RetriedRow retried = thread.Rows[1].ShouldBeOfType<RetriedRow>();
        retried.Label.ShouldBe("Retried");
        retried.Note.ShouldBe("Skip the archive folder");
        retried.HasNote.ShouldBeTrue();
        retried.Time.ShouldBe(TimeZoneInfo.ConvertTime(at, _harness.Time.LocalTimeZone).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        retried.AccessibleName.ShouldBe($"Retried at {retried.Time}: Skip the archive folder");
    }

    [Fact]
    public void A_retry_with_no_note_is_the_divider_alone()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Reset(new UserMessageItem(2, string.Empty, IsRetry: true)));

        RetriedRow retried = thread.Rows[0].ShouldBeOfType<RetriedRow>();
        retried.HasNote.ShouldBeFalse();
        retried.Time.ShouldBe(string.Empty);
        retried.AccessibleName.ShouldBe("Retried");
    }

    [Theory]
    [InlineData(ToolCallStatus.Succeeded)]
    [InlineData(ToolCallStatus.Failed)]
    [InlineData(ToolCallStatus.Denied)]
    [InlineData(ToolCallStatus.Interrupted)]
    public void A_command_row_shows_the_last_two_lines_of_its_output_for_every_outcome(ToolCallStatus status)
    {
        ToolCallRow row = new(Call(1, "Bash", status, "npm test", "added 12 packages\n\n  found 0 vulnerabilities  \n", ToolKind.Command), GroupPosition.Only);

        row.HasTail.ShouldBeTrue();
        row.TailLines.ShouldBe(["added 12 packages", "found 0 vulnerabilities"]);
        row.Lines.ShouldBe(3);
        row.Height.ShouldBe(11 + 20 + TwoTailLines + 11 + 16);
    }

    [Fact]
    public void A_command_tail_of_more_lines_keeps_only_the_last_two()
    {
        ToolCallRow row = new(Call(1, "Bash", ToolCallStatus.Succeeded, "ls", "a\nb\nc", ToolKind.Command), GroupPosition.Only);

        row.TailLines.ShouldBe(["b", "c"]);
    }

    [Fact]
    public void A_command_with_one_line_of_output_has_one_tail_line()
    {
        ToolCallRow row = new(Call(1, "Bash", ToolCallStatus.Denied, "rm -rf build", "Denied by you", ToolKind.Command), GroupPosition.Only);

        row.TailLines.ShouldBe(["Denied by you"]);
        row.Height.ShouldBe(11 + 20 + OneTailLine + 11 + 16);
    }

    [Theory]
    [InlineData(ToolCallStatus.Running)]
    [InlineData(ToolCallStatus.WaitingForYou)]
    public void A_command_that_has_not_run_yet_draws_no_tail(ToolCallStatus status)
    {
        ToolCallRow row = new(Call(1, "Bash", status, "npm test", "stale", ToolKind.Command), GroupPosition.Only);

        row.HasTail.ShouldBeFalse();
        row.Lines.ShouldBe(1);
    }

    [Fact]
    public void A_file_row_keeps_its_one_joined_tail_line()
    {
        ToolCallRow row = new(Call(1, status: ToolCallStatus.Failed, tail: "first\nsecond"), GroupPosition.Only);

        row.TailLines.ShouldBe(["first second"]);
        row.Lines.ShouldBe(2);
    }

    [Fact]
    public void A_waiting_command_that_is_allowed_and_succeeds_gains_its_tail_and_is_measured_again()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Call(1, "Bash", ToolCallStatus.WaitingForYou, "date", kind: ToolKind.Command)));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Apply(Batch(new ItemReplaced(Call(1, "Bash", ToolCallStatus.Succeeded, "date", "Tue Dec  1 09:00:00 AEDT 2026", ToolKind.Command))));

        ((ToolCallRow)thread.Rows[0]).TailLines.ShouldBe(["Tue Dec  1 09:00:00 AEDT 2026"]);
        invalidated.ShouldBe([0]);
    }
}
