using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-1, AC-5, AC-8 and AC-8a: one selection, kept in the thread's content.</summary>
public sealed class ThreadSelectionTests
{
    private const string Canary = "CANARY-7f3a";

    [Fact]
    public async Task It_runs_over_rows_in_the_order_they_are_read_whichever_way_it_is_made()
    {
        (AgentBlockRow one, ToolCallRow call, AgentBlockRow two) = (Paragraph(1, "abcdef"), Call(2, "ls"), Paragraph(3, "ghijkl"));
        using SelectionBench bench = new(one, call, two);

        bench.Selection.Select(At(two, 2), At(one, 4));

        (Drawn(one), Drawn(call, CallTexts.Target), Drawn(two)).ShouldBe((new TextPart(4, 2), new TextPart(0, 2), new TextPart(0, 2)));
        (await bench.CopyAsync()).ShouldBe("ef\n\nBash  ls  done\n\ngh");
    }

    [Fact]
    public void Two_ends_at_one_place_select_nothing_and_a_new_selection_takes_the_old_ones_place()
    {
        (AgentBlockRow one, AgentBlockRow two) = (Paragraph(1, "abcdef"), Paragraph(2, "ghijkl"));
        using SelectionBench bench = new(one, two);
        bench.Selection.Select(At(one, 0), At(one, 3));

        bench.Selection.Select(At(two, 1), At(two, 1));

        bench.Selection.Exists.ShouldBeFalse();
        one.Selected.ShouldBeNull();
        bench.Selection.Extend(At(two, 4));
        Drawn(two).ShouldBe(new TextPart(1, 3));
    }

    [Fact]
    public void Shift_with_a_press_moves_the_nearer_end()
    {
        AgentBlockRow row = Paragraph(1, "0123456789");
        using SelectionBench bench = new(row);
        bench.Selection.Select(At(row, 3), At(row, 7));

        bench.Selection.MoveNearer(At(row, 4));
        Drawn(row).ShouldBe(new TextPart(4, 3));
        bench.Selection.MoveNearer(At(row, 9));
        Drawn(row).ShouldBe(new TextPart(4, 5));
        bench.Selection.MoveNearer(At(row, 1));
        Drawn(row).ShouldBe(new TextPart(1, 8));
    }

    [Fact]
    public async Task It_stays_while_the_thread_grows()
    {
        AgentBlockRow open = new(2, 0, TextBlockKind.Paragraph);
        open.Append("The start");
        using SelectionBench bench = new(Paragraph(1, "abc"), open);
        bench.Selection.Select(At(bench.Rows[0], 1), At(open, 3));

        open.Append(" and more");
        bench.Rows.Add(Paragraph(3, "later"));
        bench.Rows.InsertRange(0, [Paragraph(0, "older")]);
        open.Close(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("The start and more")]));

        (await bench.CopyAsync()).ShouldBe("bc\n\nThe");
    }

    [Fact]
    public void It_goes_when_what_is_selected_is_drawn_as_something_else()
    {
        AgentBlockRow open = new(2, 0, TextBlockKind.Paragraph);
        open.Append("**bold** and");
        using SelectionBench bench = new(open);
        bench.Selection.Select(At(open, 0), At(open, 8));

        open.Close(new TextBlock(TextBlockKind.Paragraph, [new TextSpan("bold", SpanStyle.Strong), new TextSpan(" and")]));

        bench.Selection.Exists.ShouldBeFalse();
        open.Selected.ShouldBeNull();
        bench.Primary.Cleared.ShouldBe(1);
    }

    [Fact]
    public async Task A_block_that_closes_as_another_kind_with_the_same_words_keeps_it()
    {
        AgentBlockRow open = new(2, 0, TextBlockKind.Paragraph);
        open.Append("Title");
        using SelectionBench bench = new(open, Paragraph(3, "text"));
        bench.Selection.Select(At(open, 1), At(bench.Rows[1], 2));

        AgentBlockRow heading = new(2, 0, new TextBlock(TextBlockKind.Heading, [new TextSpan("Title")], Level: 2));
        bench.Rows.Replace(0, heading);

        Drawn(heading).ShouldBe(new TextPart(1, 4));
        (await bench.CopyAsync()).ShouldBe("itle\n\nte");
    }

    [Fact]
    public void A_calls_status_among_what_is_selected_lets_go_of_it_and_one_after_its_end_does_not()
    {
        ToolCallRow call = Call(1, "ls", ToolCallStatus.Running);
        using SelectionBench bench = new(call, Paragraph(2, "x"));
        bench.Selection.Select(StartOf(call), At(call, 2, CallTexts.Target));
        call.Update(Command(1, "ls"));
        bench.Selection.Exists.ShouldBeTrue();

        ToolCallRow other = Call(3, "pwd", ToolCallStatus.Running);
        bench.Rows.Add(other);
        bench.Selection.Select(StartOf(call), EndOf(other));
        other.Update(Command(3, "pwd"));
        bench.Selection.Exists.ShouldBeFalse();
    }

    [Fact]
    public async Task A_row_that_opens_or_closes_in_it_keeps_it_and_one_that_closes_over_its_end_lets_it_go()
    {
        ToolCallRow call = new(Command(1, "ls"), GroupPosition.Only, (_, show) => show(new OpenedOutput([new OutputLine("a"), new OutputLine("b")])));
        AgentBlockRow after = Paragraph(2, "after");
        using SelectionBench bench = new(call, after);
        bench.Selection.Select(StartOf(call), EndOf(after));

        call.ToggleCommand.Execute(null);
        (await bench.CopyAsync()).ShouldBe("Bash  ls  done\n  a\n  b\n\nafter");
        call.ToggleCommand.Execute(null);
        (await bench.CopyAsync()).ShouldBe("Bash  ls  done\n\nafter");

        call.ToggleCommand.Execute(null);
        bench.Selection.Select(At(call, 0, call.FirstLinePart), At(after, 1));
        call.ToggleCommand.Execute(null);
        bench.Selection.Exists.ShouldBeFalse();
    }

    [Fact]
    public async Task Lines_that_leave_the_live_output_leave_the_selection_and_it_never_moves_to_others()
    {
        ToolCallRow call = Call(1, "build", ToolCallStatus.Running);
        call.ToggleCommand.Execute(null);
        call.ShowLive("one\ntwo\nthree\nfour\n", null, 19);
        using SelectionBench bench = new(call);
        int first = call.FirstLinePart;
        bench.Selection.Select(At(call, 1, first), At(call, 2, first + 2));
        (int, int) version = bench.Selection.Version;

        call.ShowLive("two\nthree\nfour\nfive\n", null, 24);
        bench.Selection.Version.ShouldNotBe(version, "a menu opened on it before is for another text (AC-4f)");
        (await bench.CopyAsync()).ShouldBe("two\nth");

        call.ShowLive("four\nfive\nsix\n", null, 40);
        bench.Selection.Exists.ShouldBeFalse();
    }

    [Fact]
    public async Task What_is_selected_of_a_live_output_stays_as_the_command_ends()
    {
        Action<OpenedOutput>? show = null;
        ToolCallRow call = new(Command(1, "build", ToolCallStatus.Running), GroupPosition.Only, (_, read) => show = read);
        call.ToggleCommand.Execute(null);
        call.ShowLive("two\nthree\nfour\n", null, 15);
        using SelectionBench bench = new(call);
        bench.Selection.Select(At(call, 0, call.FirstLinePart), At(call, 5, call.FirstLinePart + 1));

        call.Update(Command(1, "build"));
        show!(new OpenedOutput([new("one"), new("two"), new("three"), new("four"), new("Exit code 0", IsNote: true)]));

        (await bench.CopyAsync()).ShouldBe("two\nthree");
    }

    [Fact]
    public void A_width_that_cuts_what_is_selected_lets_it_go()
    {
        ToolCallRow call = Call(1, new string('x', 90));
        using SelectionBench bench = new(call);
        bench.Selection.Select(StartOf(call), EndOf(call));

        bench.Selection.Width = 400;

        bench.Selection.Exists.ShouldBeFalse();
    }

    [Fact]
    public void Another_thread_lets_go_of_it()
    {
        AgentBlockRow row = Paragraph(1, "abc");
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        bench.Rows.Reset([]);

        bench.Selection.Exists.ShouldBeFalse();
    }

    [Fact]
    public async Task The_primary_selection_has_what_was_taken_once_and_not_all_of_the_thread()
    {
        AgentBlockRow row = Paragraph(1, "one two three");
        using SelectionBench bench = new(row);
        bench.Selection.Select(At(row, 0), At(row, 7));
        bench.Primary.Taken.ShouldBeEmpty("the button is still down");

        await bench.Selection.TakenAsync();
        bench.Primary.Taken.ShouldBe(["one two"]);
        bench.Said.ShouldBe(["2 words selected"]);

        await bench.Selection.SelectAllAsync();
        bench.Primary.Taken.Count.ShouldBe(1);
        bench.Said[^1].ShouldBe("3 words selected");
        bench.Copied.ShouldBeEmpty("only a copy writes the clipboard");
    }

    [Fact]
    public void Letting_go_clears_the_primary_selection_and_something_else_selected_only_lets_go()
    {
        AgentBlockRow row = Paragraph(1, "abc");
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        bench.Selection.LetGo();
        bench.Primary.Cleared.ShouldBe(1);

        bench.Selection.Select(StartOf(row), EndOf(row));
        bench.Primary.SomethingElseIsSelected();
        bench.Selection.Exists.ShouldBeFalse();
        bench.Primary.Cleared.ShouldBe(1, "what is there now isn't the thread's");
    }

    [Fact]
    public async Task A_copy_of_more_than_was_shown_says_so_for_a_while()
    {
        AgentBlockRow row = Paragraph(1, "a\nb\nc");
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));

        await bench.CopyAsync(isMoreThanShown: true);

        bench.Selection.Notice.ShouldBe("Copied 3 lines, more than the screen shows.");
        bench.Selection.NoticeWarns.ShouldBeFalse();
        bench.Said.ShouldBe(["Copied", bench.Selection.Notice]);
        bench.Time.Advance(ThreadSelection.NoticeStays);
        bench.Selection.HasNotice.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_copy_still_being_made_does_not_take_the_place_of_a_later_one(bool isTable)
    {
        AgentBlockRow row = Paragraph(1, "abc");
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        Task late;
        using (bench.Ui.Hold())
        {
            Task queued = bench.Ui.QueuedAsync();
            late = bench.Selection.CopyAsync(false);
            await queued;
            if (isTable)
            {
                bench.Selection.CopyTable(row, "a table");
            }
            else
            {
                bench.Selection.CopyInstead("a table");
            }
        }

        await late;
        bench.Copied.ShouldBe(["a table"]);
    }

    /// <summary>Feature 0047, DQ-367 and G-S17: "Copied" is there once the clipboard has the text, for a second and a half.</summary>
    [Fact]
    public void A_copied_table_says_so_for_a_moment()
    {
        AgentBlockRow one = Paragraph(1, "a"), other = Paragraph(2, "b");
        using SelectionBench bench = new(one, other);

        bench.Selection.CopyTable(one, "source one");
        (one.IsCopied, other.IsCopied).ShouldBe((true, false));
        bench.Time.Advance(ThreadSelection.CopiedStays - TimeSpan.FromMilliseconds(1));
        bench.Selection.CopyTable(other, "source two");
        (one.IsCopied, other.IsCopied).ShouldBe((false, true), "one at a time");
        bench.Time.Advance(ThreadSelection.CopiedStays - TimeSpan.FromMilliseconds(1));
        other.IsCopied.ShouldBeTrue("its time is its own");
        bench.Time.Advance(TimeSpan.FromMilliseconds(1));
        other.IsCopied.ShouldBeFalse();

        ThreadSelection.CopiedStays.ShouldBe(TimeSpan.FromSeconds(1.5));
        bench.Copied.ShouldBe(["source one", "source two"]);
        bench.Said.ShouldBe(["Copied", "Copied"]);
    }

    [Fact]
    public void A_table_that_was_not_copied_does_not_say_it_was()
    {
        AgentBlockRow table = Paragraph(1, "a");
        using SelectionBench bench = new(table);
        bench.Selection.MostCharacters = 6;
        bench.Selection.CopyTable(table, "source");
        table.IsCopied.ShouldBeTrue();

        bench.Selection.CopyTable(table, "sources");

        table.IsCopied.ShouldBeFalse();
        bench.Copied.ShouldBe(["source"]);
        bench.Said[^1].ShouldBe(SelectionSentences.TooLarge);
    }

    [Fact]
    public void A_table_the_clipboard_refuses_does_not_say_it_was_copied()
    {
        AgentBlockRow table = Paragraph(1, "a");
        using SelectionBench bench = new(table);
        bench.Clipboard.Throws = true;

        bench.Selection.CopyTable(table, Canary);

        table.IsCopied.ShouldBeFalse();
        bench.Said.ShouldBe([SelectionSentences.NotCopied]);
        bench.Failures.ShouldBe([nameof(InvalidOperationException)]);
    }

    /// <summary>The end of the first copy was on its way to the UI thread when the same table was copied again: the second has its own time.</summary>
    [Fact]
    public void A_table_copied_again_keeps_saying_so_when_the_first_ends()
    {
        AgentBlockRow table = Paragraph(1, "a");
        using SelectionBench bench = new(table);
        bench.Selection.CopyTable(table, "source");
        using (bench.Ui.Hold())
        {
            bench.Time.Advance(ThreadSelection.CopiedStays);
            bench.Selection.CopyTable(table, "source");
        }

        table.IsCopied.ShouldBeTrue();
        bench.Time.Advance(ThreadSelection.CopiedStays);
        table.IsCopied.ShouldBeFalse();
    }

    [Fact]
    public async Task Nothing_that_names_itself_holds_what_is_selected()
    {
        AgentBlockRow row = Paragraph(1, Canary);
        ToolCallRow call = Opened(2, Canary, Canary);
        using SelectionBench bench = new(row, call);
        bench.Selection.Select(StartOf(row), EndOf(call));
        await bench.CopyAsync(isMoreThanShown: true);
        await bench.Selection.TakenAsync();

        RowText text = row.TextAt(Width)!;
        object[] named =
        [
            bench.Selection, text, text.Parts[0], new SelectedRow(text, row.Selected!.Value, true), row.Selected.Value, StartOf(row), row, call,
            PlainText.Of([new SelectedRow(text, row.Selected.Value, true)])!, call.OutputRows[0], At(row, 3),
        ];
        named.Select(one => one.ToString()).ShouldAllBe(name => !name!.Contains(Canary));
        bench.Said.ShouldAllBe(said => !said.Contains(Canary));
        bench.Copied.Count.ShouldBe(1);
    }

    [Fact]
    public async Task All_of_a_thread_has_what_is_loaded_for_it()
    {
        AgentBlockRow row = Paragraph(3, "new");
        using SelectionBench bench = new(row);
        bench.Selection.LoadAll = () =>
        {
            if (bench.Rows.Count == 1)
            {
                bench.Rows.InsertRange(0, [Paragraph(1, "old")]);
            }

            return Task.FromResult(true);
        };

        await bench.Selection.SelectAllAsync();

        (await bench.CopyAsync()).ShouldBe("old\n\nnew");
        bench.Rows.Add(Paragraph(4, "later"));
        (await bench.CopyAsync()).ShouldBe("old\n\nnew");
    }

    /// <summary>A task nobody waits for: what fails in it is said, and the log has the exception's type alone (AC-8a).</summary>
    [Fact]
    public async Task A_copy_the_clipboard_refuses_says_so_and_logs_nothing_of_the_text()
    {
        AgentBlockRow row = Paragraph(1, Canary);
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        bench.Clipboard.Throws = true;

        (await bench.CopyAsync(isMoreThanShown: true)).ShouldBeNull();

        bench.Selection.Notice.ShouldBe("Couldn't copy. The clipboard is unchanged.");
        bench.Selection.NoticeWarns.ShouldBeTrue();
        bench.Said.ShouldBe([bench.Selection.Notice]);
        bench.Failures.ShouldBe([nameof(InvalidOperationException)]);
    }

    [Fact]
    public async Task A_copy_that_fails_while_its_text_is_put_together_says_so()
    {
        AgentBlockRow row = Paragraph(1, "abc");
        using SelectionBench bench = new(row);
        bench.Selection.LoadAll = () => throw new InvalidOperationException(Canary);
        await bench.Selection.SelectAllAsync();
        bench.Said.ShouldBeEmpty("how much is selected isn't known");

        (await bench.CopyAsync()).ShouldBeNull();

        bench.Said.ShouldBe(["Couldn't copy. The clipboard is unchanged."]);
        bench.Failures.ShouldBe([nameof(InvalidOperationException), nameof(InvalidOperationException)]);
    }

    [Fact]
    public async Task A_primary_selection_that_refuses_logs_nothing_of_the_text()
    {
        AgentBlockRow row = Paragraph(1, Canary);
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        bench.Primary.Throws = true;

        await bench.Selection.TakenAsync();

        bench.Failures.ShouldBe([nameof(InvalidOperationException)]);
        bench.Selection.Exists.ShouldBeTrue();
    }

    /// <summary>AC-4b: never a part of it, and never silence: as it is selected, and as it is copied.</summary>
    [Fact]
    public async Task More_than_can_be_copied_says_so_as_it_is_selected_and_as_it_is_copied()
    {
        AgentBlockRow row = Paragraph(1, "abcdefgh");
        using SelectionBench bench = new(most: 5, row);
        bench.Selection.Select(At(row, 0), At(row, 5));
        await bench.Selection.TakenAsync();
        bench.Primary.Taken.ShouldBe(["abcde"]);

        bench.Selection.Extend(At(row, 6));
        await bench.Selection.TakenAsync();

        bench.Selection.Notice.ShouldBe("That is more than 10 million characters, too much to copy. Select less of it.");
        bench.Selection.NoticeWarns.ShouldBeTrue();
        bench.Said.ShouldBe(["1 word selected", bench.Selection.Notice]);
        (bench.Primary.Taken.Count, bench.Primary.Cleared).ShouldBe((1, 1), "a middle press doesn't paste what was selected before");

        (await bench.CopyAsync()).ShouldBeNull();
        bench.Selection.Notice.ShouldBe("Not copied: that is more than 10 million characters. Select less of it.");
        bench.Said[^1].ShouldBe(bench.Selection.Notice);
        bench.Failures.ShouldBeEmpty();
    }

    /// <summary>AC-8: what was selected before the last change isn't the desktop's, nor is it said.</summary>
    [Fact]
    public async Task A_text_that_was_overtaken_is_not_taken()
    {
        AgentBlockRow row = Paragraph(1, "one two three");
        using SelectionBench bench = new(row);
        bench.Selection.Select(At(row, 0), At(row, 3));
        Task late;
        using (bench.Ui.Hold())
        {
            Task queued = bench.Ui.QueuedAsync();
            late = bench.Selection.TakenAsync();
            await queued;
            bench.Selection.Extend(At(row, 7));
        }

        await late;
        bench.Primary.Taken.ShouldBeEmpty();
        bench.Said.ShouldBeEmpty();

        await bench.Selection.TakenAsync();
        bench.Primary.Taken.ShouldBe(["one two"]);
    }

    /// <summary>AC-8 and PIA 0001: Ctrl+A never reaches the primary selection, also once Shift has changed it; what is selected by hand after it does.</summary>
    [Fact]
    public async Task What_began_as_all_of_the_thread_is_never_taken()
    {
        AgentBlockRow row = Paragraph(1, "one two three");
        using SelectionBench bench = new(row);
        await bench.Selection.SelectAllAsync();

        bench.Selection.Extend(At(row, 7));
        await bench.Selection.TakenAsync();
        bench.Selection.MoveNearer(At(row, 3));
        await bench.Selection.TakenAsync();

        bench.Primary.Taken.ShouldBeEmpty();
        bench.Said[^1].ShouldBe("1 word selected");

        bench.Selection.LetOthersGo();
        bench.Selection.Select(At(row, 4), At(row, 7));
        await bench.Selection.TakenAsync();
        bench.Primary.Taken.ShouldBe(["two"]);
    }

    /// <summary>AC-5: what a call draws among what is selected may not come, go or grow; its output may.</summary>
    [Theory]
    [InlineData("goes")]
    [InlineData("grows")]
    [InlineData("comes")]
    [InlineData("nothing")]
    public void A_line_of_a_call_that_comes_goes_or_grows_among_what_is_selected_lets_go_of_it(string what)
    {
        ToolCallItem before = Command(1, "ls", tail: "one\ntwo");
        ToolCallRow call = new(before, GroupPosition.Only);
        AgentBlockRow after = Paragraph(2, "after");
        using SelectionBench bench = new(call, after);
        bench.Selection.Select(StartOf(call), EndOf(after));

        call.Update(what switch
        {
            "goes" => before with { Tail = "one" },
            "grows" => before with { Tail = "one\ntwo and more" },
            "comes" => before with { Network = true },
            _ => before with { },
        });

        bench.Selection.Exists.ShouldBe(what == "nothing");
    }

    /// <summary>Code review of feature 0051: what the agent was told and what only the user is, in one selection.</summary>
    [Fact]
    public async Task It_runs_over_both_texts_of_an_opened_refusal()
    {
        ToolCallRow row = new(Command(1, "npm test", ToolCallStatus.Refused) with { Tail = "whole", Why = new WhyLines("One.", "Two."), Opened = new WhyOpened("What the agent was told.", "What it wasn't.") }, GroupPosition.Only);
        row.ToggleCommand.Execute(null);
        using SelectionBench bench = new(row);

        bench.Selection.Select(At(row, 5, CallTexts.Reason), At(row, 4, CallTexts.ReasonApart));

        (Drawn(row, CallTexts.Reason), Drawn(row, CallTexts.ReasonApart)).ShouldBe((new TextPart(5, 19), new TextPart(0, 4)));
        (await bench.CopyAsync()).ShouldBe("the agent was told.\nWhat");
    }

    [Fact]
    public void An_end_whose_letters_are_gone_lets_go_of_it()
    {
        ToolCallItem before = Command(1, "ls", tail: "building");
        ToolCallRow call = new(before, GroupPosition.Only);
        using SelectionBench bench = new(call);
        bench.Selection.Select(StartOf(call), At(call, 8, CallTexts.Tail));

        call.Update(before with { Tail = "bui" });

        bench.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>A line of output comes and goes, but one that says another thing now isn't what the user selected (AC-5): only a diff's header may change its words.</summary>
    [Fact]
    public void A_line_of_live_output_that_grows_among_what_is_selected_lets_go_of_it()
    {
        ToolCallRow call = Call(1, "build", ToolCallStatus.Running);
        call.ToggleCommand.Execute(null);
        call.ShowLive("one\ntw", null, 6);
        AgentBlockRow after = Paragraph(2, "after");
        using SelectionBench bench = new(call, after);
        bench.Selection.Select(StartOf(call), EndOf(after));

        call.ShowLive("one\ntwo and more", null, 16);

        bench.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>The notice is of the copy, not of what is selected: it stays for its time as the rows change, and goes with the next selection.</summary>
    [Fact]
    public async Task The_notice_stays_as_other_rows_change_and_goes_with_the_next_selection()
    {
        (AgentBlockRow one, AgentBlockRow two) = (Paragraph(1, "abcdef"), Paragraph(3, "ghijkl"));
        using SelectionBench bench = new(one, two, Paragraph(4, "last"));
        bench.Selection.Select(At(one, 0), At(two, 3));
        await bench.CopyAsync(isMoreThanShown: true);
        string notice = bench.Selection.Notice;
        notice.ShouldNotBeEmpty();

        bench.Rows.RemoveRange(2, 1);
        (bench.Selection.Exists, bench.Selection.Notice).ShouldBe((true, notice));

        bench.Selection.Select(At(one, 0), At(one, 3));
        bench.Selection.Notice.ShouldBeEmpty();
    }

    [Fact]
    public void An_output_that_closes_over_the_end_lets_go_of_it()
    {
        ToolCallRow call = Opened(1, "ls", "a", "b");
        using SelectionBench bench = new(call);
        bench.Selection.Select(StartOf(call), At(call, 1, call.FirstLinePart + 1));

        call.ToggleCommand.Execute(null);

        bench.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>AC-5: a row that leaves the thread, or gives way to another, was selected text: the selection doesn't close over it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_row_that_goes_from_among_what_is_selected_lets_go_of_it(bool isReplaced)
    {
        AgentBlockRow first = Paragraph(1, "one");
        using SelectionBench bench = new(first, Paragraph(2, "two"), Paragraph(3, "three"));
        bench.Selection.Select(StartOf(first), EndOf(bench.Rows[2]));

        if (isReplaced)
        {
            bench.Rows.Replace(1, Paragraph(9, "other"));
        }
        else
        {
            bench.Rows.RemoveRange(1, 1);
        }

        bench.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>DQ-463: it stays as long as the pointer is on it, and its whole time from when that leaves.</summary>
    [Fact]
    public async Task Pointing_at_a_notice_keeps_it()
    {
        AgentBlockRow row = Paragraph(1, "a\nb\nc");
        using SelectionBench bench = new(row);
        using CopyNoticeShown shown = new(bench);
        bench.Selection.Select(StartOf(row), EndOf(row));
        await bench.CopyAsync(isMoreThanShown: true);
        shown.Look.ShouldBe((true, bench.Selection.Notice, IconPaths.Info));

        bench.Selection.PointAtNotice(true);
        bench.Time.Advance(ThreadSelection.NoticeStays * 3);
        shown.Look.IsVisible.ShouldBeTrue();

        bench.Selection.PointAtNotice(false);
        bench.Time.Advance(ThreadSelection.NoticeStays - TimeSpan.FromSeconds(1));
        shown.Look.IsVisible.ShouldBeTrue();
        bench.Time.Advance(TimeSpan.FromSeconds(1));
        shown.Look.IsVisible.ShouldBeFalse();
    }

    /// <summary>One that went under the pointer, with another selection, leaves the next one its time.</summary>
    [Fact]
    public async Task A_notice_that_went_under_the_pointer_holds_no_other()
    {
        AgentBlockRow row = Paragraph(1, "a\nb\nc");
        using SelectionBench bench = new(row);
        using CopyNoticeShown shown = new(bench);
        bench.Selection.Select(StartOf(row), EndOf(row));
        await bench.CopyAsync(isMoreThanShown: true);
        bench.Selection.PointAtNotice(true);

        bench.Selection.Select(StartOf(row), At(row, 3));
        await bench.CopyAsync(isMoreThanShown: true);
        bench.Time.Advance(ThreadSelection.NoticeStays);

        shown.Look.IsVisible.ShouldBeFalse();
    }

    /// <summary>DQ-464: the triangle where nothing was copied, and the info mark where all was.</summary>
    [Fact]
    public async Task A_notice_of_a_copy_that_failed_has_the_triangle()
    {
        AgentBlockRow row = Paragraph(1, "a");
        using SelectionBench bench = new(row);
        using CopyNoticeShown shown = new(bench);
        bench.Clipboard.Throws = true;
        bench.Selection.Select(StartOf(row), EndOf(row));

        await bench.Selection.CopyAsync(isMoreThanShown: false);

        shown.Look.ShouldBe((true, SelectionSentences.NotCopied, IconPaths.Warn));
        shown.Notice.InputTransparent.ShouldBeFalse("it is pointed at");
    }

    private sealed class CopyNoticeShown : IDisposable
    {
        public CopyNoticeShown(SelectionBench bench)
        {
            PopoverHeightTests.Prepare();
            Notice = new CopyNotice { Selection = bench.Selection };
        }

        public CopyNotice Notice { get; }

        public (bool IsVisible, string Words, string? Mark) Look
        {
            get
            {
                IVisualTreeElement[] parts = [.. ((IVisualTreeElement)Notice).GetVisualTreeDescendants()];
                return (Notice.IsVisible, parts.OfType<Label>().Single().Text, Icon.GetData(parts.OfType<Microsoft.Maui.Controls.Shapes.Path>().Single()));
            }
        }

        public void Dispose() => Notice.Selection = null;
    }

    /// <summary>AC-4b: a notice is of the last copy, and stays its whole time from then.</summary>
    [Fact]
    public async Task A_notice_goes_with_the_next_selection_or_copy_and_begins_its_time_again()
    {
        AgentBlockRow row = Paragraph(1, "a\nb\nc");
        using SelectionBench bench = new(row);
        bench.Selection.Select(StartOf(row), EndOf(row));
        await bench.CopyAsync(isMoreThanShown: true);
        bench.Time.Advance(ThreadSelection.NoticeStays - TimeSpan.FromSeconds(1));

        await bench.CopyAsync(isMoreThanShown: true);
        bench.Time.Advance(TimeSpan.FromSeconds(2));
        bench.Selection.HasNotice.ShouldBeTrue();

        await bench.CopyAsync(isMoreThanShown: false);
        bench.Selection.HasNotice.ShouldBeFalse("all of that was on the screen");

        await bench.CopyAsync(isMoreThanShown: true);
        bench.Selection.Extend(At(row, 1));
        bench.Selection.HasNotice.ShouldBeFalse("it is another selection");
    }

    /// <summary>After Select all the ends are a whole row's, and a press with Shift still moves the nearer one.</summary>
    [Fact]
    public async Task The_nearer_end_is_found_also_after_Select_all()
    {
        UserMessageRow[] rows = [.. Enumerable.Range(1, 9).Select(seq => new UserMessageRow(seq, "0123456789"))];
        using SelectionBench one = new(new UserMessageRow(1, "0123456789"));
        await one.Selection.SelectAllAsync();
        one.Selection.MoveNearer(At(one.Rows[0], 7));
        (await one.CopyAsync()).ShouldBe("0123456");

        using SelectionBench many = new([.. rows]);
        await many.Selection.SelectAllAsync();
        many.Selection.MoveNearer(At(rows[0], 7));
        Drawn(rows[0]).ShouldBe(new TextPart(7, 3));
        Drawn(rows[8]).ShouldBe(new TextPart(0, 10));

        await many.Selection.SelectAllAsync();
        many.Selection.MoveNearer(At(rows[8], 7));
        Drawn(rows[0]).ShouldBe(new TextPart(0, 10));
        Drawn(rows[8]).ShouldBe(new TextPart(0, 7));
    }

    /// <summary>A file can have a hundred thousand lines: the UI thread asks none of them for its text, which never changes.</summary>
    [Fact]
    public async Task The_texts_that_never_change_are_put_together_off_the_UI_thread()
    {
        using ThreadLocal<bool> isCalling = new();
        int asked = 0;
        VirtualRows<TextRow> rows = new();
        rows.AddRange([new Fixed("one", Ask), new Fixed("two", Ask), new Fixed("three", Ask)]);
        ClipboardDouble clipboard = new();
        using ThreadSelection selection = new(rows, new TestDispatcher(), TimeProvider.System, clipboard);

        await Call(selection.SelectAllAsync);
        await Call(() => selection.CopyAsync(isMoreThanShown: false));

        clipboard.Copied.ShouldBe(["one\ntwo\nthree"]);
        asked.ShouldBe(6);

        // What runs before the first wait is what the UI thread does.
        Task Call(Func<Task> what)
        {
            isCalling.Value = true;
            Task made = what();
            isCalling.Value = false;
            return made;
        }

        void Ask()
        {
            isCalling.Value.ShouldBeFalse();
            Interlocked.Increment(ref asked);
        }
    }

    private sealed class Fixed(string text, Action ask) : TextRow
    {
        internal override bool HasText => true;

        internal override RowText? TextAt(double width)
        {
            ask();
            return LineTexts.Of(text);
        }
    }
}
