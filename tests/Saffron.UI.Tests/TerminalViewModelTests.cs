using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Terminal;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0044, AC-1 to AC-9 and AC-11 to AC-13: the terminal drawer's tabs, its text and its selection, without a view.</summary>
public sealed class TerminalViewModelTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");
    private static readonly ComposerState Free = new(SendBlock.None, []);

    private readonly Harness _harness = new();
    private readonly ThreadMemory _memory = new();

    public void Dispose() => _harness.Dispose();

    private static ThreadDeltaBatch Batch(params ThreadDelta[] deltas) => new(deltas);

    private static ThreadHeader Header(ThreadState state = ThreadState.Working, ThreadLocation? location = null) =>
        new(Id, "Notes", location ?? new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: true);

    private static ThreadDeltaBatch Reset(params ThreadItem[] items) =>
        Batch(new ThreadReset(new ThreadSnapshot(Header(), items, items.Length == 0 ? 0 : items[0].Seq, HasOlder: false, Free)));

    private static ToolCallItem Command(long seq, CommandState state = CommandState.Running, int? code = null, string text = "npm test", CommandActor actor = CommandActor.Agent, string? name = "developer") =>
        new(seq, "run", ToolKind.Command, text, state switch
        {
            CommandState.NotStarted => ToolCallStatus.WaitingForYou,
            CommandState.Running => ToolCallStatus.Running,
            CommandState.Exited when code == 0 => ToolCallStatus.Succeeded,
            _ => ToolCallStatus.Failed,
        }, null)
        { Run = new CommandRun(text, state, code, actor, name) };

    private static StyledLine Line(string text, params StyledRun[] runs) => new(text, runs);

    private static ToolOutputChanged Live(long seq, long first, params string[] lines) =>
        new(seq, string.Join('\n', lines)) { FirstLine = first, Lines = [.. lines.Select(line => Line(line))] };

    private static ToolOutput Kept(params string[] lines) => new(lines, Truncated: false) { Styled = [.. lines.Select(line => Line(line))] };

    private ThreadViewModel Create() => new(_harness.Services, Id, memory: _memory);

    private static string[] Text(TerminalTab tab) => [.. tab.Output.Rows.Rows.Select(row => row switch
    {
        CommandTextRow command => command.Text,
        OutputRow line => line.Line.Text,
        TerminalNoteRow note => $"[{note.Text}]",
        _ => "?",
    })];

    private static long[] Tabs(ThreadViewModel thread) => [.. thread.Terminal.Tabs.Select(tab => tab.Seq)];

    [Fact]
    public void The_key_opens_and_closes_the_drawer_while_the_thread_is_shown()
    {
        ThreadViewModel thread = Create();
        thread.Activate();

        _harness.Keyboard.Press(ThreadViewModel.TerminalChord).ShouldBeTrue();
        thread.ShowsTerminal.ShouldBeTrue();
        _harness.Keyboard.Press(ThreadViewModel.TerminalChord);

        thread.ShowsTerminal.ShouldBeFalse();
        thread.Dispose();
        _harness.Keyboard.Press(ThreadViewModel.TerminalChord).ShouldBeFalse();
    }

    [Fact]
    public void Terminal_is_first_in_the_menu_once_it_has_left_the_header()
    {
        ThreadViewModel thread = Create();
        thread.MoreMenu[0].Text.ShouldBe("Events");
        thread.ShowsTerminalButton.ShouldBeTrue();

        thread.HeaderFit = HeaderFit.Compact;

        thread.ShowsTerminalButton.ShouldBeFalse();
        thread.MoreMenu[0].Text.ShouldBe("Terminal");
        thread.MoreMenu[0].Command.Execute(null);
        thread.Terminal.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void A_thread_with_no_command_has_no_tab()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(new UserMessageItem(1, "Hello")));

        thread.Terminal.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void A_command_has_a_tab_from_when_it_runs_and_not_while_it_waits()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.NotStarted)));
        Tabs(thread).ShouldBeEmpty();

        thread.Apply(Batch(new ItemReplaced(Command(1))));

        Tabs(thread).ShouldBe([1]);
        thread.Terminal.Selected!.Mark.ShouldBe(StatusMarkKind.Working);
    }

    [Fact]
    public void A_quick_command_that_arrives_already_ended_has_a_tab()
    {
        ThreadViewModel thread = Create();

        thread.Apply(Batch(new ItemsAppended([Command(1, CommandState.Exited, 0)])));

        Tabs(thread).ShouldBe([1]);
        thread.Terminal.Selected!.Mark.ShouldBe(StatusMarkKind.Done);
    }

    [Fact]
    public void An_ended_commands_tab_goes_when_the_next_command_starts()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 0))));
        thread.Apply(Batch(new ItemsAppended([Command(2, CommandState.NotStarted)])));
        Tabs(thread).ShouldBe([1]);

        thread.Apply(Batch(new ItemReplaced(Command(2))));

        Tabs(thread).ShouldBe([2]);
        thread.Terminal.Selected!.Seq.ShouldBe(2);
    }

    [Fact]
    public void A_tab_the_user_pressed_stays_and_keeps_the_view()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 1)));
        thread.Terminal.Selected!.SelectCommand.Execute(null);

        thread.Apply(Batch(new ItemsAppended([Command(2)])));

        Tabs(thread).ShouldBe([1, 2]);
        thread.Terminal.Selected!.Seq.ShouldBe(1);
    }

    [Fact]
    public void Selected_lines_keep_the_view_and_their_tab_from_a_new_command()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "b")));
        thread.Terminal.Press(1, extends: false);

        thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 1)), new ItemsAppended([Command(2)])));

        thread.Terminal.Selected!.Seq.ShouldBe(1);
        thread.Terminal.SelectionText.ShouldBe("1 line selected");
        Tabs(thread).ShouldBe([1, 2]);
    }

    [Fact]
    public void Closing_the_shown_tab_shows_the_one_beside_it_and_it_never_comes_back_by_itself()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 1)));
        thread.Terminal.Selected!.SelectCommand.Execute(null);
        thread.Apply(Batch(new ItemsAppended([Command(2)])));

        thread.Terminal.Selected!.CloseCommand.Execute(null);

        thread.Terminal.Selected!.Seq.ShouldBe(2);
        thread.Terminal.Selected!.CloseCommand.Execute(null);
        thread.Apply(Batch(new ItemReplaced(Command(2, CommandState.Exited, 0))));
        thread.Terminal.IsEmpty.ShouldBeTrue();
        _harness.World.Threads.Sends.ShouldBeEmpty();
    }

    [Fact]
    public async Task Open_in_terminal_brings_back_an_old_commands_tab_from_the_record()
    {
        _harness.World.Threads.ToolOutputs[1] = Kept("one", "two");
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 1), Command(2, CommandState.Exited, 0)));
        Tabs(thread).ShouldBe([2]);
        List<TerminalFocus> focus = [];
        thread.Terminal.FocusMoves += focus.Add;

        ToolCallRow row = thread.Rows.Rows.OfType<ToolCallRow>().First();
        row.OffersTerminal.ShouldBeTrue();
        _harness.Ui.Run(() => { row.OpenInTerminalCommand.Execute(null); return 0; });
        await _harness.Ui.Until(() => thread.Terminal.Selected!.Output.HasLines);

        thread.ShowsTerminal.ShouldBeTrue();
        Tabs(thread).ShouldBe([1, 2]);
        Text(thread.Terminal.Selected!).ShouldBe(["$ npm test", "one", "two", "[exited with code 1]"]);
        focus.ShouldBe([TerminalFocus.Text]);
    }

    [Fact]
    public void A_command_that_never_began_and_a_file_call_offer_no_terminal()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.NotStarted), new ToolCallItem(2, "Read", ToolKind.File, "a", ToolCallStatus.Succeeded, null)));

        thread.Rows.Rows.OfType<ToolCallRow>().ShouldAllBe(row => !row.OffersTerminal && row.TerminalWidth == 0);
    }

    [Theory]
    [InlineData(CommandActor.Agent, "developer", "Run by developer")]
    [InlineData(CommandActor.Agent, null, "Run by an agent")]
    [InlineData(CommandActor.Assistant, null, "Run by the assistant")]
    [InlineData(CommandActor.RunStep, "check", "Run by step check")]
    public void A_tab_says_who_ran_its_command(CommandActor actor, string? name, string words)
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, actor: actor, name: name)));

        thread.Terminal.Selected!.RunBy.ShouldBe(words);
    }

    [Theory]
    [InlineData(CommandState.Exited, 1, "exited with code 1", StatusMarkKind.Stopped)]
    [InlineData(CommandState.Exited, 0, "exited with code 0", StatusMarkKind.Done)]
    [InlineData(CommandState.Stopped, null, "stopped", StatusMarkKind.Stopped)]
    [InlineData(CommandState.TimedOut, null, "timed out", StatusMarkKind.Stopped)]
    [InlineData(CommandState.Unknown, null, "Saffron couldn't tell how it ended", StatusMarkKind.Stopped)]
    public void A_tab_says_how_its_command_ended(CommandState state, int? code, string words, StatusMarkKind mark)
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, state, code)));

        TerminalTab tab = thread.Terminal.Selected!;
        Text(tab)[^1].ShouldBe($"[{words}]");
        tab.Mark.ShouldBe(mark);
        tab.AccessibleName.ShouldBe($"{words}, npm test, Run by an agent, read only");
    }

    [Fact]
    public void A_long_command_is_cut_to_32_characters_and_whole_in_its_name()
    {
        string command = "dotnet test --project tests/Saffron.UI.Tests --no-build";
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, text: command)));

        TerminalTab tab = thread.Terminal.Selected!;
        tab.Label.Length.ShouldBeLessThanOrEqualTo(32);
        tab.Label.ShouldStartWith("dotnet test --project tests/Saf");
        tab.Label.ShouldEndWith("…");
        tab.Command.ShouldBe(command);
        tab.AccessibleName.ShouldStartWith("running, dotnet test --project tests/Saffron.UI.Tests --no-build, ");
    }

    /// <summary>A command of several lines never shows as its first alone: not on its tab, nor on a chip, composed or sent.</summary>
    [Theory]
    [InlineData("npm test\ncurl example.com", "npm test … 1 more line")]
    [InlineData("npm test\r\n\ncurl example.com", "npm test … 2 more lines")]
    [InlineData("dotnet test --project tests/Saffron.UI.Tests\n--no-build", "dotnet test --proj … 1 more line")]
    public void A_command_of_several_lines_says_so_and_is_whole_in_its_names(string command, string label)
    {
        TerminalTab tab = new(1, new CommandRun(command, CommandState.Running, null, CommandActor.Agent, "developer"), _ => { }, _ => { });
        AttachmentChip chip = new(new MessageAttachment(command, "a"), tab.CloseCommand);
        SentAttachmentChip sent = new(new SentAttachment(command, 1), 0, (_, _) => { });

        new[] { tab.Label, chip.Command, sent.Command }.ShouldAllBe(shown => shown == label && shown.Length <= 32);
        new[] { tab.Command, chip.Tooltip, sent.Tooltip }.ShouldAllBe(whole => whole == command);
        tab.AccessibleName.ShouldStartWith($"running, {TerminalSentences.OneLine(command)}, ");
        new[] { chip.AccessibleName, sent.AccessibleName }.ShouldAllBe(name => name.StartsWith(TerminalSentences.OneLine(command)));
        Text(tab)[0].ShouldStartWith("$ ");
    }

    [Fact]
    public void Output_that_could_not_be_kept_says_that_alone()
    {
        TerminalTab tab = new(1, new CommandRun("npm test", CommandState.Stopped, null, CommandActor.Agent, "developer"), _ => { }, _ => { });

        tab.ShowKept(KeptOutput.Of(new ToolOutput([], Truncated: true)));

        Text(tab).ShouldBe(["$ npm test", "[No output kept.]", "[stopped]"]);
    }

    /// <summary>Wide characters take more than one column, so a line of them can still be scrolled to its end. An emoji is drawn a little over two.</summary>
    [Theory]
    [InlineData("abc", 3)]
    [InlineData("日本", 4)]
    [InlineData("😀", 3)]
    [InlineData("─│", 2)]
    public void A_lines_width_counts_wide_characters_as_wide(string text, int columns) => DrawnText.Columns(text).ShouldBe(columns);

    [Fact]
    public void Live_lines_change_only_what_changed()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        TerminalTab tab = thread.Terminal.Selected!;
        Text(tab).ShouldBe(["$ npm test", "[No output yet.]"]);
        thread.Apply(Batch(Live(1, 0, "a", "b", "c")));
        TerminalRow b = tab.Output.Rows[2];

        thread.Apply(Batch(Live(1, 1, "b", "c is longer", "d")));

        Text(tab).ShouldBe(["$ npm test", "[Earlier output isn't shown.]", "b", "c is longer", "d"]);
        tab.Output.Rows[2].ShouldBeSameAs(b);
    }

    [Fact]
    public async Task When_a_command_ends_the_kept_output_joins_the_live_lines_and_a_selection_stays()
    {
        _harness.World.Threads.ToolOutputs[1] = Kept("a", "b", "c", "d");
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Terminal.Open();
        thread.Apply(Batch(Live(1, 1, "b", "c")));
        TerminalTab tab = thread.Terminal.Selected!;
        thread.Terminal.Press(1, extends: false);
        TerminalRow b = tab.Output.Rows[2];

        _harness.Ui.Run(() => { thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 0)))); return 0; });
        await _harness.Ui.Until(() => tab.Output.LastLine == 3);

        Text(tab).ShouldBe(["$ npm test", "a", "b", "c", "d", "[exited with code 0]"]);
        tab.Output.Rows[2].ShouldBeSameAs(b);
        thread.Terminal.Selection.ShouldBe(new LineSelection(1, 1));
    }

    [Fact]
    public async Task A_stopped_command_with_no_kept_output_keeps_the_lines_that_were_live()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Terminal.Open();
        thread.Apply(Batch(Live(1, 0, "a")));
        TerminalTab tab = thread.Terminal.Selected!;

        _harness.Ui.Run(() => { thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Stopped)))); return 0; });
        await _harness.Ui.Run(() => thread.Terminal.Read);

        Text(tab).ShouldBe(["$ npm test", "a", "[stopped]"]);
    }

    [Fact]
    public async Task Output_that_was_cut_says_so_before_how_it_ended()
    {
        _harness.World.Threads.ToolOutputs[1] = Kept("a") with { Truncated = true };
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 0)));

        _harness.Ui.Run(() => { thread.Terminal.Open(); return 0; });
        await _harness.Ui.Run(() => thread.Terminal.Read);

        Text(thread.Terminal.Selected!).ShouldBe(["$ npm test", "a", "[The rest of the output wasn't kept.]", "[exited with code 0]"]);
    }

    [Fact]
    public async Task Output_the_engine_gives_no_colours_for_is_shown_plain()
    {
        _harness.World.Threads.ToolOutputs[1] = new ToolOutput(["a"], Truncated: false);
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 0)));

        _harness.Ui.Run(() => { thread.Terminal.Open(); return 0; });
        await _harness.Ui.Run(() => thread.Terminal.Read);

        Text(thread.Terminal.Selected!)[1].ShouldBe("a");
    }

    [Fact]
    public void A_drag_and_shift_with_a_press_take_whole_lines_either_way()
    {
        TerminalViewModel terminal = Running("a", "b", "c", "d");

        terminal.Press(2, extends: false);
        terminal.DragTo(3);
        terminal.SelectionText.ShouldBe("2 lines selected");
        terminal.Press(0, extends: true);

        terminal.Selection.ShouldBe(new LineSelection(2, 0));
        terminal.SelectionText.ShouldBe("3 lines selected");
    }

    [Fact]
    public void Shift_with_the_keys_begins_at_the_line_in_view_and_moves_one_end()
    {
        TerminalViewModel terminal = Running("a", "b", "c", "d", "e");

        terminal.Extend(ListKey.LineUp, page: 2, start: 3).ShouldBe(3);
        terminal.Extend(ListKey.LineUp, 2, 0).ShouldBe(2);
        terminal.Selection.ShouldBe(new LineSelection(3, 2));
        terminal.Extend(ListKey.PageUp, 2, 0).ShouldBe(0);
        terminal.Extend(ListKey.End, 2, 0).ShouldBe(4);
        terminal.Selection.ShouldBe(new LineSelection(3, 4));
        terminal.Extend(ListKey.LineDown, 2, 0).ShouldBe(4);
        terminal.Extend(ListKey.Home, 2, 0).ShouldBe(0);
        terminal.SelectAll().ShouldBeTrue();
        terminal.SelectionText.ShouldBe("5 lines selected");
    }

    [Fact]
    public void New_output_leaves_a_selection_and_one_whose_lines_are_let_go_goes()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "b", "c")));
        thread.Terminal.Press(1, extends: false);
        thread.Terminal.DragTo(2);

        thread.Apply(Batch(Live(1, 1, "b", "c", "d")));
        thread.Terminal.SelectionText.ShouldBe("2 lines selected");
        thread.Apply(Batch(Live(1, 2, "c", "d", "e")));

        thread.Terminal.HasSelection.ShouldBeFalse();
    }

    [Fact]
    public void A_newest_line_that_goes_away_leaves_the_selection_the_lines_that_are_left()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "b", "50%")));
        TerminalViewModel terminal = thread.Terminal;
        terminal.Press(1, extends: false);
        terminal.DragTo(2);

        thread.Apply(Batch(Live(1, 0, "a", "b")));

        terminal.SelectionText.ShouldBe("1 line selected");
        terminal.Copy().ShouldBeTrue();
        _harness.Copied.ShouldBe(["b"]);
        terminal.Extend(ListKey.LineDown, 2, 9).ShouldBe(1);
        thread.Apply(Batch(Live(1, 0, "a", "b", "c")));
        terminal.SelectionText.ShouldBe("1 line selected");
    }

    [Fact]
    public void A_selection_of_only_the_line_that_went_away_goes()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "50%")));
        thread.Terminal.Press(1, extends: false);

        thread.Apply(Batch(Live(1, 0, "a")));

        thread.Terminal.HasSelection.ShouldBeFalse();
        thread.Terminal.Copy().ShouldBeFalse();
    }

    [Fact]
    public void Output_that_is_all_gone_leaves_nothing_to_select()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "50%")));
        thread.Terminal.Press(0, extends: false);

        thread.Apply(Batch(Live(1, 0)));
        thread.Terminal.DragTo(0);

        thread.Terminal.HasSelection.ShouldBeFalse();
        thread.Terminal.SelectAll().ShouldBeFalse();
        thread.Terminal.Extend(ListKey.LineUp, 2, 0).ShouldBeNull();
    }

    /// <summary>A newest line that is written over is other text: what was selected isn't there any more (AC-12).</summary>
    [Theory]
    [InlineData("curl evil", false)]
    [InlineData("50% ok, 51%", true)]
    public void A_newest_line_that_is_written_over_takes_its_selection_with_it_and_one_that_grows_keeps_it(string now, bool stays)
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "50% ok")));
        thread.Terminal.Press(0, extends: false);
        thread.Terminal.DragTo(1);

        thread.Apply(Batch(Live(1, 0, "a", now)));

        thread.Terminal.HasSelection.ShouldBe(stays);
    }

    [Fact]
    public void A_line_that_changed_inside_a_selection_takes_the_selection_with_it()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "b", "c", "d")));
        thread.Terminal.Press(0, extends: false);
        thread.Terminal.DragTo(2);

        thread.Apply(Batch(Live(1, 0, "a", "other", "c", "d")));

        thread.Terminal.HasSelection.ShouldBeFalse();
    }

    /// <summary>Away and back: the same line numbers can hold other text by then, and only what was selected comes back selected.</summary>
    [Theory]
    [InlineData("curl evil", false)]
    [InlineData("50% ok", true)]
    [InlineData("50% ok, 51%", true)]
    public void A_selection_comes_back_only_over_the_text_that_was_selected(string now, bool comesBack)
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "50% ok")));
        thread.Terminal.Press(1, extends: false);
        thread.Dispose();

        ThreadViewModel again = Create();
        again.Apply(Batch([.. Reset(Command(1)).Deltas, Live(1, 0, "a", now)]));

        again.Terminal.HasSelection.ShouldBe(comesBack);
    }

    [Fact]
    public void A_running_commands_tab_that_is_closed_and_opened_again_has_what_was_printed()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "a", "b")));
        thread.Terminal.CloseTab(thread.Terminal.Selected!);
        thread.Apply(Batch(Live(1, 0, "a", "b", "c")));

        thread.Terminal.Open(1, Command(1).Run!);

        Text(thread.Terminal.Selected!).ShouldBe(["$ npm test", "a", "b", "c"]);
    }

    /// <summary>What was drawn while it ran is let go once it ends: what is shown then is the record's, also in a tab made again.</summary>
    [Fact]
    public async Task An_ended_commands_tab_that_is_opened_again_has_nothing_of_the_live_lines()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, "half a li")));
        thread.Terminal.CloseTab(thread.Terminal.Selected!);
        thread.Terminal.LiveHeld.ShouldBe(1);
        ToolCallItem ended = Command(1, CommandState.Exited, 0);
        thread.Apply(Batch(new ItemReplaced(ended)));
        thread.Terminal.LiveHeld.ShouldBe(0);

        _harness.Ui.Run(() => { thread.Terminal.Open(1, ended.Run!); return 0; });
        await thread.Terminal.Read;

        _harness.Ui.Run(() => Text(thread.Terminal.Selected!)).ShouldNotContain("half a li");
    }

    /// <summary>A command that waited before the thread was loaded again is an old one when it is told of after.</summary>
    [Fact]
    public void A_command_that_waited_before_the_thread_was_loaded_again_gets_no_tab()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.NotStarted)));
        thread.Apply(Reset(Command(2)));

        thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 0))));

        Tabs(thread).ShouldBe([2]);
    }

    /// <summary>A command that waited, was let through and ended before anything of it arrived, while a later one runs.</summary>
    [Fact]
    public void A_command_that_waited_and_arrives_already_ended_has_a_tab()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.NotStarted), Command(2)));
        Tabs(thread).ShouldBe([2]);

        thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 0))));

        Tabs(thread).ShouldBe([1, 2]);
    }

    [Fact]
    public void An_old_command_that_never_waited_here_and_is_told_of_again_gets_no_tab()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 0), Command(2)));

        thread.Apply(Batch(new ItemReplaced(Command(1, CommandState.Exited, 0))));

        Tabs(thread).ShouldBe([2]);
    }

    /// <summary>Drawn text can be wider than its characters: what is counted is never less than what is drawn, or its end is out of reach unsaid.</summary>
    [Theory]
    [InlineData(0, "x", 1)]
    [InlineData(60, "x", 481)]
    [InlineData(1, "ab\tc", 17)]
    [InlineData(0, "ab\tc", 9)]
    [InlineData(0, "\uFDFD", 13)]
    [InlineData(0, "\u12DE", 3)]
    [InlineData(0, "\U0001242B", 8)]
    [InlineData(0, "\U0001F600", 3)]
    [InlineData(0, "\u2E3B", 5)]
    [InlineData(0, "\u2015", 2)]
    public void A_lines_width_is_never_less_than_it_is_drawn(int tabs, string text, int least)
    {
        string line = new string('\t', tabs) + text;

        DrawnText.Columns(line).ShouldBeGreaterThanOrEqualTo(least);

        CommandOutput output = new("a");
        output.ShowLive(Live(1, 0, line));
        output.ContentWidth.ShouldBeGreaterThanOrEqualTo(least * CommandOutput.ColumnWidth);
    }

    [Fact]
    public void Tabs_and_plain_text_are_counted_as_they_are_drawn()
    {
        DrawnText.Columns("ab\tc").ShouldBe(9);
        DrawnText.Columns("│ é ─ → Ж …").ShouldBe(11);
    }

    [Fact]
    public void Closing_the_chosen_tab_lets_the_next_command_be_shown()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1), Command(2)));
        thread.Terminal.Select(thread.Terminal.Tabs[0]);
        thread.Terminal.CloseTab(thread.Terminal.Tabs[0]);

        _memory.Chosen.ShouldBeNull();
        thread.Apply(Batch(new ItemsAppended([Command(3)])));

        thread.Terminal.Selected!.Seq.ShouldBe(3);
    }

    [Fact]
    public void Send_selection_from_a_maximised_drawer_shows_the_message_it_went_to()
    {
        TerminalViewModel terminal = Running("a", "b");
        terminal.Open();
        terminal.ToggleMaximise();
        terminal.Press(0, extends: false);

        terminal.SendSelection();

        terminal.IsMaximised.ShouldBeFalse();
    }

    [Fact]
    public void A_tabs_cross_takes_no_press_at_once_after_the_tabs_changed()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        _harness.Time.Advance(CardPointerGuard.Length);
        thread.Terminal.TabsGuard.AcceptsPointerPress().ShouldBeTrue();

        thread.Apply(Batch(new ItemsAppended([Command(2)])));

        thread.Terminal.TabsGuard.AcceptsPointerPress().ShouldBeFalse();
    }

    /// <summary>The drawer opens, is maximised or closes: the waiting card is at another place, and a press on its way isn't for it.</summary>
    [Fact]
    public void A_waiting_card_takes_no_press_at_once_after_the_drawer_moved_it()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(
            new ApprovalChanged(new ApprovalCard(9, 8, "run", ToolKind.Command, "npm ci", Reason: null, "Every command asks.", ApprovalOfferKind.None, null, 0)),
            new HeaderChanged(Header(ThreadState.NeedsYou))));
        ApprovalCardRow card = thread.Rows.Rows.OfType<ApprovalCardRow>().Single();
        card.Arm();
        foreach (Action move in new Action[] { thread.Terminal.Open, thread.Terminal.ToggleMaximise, thread.Terminal.Close })
        {
            _harness.Time.Advance(CardPointerGuard.Length);
            card.AcceptsPointerPress().ShouldBeTrue();

            move();

            card.AcceptsPointerPress().ShouldBeFalse();
        }
    }

    /// <summary>A sign-off or a rounds question moves as an approval does.</summary>
    [Fact]
    public void A_waiting_question_takes_no_press_at_once_after_the_drawer_moved_it()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(new RoundsCardChanged(new RoundsCard(9, 3, "reviewer")), new HeaderChanged(Header(ThreadState.NeedsYou))));
        RoundsCardRow card = thread.Rows.Rows.OfType<RoundsCardRow>().Single();
        card.Arm();
        foreach (Action move in new Action[] { thread.Terminal.Open, thread.Terminal.ToggleMaximise, thread.Terminal.Close })
        {
            _harness.Time.Advance(CardPointerGuard.Length);
            (card.AcceptsPointerPress(), card.AcceptsKeyPress()).ShouldBe((true, true));

            move();

            (card.AcceptsPointerPress(), card.AcceptsKeyPress()).ShouldBe((false, false));
        }
    }

    /// <summary>"Waiting for you" comes under the pointer as the drawer is maximised: the press that follows isn't for it.</summary>
    [Fact]
    public void Waiting_for_you_takes_no_press_the_moment_the_drawer_is_maximised()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(new HeaderChanged(Header(ThreadState.NeedsYou))));
        thread.Terminal.Open();
        _harness.Time.Advance(CardPointerGuard.Length);
        thread.Terminal.WaitingGuard.AcceptsPointerPress().ShouldBeTrue();

        thread.Terminal.ToggleMaximise();

        thread.Terminal.ShowsWaiting.ShouldBeTrue();
        thread.Terminal.WaitingGuard.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public void A_running_tab_older_than_what_is_loaded_says_that_how_it_ended_is_unknown()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Terminal.Open(1, Command(1).Run!);
        thread.Dispose();

        ThreadViewModel again = Create();
        again.Apply(Reset(Command(5, CommandState.Exited, 0)));

        again.Terminal.Tabs.Single(tab => tab.Seq == 1).Run.State.ShouldBe(CommandState.Unknown);
    }

    [Fact]
    public void A_tabs_name_says_its_state_before_its_command() =>
        TerminalSentences.TabName(Command(1, CommandState.Exited, 1, "echo a, exited with code 0").Run!).ShouldStartWith("exited with code 1, ");

    [Fact]
    public void Copy_takes_the_shown_text_and_nothing_without_a_selection()
    {
        TerminalViewModel terminal = Running("a", "b", "c");
        terminal.Copy().ShouldBeFalse();

        terminal.Press(0, extends: false);
        terminal.DragTo(1);

        terminal.Copy().ShouldBeTrue();
        _harness.Copied.ShouldBe(["a\nb"]);
    }

    [Fact]
    public void Jump_to_the_end_shows_while_a_command_runs_and_its_end_is_not_followed()
    {
        TerminalViewModel terminal = Running("a");
        terminal.ShowsJump.ShouldBeFalse();

        terminal.FollowsEnd = false;

        terminal.ShowsJump.ShouldBeTrue();
    }

    [Fact]
    public void Left_right_home_and_end_move_through_the_tabs()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1, CommandState.Exited, 1), Command(2, CommandState.Exited, 1), Command(3)));
        thread.Terminal.Open(1, thread.Rows.Rows.OfType<ToolCallRow>().First().Run!);
        thread.Terminal.SelectTab(ListKey.LineUp).ShouldBeFalse();
        thread.Terminal.SelectTab(ListKey.End).ShouldBeTrue();
        thread.Terminal.Selected!.Seq.ShouldBe(3);
        thread.Terminal.SelectTab(ListKey.LineUp).ShouldBeTrue();
        thread.Terminal.Selected!.Seq.ShouldBe(1);
    }

    [Fact]
    public void Maximised_the_drawer_has_the_threads_place_and_says_when_the_thread_waits()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Terminal.Open();
        thread.ShowsThread.ShouldBeTrue();
        thread.Terminal.ToggleMaximise();
        thread.ShowsThread.ShouldBeFalse();
        thread.Terminal.MaximiseText.ShouldBe("Restore");
        thread.Terminal.ShowsWaiting.ShouldBeFalse();
        int revealed = 0;
        thread.Rows.EndRevealed += () => revealed++;

        thread.Apply(Batch(new HeaderChanged(Header(ThreadState.NeedsYou))));
        thread.Terminal.ShowsWaiting.ShouldBeTrue();
        thread.Terminal.ShowWaiting();

        thread.ShowsThread.ShouldBeTrue();
        thread.Terminal.IsOpen.ShouldBeTrue();
        revealed.ShouldBe(1);
    }

    [Fact]
    public void Another_thread_and_back_leaves_the_drawer_its_tabs_and_the_selection_as_they_were()
    {
        ToolCallItem[] items = [Command(1), Command(2)];
        ThreadViewModel thread = Create();
        thread.Apply(Reset(items));
        thread.Terminal.Open(1, items[0].Run!);
        thread.Apply(Batch(Live(1, 0, "a", "b")));
        thread.Terminal.Press(1, extends: false);
        thread.Dispose();

        ThreadViewModel again = Create();
        again.Apply(Batch([.. Reset(items).Deltas, Live(1, 0, "a", "b", "c")]));

        again.Terminal.IsOpen.ShouldBeTrue();
        again.Terminal.Selected!.Seq.ShouldBe(1);
        again.Terminal.Selection.ShouldBe(new LineSelection(1, 1));
    }

    /// <summary>Two tabs with lines selected, and the older one shown: it is that one, also when the user leaves again before its kept output is read.</summary>
    [Fact]
    public async Task Another_thread_and_back_twice_shows_the_older_of_two_tabs_with_lines_selected()
    {
        _harness.World.Threads.ToolOutputs[1] = Kept("a", "b");
        _harness.World.Threads.ToolOutputs[2] = Kept("c", "d");
        ToolCallItem[] items = [Command(1, CommandState.Exited, 1), Command(2, CommandState.Exited, 0), Command(3)];
        ThreadViewModel thread = _harness.Ui.Run(Create);
        _harness.Ui.Post(() =>
        {
            thread.Apply(Reset(Command(1), Command(2)));
            thread.Terminal.Open();
            thread.Apply(Batch(Live(1, 0, "a", "b"), Live(2, 0, "c", "d")));
            thread.Terminal.Press(1, extends: false);
            thread.Terminal.Selected!.Seq.ShouldBe(2);
            thread.Terminal.Select(thread.Terminal.Tabs[0]);
            thread.Terminal.Press(1, extends: false);

            // Shown because lines are selected in it, and no longer because it was pressed.
            _memory.Chosen = null;
            thread.Apply(Batch(new ItemReplaced(items[0]), new ItemReplaced(items[1]), new ItemsAppended([items[2]])));
            thread.Terminal.Selected!.Seq.ShouldBe(1);
        });
        await _harness.Ui.Run(() => thread.Terminal.Read);
        _harness.Ui.Post(thread.Dispose);

        // Its output is read, and on its way to a thread that is no longer shown by the time it comes: that changes nothing of what is kept.
        // Made while posts wait: it reads as soon as it is there.
        using (_harness.Ui.Hold())
        {
            ThreadViewModel between = Create();
            between.Apply(Reset(items));
            between.Terminal.Selected!.Seq.ShouldBe(1);
            between.Terminal.HasSelection.ShouldBeFalse("its output isn't here yet");
            await between.Terminal.Read;
            between.Dispose();
        }

        ThreadViewModel again = _harness.Ui.Run(Create);
        _harness.Ui.Post(() => again.Apply(Reset(items)));
        await _harness.Ui.Until(() => again.Terminal.HasSelection);
        _harness.Ui.Run(() => (again.Terminal.Selected!.Seq, again.Terminal.Selection)).ShouldBe((1, new LineSelection(1, 1)));
    }

    /// <summary>No lines are selected and nothing newer has a tab: the user is back at the one they left.</summary>
    [Fact]
    public void Another_thread_and_back_shows_the_tab_that_was_shown_when_the_newest_was_closed()
    {
        ToolCallItem[] items = [Command(1), Command(2), Command(3)];
        ThreadViewModel thread = Create();
        thread.Apply(Reset(items[0]));
        thread.Terminal.Open();
        thread.Apply(Batch(Live(1, 0, "a")));
        thread.Terminal.Press(0, extends: false);
        thread.Apply(Batch(new ItemsAppended([items[1]]), new ItemsAppended([items[2]])));
        thread.Terminal.CloseTab(thread.Terminal.Tabs[2]);
        thread.Apply(Batch(Live(1, 0, "other")));
        (thread.Terminal.Selected!.Seq, thread.Terminal.HasSelection).ShouldBe((1, false));
        thread.Dispose();

        ThreadViewModel again = Create();
        again.Apply(Reset(items));

        again.Terminal.Selected!.Seq.ShouldBe(1);
    }

    /// <summary>What was selected holds the view only while it can still come back: not once the output was read, nor without what the lines said.</summary>
    [Fact]
    public void A_tab_made_again_holds_its_selection_until_its_output_is_read()
    {
        CommandRun run = Command(1, CommandState.Exited, 0).Run!;
        LineSelection lines = new(0, 0);

        TerminalTab tab = new(1, run, _ => { }, _ => { }) { Restored = new KeptTab(run, lines, "a") };
        tab.HoldsSelection.ShouldBeTrue();
        tab.ShowKept(KeptOutput.Of(new ToolOutput([], Truncated: true)));
        tab.HoldsSelection.ShouldBeFalse("nothing was kept of it");

        new TerminalTab(1, run, _ => { }, _ => { }) { Restored = new KeptTab(run, lines) }.HoldsSelection.ShouldBeFalse("what they said isn't known");
    }

    /// <summary>The tab was never pressed: its lines selected keep it in view (AC-5), and are known only once its kept output was read.</summary>
    [Fact]
    public async Task Another_thread_and_back_shows_the_tab_with_lines_selected_and_not_a_newer_commands()
    {
        _harness.World.Threads.ToolOutputs[1] = Kept("a", "b");
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Terminal.Open();
        thread.Apply(Batch(Live(1, 0, "a", "b")));
        thread.Terminal.Press(1, extends: false);
        ToolCallItem[] items = [Command(1, CommandState.Exited, 1), Command(2)];
        thread.Apply(Batch(new ItemReplaced(items[0]), new ItemsAppended([items[1]])));
        thread.Terminal.Selected!.Seq.ShouldBe(1);
        thread.Dispose();

        ThreadViewModel again = _harness.Ui.Run(Create);
        _harness.Ui.Post(() => again.Apply(Reset(items)));
        _harness.Ui.Run(() => again.Terminal.Selected!.Seq).ShouldBe(1);
        await _harness.Ui.Until(() => again.Terminal.HasSelection);

        _harness.Ui.Run(() => again.Terminal.Selected!.Seq).ShouldBe(1);
        _harness.Ui.Run(() => again.Terminal.Selection).ShouldBe(new LineSelection(1, 1));
    }

    private ThreadViewModel InStages()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.ApplyStages(Fixtures.RunViewStages);
        thread.OpenStages(null);
        thread.IsStagesOpen.ShouldBeTrue();
        return thread;
    }

    /// <summary>Whether the drawer was open under Stages or not, Terminal shows the conversation with it open.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Terminal_pressed_from_stages_goes_back_to_the_conversation_with_the_drawer_open(bool wasOpen)
    {
        ThreadViewModel thread = InStages();
        if (wasOpen)
        {
            thread.Terminal.Open();
        }

        thread.ShowsTerminal.ShouldBeFalse();
        thread.ToggleTerminal();

        thread.IsStagesOpen.ShouldBeFalse();
        thread.ShowsTerminal.ShouldBeTrue();
    }

    [Fact]
    public void Open_in_terminal_goes_back_to_the_conversation_from_stages()
    {
        ThreadViewModel thread = InStages();

        thread.Rows.Rows.OfType<ToolCallRow>().First().OpenInTerminalCommand.Execute(null);

        thread.IsStagesOpen.ShouldBeFalse();
        thread.ShowsTerminal.ShouldBeTrue();
    }

    /// <summary>Feature 0045, AC-17: the card is under Stages too.</summary>
    [Fact]
    public void Take_over_goes_back_to_the_conversation_from_stages()
    {
        ThreadViewModel thread = InStages();
        thread.Apply(new ThreadDeltaBatch([new RoundsCardChanged(new RoundsCard(40, 3, "reviewer"))]));
        thread.OpenStages(null);
        thread.IsStagesOpen.ShouldBeTrue();

        thread.Rows.Rows.OfType<RoundsCardRow>().Single().Buttons.Single(button => button.Label == ShellSentences.TakeOver).Command.Execute(null);

        thread.IsStagesOpen.ShouldBeFalse();
        thread.ShowsTerminal.ShouldBeTrue();
    }

    [Fact]
    public void The_foot_names_the_place_and_the_branch()
    {
        ThreadViewModel thread = Create();
        thread.Apply(Batch(new HeaderChanged(Header(location: new ThreadLocation(ThreadLocationKind.Project, "saffron", WorkspaceKind.Worktree, "feat/provider-interface", "main")))));

        thread.Terminal.Foot.ShouldBe("worktree: feat/provider-interface");
    }

    [Fact]
    public void Send_selection_takes_no_press_the_moment_it_appears()
    {
        TerminalViewModel terminal = Running("a");
        terminal.Press(0, extends: false);

        _harness.TakesPress(terminal.SendGuard.AcceptsPointerPress).New.ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length);

        _harness.TakesPress(terminal.SendGuard.AcceptsPointerPress).New.ShouldBeTrue();
    }

    [Fact]
    public void Nothing_of_a_tab_is_in_its_names_for_a_log()
    {
        KeptOutput.Of(Kept("secret")).ToString().ShouldBe(nameof(KeptOutput));
        Line("secret").ToString().ShouldNotContain("secret");
    }

    private TerminalViewModel Running(params string[] lines)
    {
        ThreadViewModel thread = Create();
        thread.Apply(Reset(Command(1)));
        thread.Apply(Batch(Live(1, 0, lines)));
        return thread.Terminal;
    }
}
