using Saffron.Contracts.Threads;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0022, AC-1 to AC-4 and AC-6: a running command's live lines, and a command row that opens to show its output.
/// The view model's part; <see cref="ToolRowViewTests"/> holds the view's.
/// </summary>
public sealed class CommandOutputRowTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ThreadDeltaBatch Reset(params ThreadItem[] items) => Batch(new ThreadReset(new ThreadSnapshot(
        new ThreadHeader(Id, "Notes", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
        items, items.Length == 0 ? 0 : items[0].Seq, HasOlder: false, Free)));

    private static ToolCallItem Command(long seq, ToolCallStatus status, string? tail = null) =>
        new(seq, "run", ToolKind.Command, "dotnet test", status, tail);

    private static ToolCallItem File(long seq) => new(seq, "Read", ToolKind.File, "notes.md", ToolCallStatus.Succeeded, null);

    private ThreadViewModel Create() => new(_harness.Services, Id);

    private static ToolCallRow Only(ThreadViewModel thread) => thread.Rows.Rows.OfType<ToolCallRow>().Single();

    private static string[] Shown(ToolCallRow row) => [.. row.OutputRows.Rows.Select(line => line.Text)];

    private static double OutputBlock(int lines) =>
        3 + 4 + 6 + Math.Min(Metrics.ToolBox.OutputMaxHeight, (2 * (1 + 8)) + (lines * Metrics.ToolBox.TailLineHeight));

    [Fact]
    public void A_running_command_shows_the_last_two_lines_that_arrived()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Running)));

        thread.Apply(Batch(new ToolOutputChanged(1, "one\ntwo\n\nthree\n", "two\nthree")));

        Only(thread).TailLines.ShouldBe(["two", "three"]);
    }

    [Fact]
    public void A_running_commands_row_is_measured_again_when_its_live_lines_change_its_height()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Running)));
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        thread.Apply(Batch(new ToolOutputChanged(1, "one\n", "one")));

        invalidated.ShouldBe([0]);
    }

    [Fact]
    public void A_command_waiting_for_you_shows_nothing_new()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.WaitingForYou)));

        thread.Apply(Batch(new ToolOutputChanged(1, "one\n", "one")));

        Only(thread).TailLines.ShouldBeEmpty();
    }

    [Fact]
    public void A_finished_command_shows_its_own_tail_and_not_the_live_lines()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Running)));
        thread.Apply(Batch(new ToolOutputChanged(1, "live\n", "live")));

        thread.Apply(Batch(new ItemReplaced(Command(1, ToolCallStatus.Succeeded, "kept"))));

        Only(thread).TailLines.ShouldBe(["kept"]);
    }

    [Fact]
    public void A_file_call_does_not_open()
    {
        ToolCallRow row = new(File(1), GroupPosition.Only);

        row.ToggleCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public async Task Opening_a_finished_command_shows_its_kept_output()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["first", "last"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "last")));
        ToolCallRow row = Only(thread);

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 2);

        Shown(row).ShouldBe(["first", "last"]);
    }

    [Fact]
    public async Task Output_kept_cut_at_4_MiB_ends_with_the_line_that_says_so()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["first"], Truncated: true);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Failed, "first")));
        ToolCallRow row = Only(thread);

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.HasFoot);

        (row.OutputRows.Count, row.HasFoot).ShouldBe((1, true));
    }

    [Fact]
    public async Task An_opened_row_is_as_high_as_its_line_and_the_output_under_it()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a", "b", "c"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "c")));
        ToolCallRow row = Only(thread);
        double tail = row.TailHeight;
        double closed = row.Height;

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 3);

        // DQ-462: its last line is given once.
        (row.TailLines.Count, row.Height).ShouldBe((0, closed - tail + OutputBlock(3)));
    }

    /// <summary>DQ-462: the lines under a call go while it is open, and only where what is open has them.</summary>
    [Theory]
    [InlineData("a\nb", false, "a\nb", 0)]
    [InlineData("a\n  b  \n\n", false, "a\nb", 0)]
    [InlineData("a\nb", true, "y\nz", 2)]
    [InlineData("a\nb", false, "It was stopped.", 1)]
    [InlineData(null, false, "a", 1)]
    public void An_open_command_gives_its_last_lines_once(string? kept, bool cut, string tail, int left)
    {
        ToolOutput? output = kept is null ? null : new ToolOutput(kept.Split('\n'), cut);
        ToolCallRow row = new(Command(1, ToolCallStatus.Failed, tail), GroupPosition.Only, (_, show) => show(ToolCallRow.Kept(output)));
        int before = row.TailLines.Count;

        row.ToggleCommand.Execute(null);
        row.TailLines.Count.ShouldBe(left);
        (row.HasTail, row.TailHeight > 0).ShouldBe((left > 0, left > 0));

        row.ToggleCommand.Execute(null);
        row.TailLines.Count.ShouldBe(before);
    }

    [Fact]
    public async Task Opening_a_row_has_the_thread_measure_it_again()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "a")));
        ToolCallRow row = Only(thread);
        List<int> invalidated = [];
        thread.Rows.Invalidated += invalidated.Add;

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 1);

        invalidated.ShouldContain(0);
    }

    [Fact]
    public void The_opened_output_is_at_most_320_high()
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);
        double closed = row.Height;
        row.ToggleCommand.Execute(null);

        row.ShowLive(string.Join('\n', Enumerable.Range(1, 500)), "499\n500");

        row.Height.ShouldBe(closed + Metrics.ToolBox.OutputMarginTop + Metrics.ToolBox.OutputMarginBottom + Metrics.ToolBox.Gap + Metrics.ToolBox.OutputMaxHeight);
    }

    [Fact]
    public void An_open_running_command_shows_its_live_lines_as_they_arrive()
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);
        row.ToggleCommand.Execute(null);

        row.ShowLive("one\n", "one");
        row.ShowLive("one\ntwo\n", "one\ntwo");

        Shown(row).ShouldBe(["one", "two"]);
    }

    [Fact]
    public void An_open_command_with_nothing_yet_says_so()
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);

        row.ToggleCommand.Execute(null);

        row.OutputRows.Rows.ShouldBe([new OutputLine("No output yet.", IsNote: true)]);
    }

    [Fact]
    public async Task Pressing_an_open_row_again_closes_it_and_it_is_as_high_as_before()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "a")));
        ToolCallRow row = Only(thread);
        double closed = row.Height;
        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 1);

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });

        (row.IsOpen, row.Height).ShouldBe((false, closed));
    }

    [Fact]
    public void An_open_rows_name_says_its_output_is_shown()
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);

        row.ToggleCommand.Execute(null);

        row.AccessibleName.ShouldBe("run dotnet test, running, output shown");
    }

    [Fact]
    public async Task An_open_running_command_that_ends_shows_its_kept_output()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["kept 1", "kept 2"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Running)));
        ToolCallRow row = Only(thread);
        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        thread.Apply(Batch(new ToolOutputChanged(1, "live\n", "live")));

        thread.Apply(Batch(new ItemReplaced(Command(1, ToolCallStatus.Succeeded, "kept 2"))));
        await _harness.Ui.Until(() => row.OutputRows.Count == 2);

        Shown(row).ShouldBe(["kept 1", "kept 2"]);
    }

    [Fact]
    public async Task A_command_whose_output_was_not_kept_says_so()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "a")));
        ToolCallRow row = Only(thread);

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 1 && row.OutputRows[0].Text != "Reading the output.");

        row.OutputRows.Rows.ShouldBe([new OutputLine("No output kept.", IsNote: true)]);
    }

    [Fact]
    public async Task The_kept_output_is_read_once_however_often_the_row_opens()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Succeeded, "a")));
        ToolCallRow row = Only(thread);
        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => row.OutputRows.Count == 1 && row.OutputRows[0].Text == "a");

        _harness.Ui.Run(() => { row.ToggleCommand.Execute(null); row.ToggleCommand.Execute(null); return 0; });

        _harness.World.Threads.ToolOutputReads.ShouldBe([1]);
    }

    [Theory]
    [InlineData(ToolCallStatus.Running, ToolCallDecision.None)]
    [InlineData(ToolCallStatus.WaitingForYou, ToolCallDecision.None)]
    [InlineData(ToolCallStatus.Succeeded, ToolCallDecision.AllowedOnce)]
    [InlineData(ToolCallStatus.Denied, ToolCallDecision.DeniedByYou)]
    public void The_status_column_is_as_wide_as_its_mark_and_every_character_of_its_word(ToolCallStatus status, ToolCallDecision decision)
    {
        ToolCallRow row = new(new ToolCallItem(1, "run", ToolKind.Command, "x", status, null, decision), GroupPosition.Only);
        double mark = row.StatusMark switch
        {
            ToolStatusMark.Working => Metrics.ToolBox.WorkingDot + Metrics.ToolBox.StatusMarkGap,
            ToolStatusMark.NeedsYou => Metrics.ToolBox.WaitingDiamond + Metrics.ToolBox.StatusMarkGap,
            _ => 0,
        };

        row.StatusWidth.ShouldBe(mark + Math.Ceiling(row.StatusText.Length * Metrics.ToolBox.StatusFontSize * Metrics.ToolBox.MonoAdvanceEm) + 1);
    }

    [Fact]
    public void A_running_commands_tail_is_the_one_the_engine_worked_out()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, ToolCallStatus.Running)));

        thread.Apply(Batch(new ToolOutputChanged(1, "one\ntwo\n", "cut tail")));

        Only(thread).TailLines.ShouldBe(["cut tail"]);
    }

    /// <summary>Review of c90393f, M1: what changed is removed and inserted; the list is never reset while the command runs.</summary>
    [Theory]
    [InlineData("a\nb\n", "a\nb\nc\n", "inserted 2+1")]
    [InlineData("a\nprog 1", "a\nprog 2", "removed 1+1, inserted 1+1")]
    [InlineData("a\nb\nc\n", "b\nc\nd\n", "removed 0+1, inserted 2+1")]
    [InlineData("a\nb\n", "a\nb\n", "")]
    public void Live_output_changes_only_the_lines_that_changed(string before, string after, string changes)
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);
        row.ToggleCommand.Execute(null);
        row.ShowLive(before, null);
        List<string> seen = [];
        row.OutputRows.WasReset += () => seen.Add("reset");
        row.OutputRows.Removed += (index, count) => seen.Add($"removed {index}+{count}");
        row.OutputRows.Inserted += (index, count) => seen.Add($"inserted {index}+{count}");

        row.ShowLive(after, null);

        string.Join(", ", seen).ShouldBe(changes);
        Shown(row).ShouldBe(OutputLinesOf(after));
    }

    /// <summary>
    /// Re-check of 476eff0, n3: rows are looked for at the top only as far as the characters written since could have pushed
    /// out: one row per character, and the half line before them.
    /// </summary>
    [Theory]
    [InlineData(0, "removed 0+3, inserted 0+2")]
    [InlineData(2, "removed 0+1")]
    public void Rows_dropped_at_the_top_are_looked_for_only_as_far_as_the_new_output_could_push(long written, string changes)
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);
        row.ToggleCommand.Execute(null);
        row.ShowLive("x\na\nb\n", null, appended: 100);
        List<string> seen = [];
        row.OutputRows.Removed += (index, count) => seen.Add($"removed {index}+{count}");
        row.OutputRows.Inserted += (index, count) => seen.Add($"inserted {index}+{count}");

        row.ShowLive("a\nb\n", null, appended: 100 + written);

        string.Join(", ", seen).ShouldBe(changes);
    }

    /// <summary>
    /// The list's own arithmetic, fed the rows' changes as VirtualList feeds it: its place follows each insert and removal
    /// (re-check of 476eff0, n2), and a reset would start a new layout at the end.
    /// </summary>
    [Theory]
    [InlineData("lines arrive", 1, 101)]
    [InlineData("the 64 Ki window slides", 3, 102)]
    public void An_open_running_commands_list_scrolled_up_stays_where_it_is_as_lines_arrive(string what, int first, int last)
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.Running), GroupPosition.Only);
        row.ToggleCommand.Execute(null);
        row.ShowLive(Numbers(1, 100) + "\n", null);
        Controls.VirtualListLayout layout = new(Metrics.ToolBox.TailLineHeight, 0) { FixedRowHeight = Metrics.ToolBox.TailLineHeight, FollowsTail = true };
        layout.Reset(row.OutputRows.Count);
        const double Viewport = 200;
        const double ScrolledTo = 170;
        layout.UserScrolledTo(ScrolledTo, Viewport);
        Controls.RowAnchor place = layout.AnchorAt(ScrolledTo);
        string shownThere = row.OutputRows.Rows[place.Index].Text;
        bool reset = false;
        row.OutputRows.WasReset += () => reset = true;
        row.OutputRows.Inserted += (index, count) =>
        {
            place = place.After(index, count);
            layout.Insert(index, count);
        };
        row.OutputRows.Removed += (index, count) =>
        {
            place = place.AfterRemoving(index, count);
            layout.Remove(index, count);
        };

        row.ShowLive(Numbers(first, last - 1) + "\n" + last + " half", null);
        row.ShowLive(Numbers(first, last) + "\n", null);

        (reset, layout.StickToBottom, row.OutputRows.Rows[place.Index].Text, place.Offset).ShouldBe((false, false, shownThere, layout.AnchorAt(ScrolledTo).Offset), what);
    }

    [Theory]
    [InlineData(10, 0, 2, 8)]
    [InlineData(10, 8, 2, 8)]
    [InlineData(10, 11, 2, 10)]
    public void A_place_below_removed_rows_moves_up_with_its_row_and_one_above_them_stays(int index, int removedAt, int count, int expected) =>
        new Controls.RowAnchor(index, 4).AfterRemoving(removedAt, count).ShouldBe(new Controls.RowAnchor(expected, 4));

    [Fact]
    public void A_place_on_a_removed_row_goes_to_the_top_of_where_it_was() =>
        new Controls.RowAnchor(5, 4).AfterRemoving(4, 3).ShouldBe(new Controls.RowAnchor(4, 0));

    private static string Numbers(int first, int last) => string.Join('\n', Enumerable.Range(first, last - first + 1));

    [Theory]
    [InlineData(ToolCallStatus.Refused)]
    [InlineData(ToolCallStatus.Denied)]
    public void A_command_that_never_ran_does_not_open(ToolCallStatus status)
    {
        // Review of c90393f: its tail already says why; there is no output to open.
        ToolCallRow row = new(Command(1, status, "Saffron refused this command."), GroupPosition.Only);

        row.ToggleCommand.CanExecute(null).ShouldBeFalse();
    }

    [Fact]
    public void An_open_command_denied_closes()
    {
        ToolCallRow row = new(Command(1, ToolCallStatus.WaitingForYou), GroupPosition.Only);
        row.ToggleCommand.Execute(null);

        row.Update(Command(1, ToolCallStatus.Denied, "Denied."));

        (row.IsOpen, row.ToggleCommand.CanExecute(null)).ShouldBe((false, false));
    }

    private static string[] OutputLinesOf(string text) => [.. text.Split('\n').SkipLast(text.EndsWith('\n') ? 1 : 0)];
}
