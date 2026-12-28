using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;
using static Saffron.UI.Tests.Selecting.SelectionBench;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0048, AC-2, AC-4b, AC-6 and AC-6a: what the pointer and the keys do, over the thread's own rows in its own list.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class ThreadSelectorTests : IDisposable
{
    private const double High = 900;

    public void Dispose()
    {
        KeyboardStop.Reset();
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.HolderInPlatform = null;
        KeyboardFocus.MoveFromInPlatform = null;
    }

    private static UserMessageItem Message(long seq, string text) => new(seq, text);

    private static TextBlock TableOf(int columns)
    {
        string[] names = [.. Enumerable.Range(1, columns).Select(column => $"a column with a long name {column}")];
        return new TextBlock(TextBlockKind.Table, [new TextSpan("source")])
        {
            Table = new([.. names.Select(_ => ColumnAlignment.None)], [.. names.Select(name => new TableCell([new TextSpan(name)]))], [[.. names.Select(name => new TableCell([new TextSpan("cell of " + name)]))]]),
        };
    }

    private static ApprovalCard Card(long seq) => new(seq, CallSeq: seq - 1, "Bash", ToolKind.Command, "npm install", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, OfferLabel: null, 0);

    [Fact]
    public async Task A_drag_selects_from_letter_to_letter_over_rows()
    {
        using ShownThread thread = new(High, Message(1, "first message"), Command(2, "npm test"), Message(3, "second message"));

        thread.Press(thread.PointOf(0, 6)).ShouldBe(TextPress.MayBecome);
        thread.Move(thread.PointOf(2, 6)).ShouldBeTrue();
        thread.Primary.Taken.ShouldBeEmpty("the button is still down");
        await thread.ReleaseAsync();

        const string text = "message\n\nBash  npm test  done\n\nsecond";
        thread.Primary.Taken.ShouldBe([text]);
        (await thread.CopyAsync()).ShouldBe(text);
        thread.Said.ShouldContain("6 words selected");
        thread.Said.ShouldContain("Copied");
        thread.Selection.HasNotice.ShouldBeFalse("all of it is on the screen");
    }

    [Fact]
    public async Task A_press_within_eight_pixels_selects_nothing_and_is_left_to_what_it_is_on()
    {
        using ShownThread thread = new(High, Message(1, "first message"));
        Point at = thread.PointOf(0, 3);

        thread.Press(at).ShouldBe(TextPress.MayBecome);
        thread.Move(new Point(at.X + 8, at.Y - 8)).ShouldBeFalse();
        await thread.ReleaseAsync();

        thread.Selection.Exists.ShouldBeFalse();
        thread.Primary.Taken.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_press_on_text_lets_go_and_Shift_with_a_press_moves_the_nearer_end()
    {
        using ShownThread thread = new(High, Message(1, "0123456789"));
        await thread.DragAsync(thread.PointOf(0, 2), thread.PointOf(0, 6));

        thread.Press(thread.PointOf(0, 9), shift: true).ShouldBe(TextPress.Selects);
        await thread.ReleaseAsync();
        thread.Primary.Taken.ShouldBe(["2345", "2345678"]);

        thread.Press(thread.PointOf(0, 1));
        thread.Selection.Exists.ShouldBeFalse();
        thread.Primary.Cleared.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task A_double_press_takes_the_word_and_leaves_the_commands_row_as_it_was()
    {
        using ShownThread thread = new(High, Command(1, "cat src/a/b.ts --all"));
        ToolCallRow row = (ToolCallRow)thread.Row(0);
        Point at = thread.PointOf(0, 7, CallTexts.Target);

        thread.Press(at).ShouldBe(TextPress.MayBecome);
        await thread.ReleaseAsync();
        thread.Do(() => row.ToggleCommand.Execute(null));
        row.IsOpen.ShouldBeTrue("the first press is the row's, as ever");

        thread.Press(at, count: 2).ShouldBe(TextPress.Selects);
        row.IsOpen.ShouldBeFalse();
        await thread.ReleaseAsync();
        thread.Primary.Taken.ShouldBe(["src/a/b.ts"]);

        thread.Press(at, count: 3).ShouldBe(TextPress.Selects);
        await thread.ReleaseAsync();
        thread.Primary.Taken[^1].ShouldBe("Bash  cat src/a/b.ts --all  done");
        row.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task A_drag_after_a_double_press_goes_on_by_words_both_ways()
    {
        using ShownThread thread = new(High, Message(1, "one two three four"));

        thread.Press(thread.PointOf(0, 9), count: 2);
        thread.Move(thread.PointOf(0, 5));
        await thread.ReleaseAsync();
        thread.Primary.Taken[^1].ShouldBe("two three");

        thread.Press(thread.PointOf(0, 5), count: 2);
        thread.Move(thread.PointOf(0, 15));
        await thread.ReleaseAsync();
        thread.Primary.Taken[^1].ShouldBe("two three four");
    }

    [Fact]
    public async Task A_triple_press_takes_a_line_of_the_users_message()
    {
        using ShownThread thread = new(High, Message(1, "one\ntwo words\nthree"));

        thread.Press(thread.PointOf(0, 6), count: 3);
        await thread.ReleaseAsync();

        thread.Primary.Taken.ShouldBe(["two words"]);
    }

    [Fact]
    public void A_drag_that_begins_on_a_commands_row_is_taken_from_it_and_one_that_begins_on_a_button_of_its_own_is_not_a_selection()
    {
        using ShownThread thread = new(High, Command(1, "npm run build", ToolCallStatus.Running) with { Run = new CommandRun("npm run build", CommandState.Running, null, CommandActor.Agent, null) }, Message(2, "text"));
        thread.Press(thread.PointOf(0, 1, CallTexts.Target)).ShouldBe(TextPress.MayBecome);
        thread.Move(thread.PointOf(1, 2)).ShouldBeTrue();
        ((ToolCallRow)thread.Row(0)).IsOpen.ShouldBeFalse();
        thread.Break();

        ContentButton button = ((IVisualTreeElement)thread.ViewOf(0)).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(one => one.IsVisible && Saffron.UI.Design.DesignId.GetId(one) == TranscriptRowTemplate.OpenInTerminalId);
        Rect at = new TextOnScreen(thread.List).BoundsOf(button);
        thread.Press(at.Center).ShouldBe(TextPress.Passed);
        thread.Move(new Point(at.Center.X, at.Center.Y + 60)).ShouldBeFalse();
    }

    /// <summary>A link's stop for the keyboard lies over its letters and lets the pointer through (found in the real window).</summary>
    [Fact]
    public async Task A_drag_that_begins_on_a_link_selects_its_letters()
    {
        TextLink link = new("https://example.test/a", "example.test");
        using ShownThread thread = new(High, new AgentMessageItem(1, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("see "), new TextSpan("this one", Link: link), new TextSpan(" now")])], IsStreaming: false, WasInterrupted: false));

        thread.Press(thread.PointOf(0, 6)).ShouldBe(TextPress.MayBecome);
        thread.Move(thread.PointOf(0, 14)).ShouldBeTrue();
        await thread.ReleaseAsync();

        (await thread.CopyAsync()).ShouldBe("is one n");
    }

    /// <summary>Found in the real window: the first frame came so soon that the thread had less than a pixel to go, and it stopped for good.</summary>
    [Fact]
    public void A_frame_that_comes_too_soon_to_move_a_pixel_is_not_the_end_of_the_way()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 60).Select(seq => Message(seq, "message " + seq))]);
        thread.Harness.Keyboard.FramePassed = () => thread.Harness.Time.Advance(TimeSpan.FromMilliseconds(1));
        double end = thread.List.ScrollY;
        thread.Press(thread.PointOf(59, 0));
        thread.Move(new Point(0, -10));

        for (int frame = 0; frame < 20; frame++)
        {
            thread.Frame().ShouldBeTrue("the next frame is waited for");
        }

        thread.List.ScrollY.ShouldBeLessThan(end - 3);
        thread.Break();
    }

    /// <summary>AC-11: a press on a card's text is where a selection begins, and its buttons are its own.</summary>
    [Fact]
    public async Task A_selection_goes_from_a_message_into_a_card_and_back()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 6));

        await thread.DragAsync(thread.PointOf(0, 2), thread.PointOf(1, 9));
        string title = thread.Selection.TextOf(thread.Row(1))!.Parts[0].Text;
        (await thread.CopyAsync()).ShouldBe("fore\n\n" + title[..9]);

        await thread.DragAsync(thread.PointOf(1, 9), thread.PointOf(0, 2));
        (await thread.CopyAsync()).ShouldBe("fore\n\n" + title[..9]);
    }

    /// <summary>AC-9: down over 200 rows and up again; nothing is missing and nothing is twice.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_drag_past_the_edge_scrolls_and_takes_every_row(bool down)
    {
        string[] texts = [.. Enumerable.Range(1, 200).Select(number => $"message number {number}")];
        using ShownThread thread = new(400, [.. texts.Select((text, index) => Message(index + 1, text))]);
        thread.Do(() => thread.ScrollTo(down ? 0 : thread.List.Extent));
        thread.Settle();
        int first = down ? 0 : 199;

        thread.Press(thread.PointOf(first, down ? 0 : texts[199].Length));
        double before = thread.List.ScrollY;
        thread.Move(new Point(down ? ShownThread.Width : 0, down ? 700 : -300)).ShouldBeTrue();
        thread.Frame();
        thread.Frame();
        thread.List.ScrollY.ShouldNotBe(before);
        thread.Settle();
        await thread.ReleaseAsync();

        (await thread.CopyAsync()).ShouldBe(string.Join("\n\n", texts));
        thread.Selection.Notice.ShouldBe("Copied 399 lines, more than the screen shows.");
    }

    [Fact]
    public async Task While_the_button_is_down_the_thread_does_not_follow_its_end_and_afterwards_it_does()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 30).Select(seq => Message(seq, "message " + seq))]);
        double end = thread.List.ScrollY;
        thread.Press(thread.PointOf(28, 0));
        thread.Move(thread.PointOf(28, 5));

        thread.Apply(new ItemsAppended([Message(31, "new\nand\nhigh")]));
        thread.Settle();
        thread.List.ScrollY.ShouldBe(end);

        await thread.ReleaseAsync();
        thread.Settle();
        thread.List.ScrollY.ShouldBeGreaterThan(end);
        thread.Selection.Exists.ShouldBeTrue();
    }

    [Fact]
    public async Task A_drag_that_begins_in_an_opened_output_stays_in_it_and_scrolls_it()
    {
        using ShownThread thread = new(High, Command(1, "build", ToolCallStatus.Running), Message(2, "after"));
        ToolCallRow row = (ToolCallRow)thread.Row(0);
        string[] lines = [.. Enumerable.Range(1, 100).Select(line => "line " + line)];
        thread.Apply(new ToolOutputChanged(1, string.Join('\n', lines)));
        thread.Open(0);
        thread.Output!.ScrollY.ShouldBeGreaterThan(0, "it shows its end");
        thread.Do(() => ((IScrollViewController)thread.Output).SetScrolledPosition(0, 0));
        thread.Settle();
        double before = thread.List.ScrollY;

        thread.Press(thread.PointOf(0, 0, row.FirstLinePart)).ShouldBe(TextPress.MayBecome);
        thread.Move(new Point(ShownThread.Width, 2_000)).ShouldBeTrue();
        thread.Settle();
        await thread.ReleaseAsync();

        thread.List.ScrollY.ShouldBe(before);
        (await thread.CopyAsync()).ShouldBe(string.Join('\n', lines));
        thread.Selection.HasNotice.ShouldBeTrue();
    }

    [Fact]
    public async Task A_drag_that_begins_in_a_wide_table_stays_in_it_and_scrolls_it_sideways()
    {
        string[] names = [.. Enumerable.Range(1, 12).Select(column => $"a column with a long name {column}")];
        using ShownThread thread = new(High, new AgentMessageItem(1, [TableOf(12)], IsStreaming: false, WasInterrupted: false), Message(2, "under it"));
        ScrollView scroller = ((IVisualTreeElement)thread.ViewOf(0)).GetVisualTreeDescendants().OfType<ScrollView>().First();
        ((IScrollViewController)scroller).ScrollToRequested += (_, args) => ((IScrollViewController)scroller).SetScrolledPosition(args.ScrollX, 0);

        thread.Press(thread.PointOf(0, 2)).ShouldBe(TextPress.MayBecome);
        thread.Move(new Point(ShownThread.Width + 200, thread.PointOf(1, 0).Y)).ShouldBeTrue();
        thread.Settle();
        await thread.ReleaseAsync();

        scroller.ScrollX.ShouldBeGreaterThan(0);
        thread.Row(1).Selected.ShouldBeNull();
        (await thread.CopyAsync()).ShouldBe(string.Join('\t', names)[2..] + "\n" + string.Join('\t', names.Select(name => "cell of " + name)));
    }

    [Fact]
    public async Task Keys_move_the_end_that_was_moved_last_and_write_the_primary_selection_once()
    {
        using ShownThread thread = new(High, Message(1, "abcdef\nghijkl"), Message(2, "mnopqr"));
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeFalse("they start nothing");
        await thread.DragAsync(thread.PointOf(0, 1), thread.PointOf(0, 4));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Down).ShouldBeTrue();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Down).ShouldBeTrue();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Left).ShouldBeTrue();
        thread.Primary.Taken.ShouldBe(["bcd"]);
        int said = thread.Said.Count;
        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        await thread.Harness.Ui.Until(() => thread.Said.Count > said);

        thread.Primary.Taken.ShouldBe(["bcd", "bcdef\nghijkl\n\nmnop"]);
        thread.Key(KeyModifiers.Shift, KeyboardStop.Up);
        thread.Key(KeyModifiers.Shift, KeyboardStop.Up);
        (await thread.CopyAsync()).ShouldBe("bcd");
    }

    // ---- One height for all that is selected in a line (feature 0047, DQ-466; the platform draws it) ----

    /// <summary>Which of a row's parts each part of it is told stand in its line.</summary>
    [Fact]
    public void Labels_that_stand_beside_each_other_know_their_line()
    {
        using ShownThread thread = new(High, Command(1, "npm test"), new CommitItem(2, "a1b2c3d", "Say why", "main", WithoutReview: true, ChangedByHooks: true, DateTimeOffset.UnixEpoch));

        LineOf(0, CallTexts.Status).ShouldBe([CallTexts.Name, CallTexts.Target]);
        LineOf(0, CallTexts.Target).ShouldBe([CallTexts.Name, CallTexts.Target]);
        LineOf(1, DividerTexts.Words).Count.ShouldBeGreaterThan(2);
        LineOf(1, DividerTexts.Words).ShouldBe(LineOf(1, DividerTexts.Time));
        LineOf(1, DividerTexts.Words).ShouldNotContain(DividerTexts.Note, "it is under them");

        List<int> LineOf(int row, int part)
        {
            PartLabel[] texts = [.. ((IDrawsSelection)thread.ViewOf(row)).Texts];
            return [.. texts.Single(text => text.Part == part).Label.InItsLine.Select(label => texts.Single(text => ReferenceEquals(text.Label, label)).Part)];
        }
    }

    // ---- The keyboard on a paragraph (feature 0047, DQ-467; infosec H-S21, H-S22) ----

    /// <summary>The keyboard is on the paragraph that draws a row's part, as on any stop: the row's view and the list have it in them.</summary>
    private static void FocusOn(ShownThread thread, VisualElement on) => KeyboardFocus.IsInPlatform = view =>
    {
        for (Element? at = on; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, view))
            {
                return true;
            }
        }

        return false;
    };

    private static SelectableLabel ParagraphOf(ShownThread thread, int row) => ((IDrawsSelection)thread.ViewOf(row)).Texts.First().Label;

    [Theory]
    [InlineData(KeyboardStop.Right, "f")]
    [InlineData(KeyboardStop.Down, "first line\n")]
    [InlineData(KeyboardStop.End, "first line\nand the second")]
    [InlineData(KeyboardStop.Left, "")]
    [InlineData(KeyboardStop.Up, "")]
    public async Task Shift_with_a_key_begins_a_selection_in_the_paragraph_that_has_the_keyboard(string key, string taken)
    {
        using ShownThread thread = new(High, Message(1, "before"), Message(2, "first line\nand the second"), Message(3, "after"));
        FocusOn(thread, ParagraphOf(thread, 1));

        thread.Key(KeyModifiers.Shift, key).ShouldBeTrue();

        (thread.Selection.Exists, thread.List.IsSelecting).ShouldBe((taken.Length > 0, taken.Length > 0));
        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        thread.List.IsSelecting.ShouldBeFalse();
        if (taken.Length > 0)
        {
            await thread.Selection.Taking;
            thread.Primary.Taken.ShouldBe([taken]);
            (await thread.CopyAsync()).ShouldBe(taken);
        }
    }

    [Fact]
    public async Task Down_on_a_paragraph_of_one_line_takes_that_line_and_goes_on_from_there()
    {
        using ShownThread thread = new(High, Message(1, "one"), Message(2, "two"));
        FocusOn(thread, ParagraphOf(thread, 0));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Down).ShouldBeTrue();
        (await thread.CopyAsync()).ShouldBe("one");
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        (await thread.CopyAsync()).ShouldBe("one\n\nt");
    }

    /// <summary>
    /// Down and Up go a line at a time, in a text of several lines too: a letter is lower than its line, so just beside it is no other line yet, and a label can have a few pixels
    /// under its last (seen in GTK). <c>-</c> stands for Down and <c>^</c> for Up, <c>$</c> for End and <c>></c> for Right.
    /// </summary>
    [Theory]
    [InlineData("two lines\nof a message", "-", "two lines\n")]
    [InlineData("two lines\nof a message", "--", "two lines\nof a message")]
    [InlineData("two lines\nof a message", "$^", "two lines")]
    [InlineData("two lines\nof a message", "$^^", "two lines")]
    [InlineData("two lines\nof a message", "$-", "two lines\nof a message\n\nafter")]
    [InlineData("two lines\nof a message", "-->", "two lines\nof a message\n\na")]
    [InlineData("two lines\nof a message", "$^^-", "two lines\nof a message")]
    [InlineData("a long one\nshort\nanother one", ">>>>>>>>--^", "a long one\nshort")]
    [InlineData("one", "-", "one")]
    [InlineData("one", "->", "one")]
    [InlineData("one\n\nthree", "--", "one\n\n")]
    [InlineData("oneₓₓ\ntwoₓₓ", ">>>-", "oneₓₓ\ntwo")]
    [InlineData("oneₓₓ\ntwoₓₓ", ">>>-^", "one")]
    [InlineData("oneₓₓ\ntwoₓₓ", ">>>>-", "oneₓₓ\ntwoₓ")]
    [InlineData("ₓₓ", "-", "ₓₓ")]
    [InlineData("ₓₓ one", ">-", "ₓₓ one")]
    public async Task Down_and_up_go_by_the_line(string text, string keys, string taken)
    {
        foreach (double under in new[] { 0d, 4 })
        {
            using ShownThread thread = new(High, Message(1, text), Message(2, "after"));
            SelectableLabel paragraph = ParagraphOf(thread, 0);
            FocusOn(thread, paragraph);
            thread.Do(() => ((IView)paragraph).Arrange(paragraph.Frame with { Height = paragraph.Frame.Height + under }));

            Take(thread, keys);

            await ShouldHaveAsync(thread, taken, $"{under} under it");
        }
    }

    /// <summary>A line that the label breaks itself: where one ends the next begins, and the place between them is drawn on the next.</summary>
    [Theory]
    [InlineData("-", 40)]
    [InlineData("--", 80)]
    [InlineData("$^", 75)]
    [InlineData("$^^", 35)]
    [InlineData(">>>>>-^", 5)]
    public async Task Down_and_up_go_by_the_line_where_the_label_breaks_it(string keys, int letters)
    {
        string text = string.Concat(Enumerable.Range(0, 115).Select(letter => (char)('a' + (letter % 26))));
        using ShownThread thread = new(High, Message(1, text), Message(2, "after"));
        SelectableLabel paragraph = ParagraphOf(thread, 0);
        FocusOn(thread, paragraph);
        thread.Do(() => ((IView)paragraph).Arrange(paragraph.Frame with { Width = 40 * LaidOut.CharacterWidth, Height = 3 * LaidOut.LineHeight }));

        Take(thread, keys);

        await ShouldHaveAsync(thread, text[..letters], keys);
    }

    /// <summary>From past the end of a line that the label breaks, a line at a time all the same: none is passed over and none keeps the end.</summary>
    [Fact]
    public void A_line_shorter_than_the_column_is_neither_passed_over_nor_where_it_stops()
    {
        const string text = "0123456789\nabcdefghij";
        using ShownThread thread = new(High, Message(1, "a line that is much longer than those"), Message(2, text));
        SelectableLabel paragraph = ParagraphOf(thread, 1);
        thread.Do(() => ((IView)paragraph).Arrange(paragraph.Frame with { Width = 5 * LaidOut.CharacterWidth, Height = 4 * LaidOut.LineHeight }));
        thread.Do(() => thread.Selection.Select(At(thread.Row(0), 0), At(thread.Row(0), 36)));

        List<int> ends = [];
        foreach (string key in new[] { KeyboardStop.Down, KeyboardStop.Down, KeyboardStop.Down, KeyboardStop.Down, KeyboardStop.Up, KeyboardStop.Up, KeyboardStop.Up, KeyboardStop.Up })
        {
            thread.Key(KeyModifiers.Shift, key).ShouldBeTrue();
            ends.Add(thread.Selection.Moving!.Value.Place.Letter);
        }

        ends.ShouldBe([4, 10, 15, 21, 15, 10, 4, 36]);
        thread.Selection.Moving!.Value.Row.ShouldBe(thread.Row(0));
    }

    [Fact]
    public void An_empty_paragraph_has_nothing_to_take()
    {
        using ShownThread thread = new(High, new AgentMessageItem(1, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(string.Empty)])], IsStreaming: false, WasInterrupted: false), Message(2, "after"));
        if (thread.List.RealisedViewAt(0) is IDrawsSelection { Texts: var texts } && texts.FirstOrDefault() is { } empty)
        {
            FocusOn(thread, empty.Label);
        }

        foreach (string key in new[] { KeyboardStop.Right, KeyboardStop.Down, KeyboardStop.End })
        {
            thread.Key(KeyModifiers.Shift, key);
            thread.Do(thread.Harness.Keyboard.ReleaseShift);
            (thread.Selection.Exists, thread.List.IsSelecting).ShouldBe((false, false));
        }
    }

    private static void Take(ShownThread thread, string keys)
    {
        foreach (char key in keys)
        {
            thread.Key(KeyModifiers.Shift, key switch { '-' => KeyboardStop.Down, '^' => KeyboardStop.Up, '$' => KeyboardStop.End, _ => KeyboardStop.Right }).ShouldBeTrue();
        }
    }

    private static async Task ShouldHaveAsync(ShownThread thread, string taken, string why)
    {
        thread.Selection.Exists.ShouldBe(taken.Length > 0, why);
        if (taken.Length > 0)
        {
            (await thread.CopyAsync()).ShouldBe(taken, why);
        }
    }

    /// <summary>Brought back to nothing with Shift still down, it goes on from where it began, not from the paragraph's first letter.</summary>
    [Fact]
    public async Task One_that_the_keys_bring_back_to_nothing_goes_on_from_there()
    {
        using ShownThread thread = new(High, Message(1, "abcdef"));
        FocusOn(thread, ParagraphOf(thread, 0));
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        thread.Do(() => thread.Selection.Select(At(thread.Row(0), 3), At(thread.Row(0), 4)));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Left).ShouldBeTrue();
        thread.Selection.Exists.ShouldBeFalse();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Left).ShouldBeTrue();

        (await thread.CopyAsync()).ShouldBe("c");
    }

    /// <summary>H-S21: on a call, a link in a paragraph, a table's words or a box that scrolls, under a dialog or a menu, or on nothing at all, the key does what it did before.</summary>
    [Theory]
    [InlineData("a call")]
    [InlineData("a link")]
    [InlineData("a table's words")]
    [InlineData("a table that scrolls")]
    [InlineData("a box that scrolls")]
    [InlineData("nothing")]
    [InlineData("a menu is open")]
    [InlineData("a dialog is open")]
    [InlineData("a field")]
    public void Shift_with_a_key_begins_nothing_anywhere_else(string where)
    {
        TextSpan link = new("a link", Link: new TextLink("https://a.test/", "a.test"));
        using ShownThread thread = new(High, new AgentMessageItem(1, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("text with "), link])], IsStreaming: false, WasInterrupted: false), Command(2, "ls"),
            new AgentMessageItem(3, [TableOf(2)], IsStreaming: false, WasInterrupted: false), new AgentMessageItem(4, [TableOf(12)], IsStreaming: false, WasInterrupted: false));
        IVisualTreeElement reply = (IVisualTreeElement)thread.ViewOf(0);
        try
        {
            switch (where)
            {
                case "a call":
                    FocusOn(thread, ((IDrawsSelection)thread.ViewOf(1)).Texts.First().Label);
                    break;
                case "a link":
                    FocusOn(thread, reply.GetVisualTreeDescendants().OfType<ContentButton>().First());
                    break;
                case "a table's words":
                    FocusOn(thread, ((IDrawsSelection)thread.ViewOf(2)).Texts.First().Label);
                    break;
                case "a table that scrolls":
                    ((IDrawsSelection)thread.ViewOf(3)).Boxes.ShouldHaveSingleItem().Scrolls.ShouldBeTrue();
                    FocusOn(thread, ((IVisualTreeElement)thread.ViewOf(3)).GetVisualTreeDescendants().OfType<ReplyTableFrame>().Single());
                    break;
                case "a box that scrolls":
                    thread.Apply(new RoundsCardChanged(new RoundsCard(50, 2, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText(string.Join('\n', Enumerable.Range(1, 80)), []) }));
                    thread.Settle();
                    ReadBox said = ((IVisualTreeElement)thread.ViewOf(4)).GetVisualTreeDescendants().OfType<ReadBox>().Single();
                    said.IsScrolling.ShouldBeTrue();
                    FocusOn(thread, said.Body);
                    break;
                case "nothing":
                    KeyboardFocus.IsInPlatform = static _ => false;
                    break;
                case "a menu is open":
                    FocusOn(thread, ParagraphOf(thread, 0));
                    thread.Do(() => thread.Thread.ToggleMoreMenuCommand.Execute(null));
                    break;
                case "a dialog is open":
                    FocusOn(thread, ParagraphOf(thread, 0));
                    thread.Do(() => _ = thread.Harness.Dialogs.ShowAsync(new DialogRequest("Delete?", [], [], [new("Cancel", DialogButtonKind.Ghost), new("Delete", DialogButtonKind.Danger)], 0, 0)));
                    break;
                default:
                    FocusOn(thread, ParagraphOf(thread, 0));
                    KeyboardFocus.IsInTextInPlatform = static () => true;
                    break;
            }

            foreach (string key in new[] { KeyboardStop.Right, KeyboardStop.Down, KeyboardStop.End, KeyboardStop.Left, KeyboardStop.Up })
            {
                thread.Key(KeyModifiers.Shift, key).ShouldBeFalse(key);
            }

            (thread.Selection.Exists, thread.List.IsSelecting).ShouldBe((false, false));
        }
        finally
        {
            KeyboardFocus.IsInTextInPlatform = null;
        }
    }

    /// <summary>H-S22: with a card in view, Shift held with a paragraph's selection lets nobody read or answer it, and the wait begins anew after it.</summary>
    [Theory]
    [InlineData(KeyboardStop.Right)]
    [InlineData(KeyboardStop.Down)]
    [InlineData(KeyboardStop.End)]
    public void A_selection_that_a_key_begins_reads_and_answers_no_card(string key)
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
        FocusOn(thread, ParagraphOf(thread, 0));

        thread.Key(KeyModifiers.Shift, key).ShouldBeTrue();
        thread.Settle();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        thread.Harness.TakesPress(() => card.AcceptsPointerPress()).ShouldBe((false, false));

        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        thread.Settle();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse("the wait begins anew");
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    // ---- Tab after a press (DQ-468) ----

    [Theory]
    [InlineData(KeyModifiers.None, false)]
    [InlineData(KeyModifiers.Shift, true)]
    public void Tab_goes_on_from_the_text_that_was_pressed_once(KeyModifiers modifiers, bool isBack)
    {
        List<(VisualElement From, bool IsBack)> moved = [];
        KeyboardFocus.MoveFromInPlatform = (from, back) => { moved.Add((from, back)); return true; };
        KeyboardFocus.HolderInPlatform = static () => null;
        using ShownThread thread = new(High, Message(1, "one"), Command(2, "npm test"), Message(3, "three"));
        thread.Key(modifiers, KeyNames.Tab).ShouldBeFalse("nothing was pressed");
        SelectableLabel pressed = ((IDrawsSelection)thread.ViewOf(1)).Texts.Single(text => text.Part == CallTexts.Target).Label;

        thread.Press(thread.PointOf(1, 2, CallTexts.Target));
        thread.Break();
        thread.Key(modifiers, KeyNames.Tab).ShouldBeTrue();

        moved.ShouldBe([(pressed, isBack)]);
        thread.Key(modifiers, KeyNames.Tab).ShouldBeFalse("it goes on from what has the keyboard now");
    }

    [Theory]
    [InlineData("something else has the keyboard since")]
    [InlineData("a press beside the text since")]
    [InlineData("the row is gone")]
    [InlineData("a menu is open")]
    [InlineData("the thread was left")]
    public void Tab_goes_its_own_way_when_the_press_is_not_where_the_user_is(string why)
    {
        object? holder = null;
        KeyboardFocus.MoveFromInPlatform = static (_, _) => true;
        KeyboardFocus.HolderInPlatform = () => holder;
        using ShownThread thread = new(High, Message(1, "one"), Message(2, "two"));
        thread.Press(thread.PointOf(1, 2));
        thread.Break();
        switch (why)
        {
            case "something else has the keyboard since":
                holder = new object();
                break;
            case "a press beside the text since":
                thread.Press(new Point(10, High - 5));
                thread.Break();
                break;
            case "the row is gone":
                thread.Apply(new ThreadReset(new ThreadSnapshot(new ThreadHeader(thread.Thread.Id, "Thread", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false), [Message(9, "another")], 1, HasOlder: false, new ComposerState(SendBlock.None, []))));
                thread.Settle();
                break;
            case "a menu is open":
                thread.Do(() => thread.Thread.ToggleMoreMenuCommand.Execute(null));
                break;
            default:
                thread.Leave();
                break;
        }

        thread.Key(KeyModifiers.None, KeyNames.Tab).ShouldBeFalse();
    }

    [Fact]
    public async Task Escape_only_lets_go_and_held_does_nothing_more()
    {
        using ShownThread thread = new(High, Message(1, "text"));
        int others = 0;
        using IDisposable other = thread.Harness.Keyboard.Register(new KeyChord(KeyModifiers.None, KeyNames.Escape), () => ++others > 0);
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));

        thread.Key(KeyModifiers.None, KeyNames.Escape);
        (thread.Selection.Exists, others).ShouldBe((false, 0));
        thread.Harness.Keyboard.IsRepeat = true;
        thread.Key(KeyModifiers.None, KeyNames.Escape);
        others.ShouldBe(0);
        thread.Harness.Keyboard.IsRepeat = false;
        thread.Key(KeyModifiers.None, KeyNames.Escape);
        others.ShouldBe(1);
    }

    [Fact]
    public async Task The_keys_are_the_threads_only_when_nothing_else_has_them()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Key(KeyModifiers.Primary, "C").ShouldBeFalse("with nothing selected it does nothing");
        try
        {
            KeyboardFocus.IsInTextInPlatform = () => true;
            thread.Key(KeyModifiers.Primary, "A").ShouldBeFalse("in the message box it is its text");
            thread.Selection.Exists.ShouldBeFalse();
            await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
            (await thread.CopyAsync()).ShouldBe("some", "the box keeps the thread's selection");
        }
        finally
        {
            KeyboardFocus.IsInTextInPlatform = null;
        }

        thread.Key(KeyModifiers.Primary, "A").ShouldBeTrue();
        (await thread.CopyAsync()).ShouldBe("some text");
        thread.Do(() => _ = thread.Harness.Dialogs.AskAsync(new DialogRequest("Delete it?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0)));
        thread.Key(KeyModifiers.Primary, "A").ShouldBeFalse();
    }

    [Fact]
    public async Task A_list_that_is_hidden_lets_go()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));

        thread.Do(() => thread.List.IsVisible = false);

        thread.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>AC-6: a press whose release nobody saw is over, and what is taken with it isn't the desktop's.</summary>
    [Fact]
    public async Task A_drag_that_breaks_is_over()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));

        thread.Break();
        await thread.Selection.Taking;

        thread.List.IsSelecting.ShouldBeFalse();
        thread.Primary.Taken.ShouldBeEmpty();
        thread.Move(thread.PointOf(0, 8)).ShouldBeFalse();
        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 4));
    }

    /// <summary>AC-6: a card isn't read under a held selection, and its 250 ms and 400 ms begin when that is over.</summary>
    [Fact]
    public async Task Nothing_of_a_card_is_seen_while_a_selection_is_held()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 5));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        thread.Settle();
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);

        card.Sight.IsWhole.ShouldBeFalse();
        thread.Harness.TakesPress(() => card.AcceptsPointerPress()).ShouldBe((false, false));
        thread.Harness.TakesPress(() => card.AcceptsKeyPress()).ShouldBe((false, false));

        await thread.ReleaseAsync();
        thread.Frame();
        thread.Frame();
        card.Sight.IsWhole.ShouldBeFalse("its 250 ms begin now");
        thread.Settle();
        card.Sight.IsWhole.ShouldBeTrue();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse("and its 400 ms");
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    /// <summary>AC-6: a card already read and ready waits again once a selection that moved it is let go of.</summary>
    [Fact]
    public async Task A_card_that_a_selection_moved_waits_again()
    {
        using ShownThread thread = new(500, [.. Enumerable.Range(1, 30).Select(seq => Message(seq, "message " + seq))]);
        thread.Apply(new ApprovalChanged(Card(50)));
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(30);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        thread.Press(thread.PointOf(29, 3));
        thread.Move(new Point(0, -40));
        thread.Frame();
        thread.Frame();
        thread.Move(new Point(0, 200));
        thread.Settle();
        await thread.ReleaseAsync();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();

        // From here nothing has to be laid out: letting go is enough for the wait to begin, and to end.
        thread.Paint();
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    /// <summary>AC-6: what has the keyboard lets go of it, and nothing in the thread gets it.</summary>
    [Fact]
    public void Selecting_gives_the_keyboard_to_nothing()
    {
        int left = 0;
        List<View> focused = [];
        KeyboardStop.FocusRequested = view =>
        {
            focused.Add(view);
            return true;
        };
        try
        {
            KeyboardFocus.LeaveInPlatform = () => left++;
            using ShownThread thread = new(High, Message(1, "before"));
            thread.Press(thread.PointOf(0, 0));
            thread.Move(thread.PointOf(0, 5));
            thread.Break();
        }
        finally
        {
            KeyboardFocus.LeaveInPlatform = null;
        }

        (left, focused.Count).ShouldBe((1, 0));
    }

    /// <summary>AC-2: 8 px is the way of a hand that presses, whichever way it goes.</summary>
    [Theory]
    [InlineData(0, 8, false)]
    [InlineData(0, 9, true)]
    [InlineData(0, -9, true)]
    [InlineData(-9, 0, true)]
    public void A_press_that_goes_further_than_eight_pixels_selects(double x, double y, bool selects)
    {
        using ShownThread thread = new(High, Message(1, "one line\nand another\nand a third"));
        Point at = thread.PointOf(0, 13);
        thread.Press(at);

        thread.Move(new Point(at.X + x, at.Y + y)).ShouldBe(selects);
        thread.List.IsSelecting.ShouldBe(selects);
    }

    /// <summary>AC-6: with the keys as with the pointer, what is on the screen while a selection moves isn't read.</summary>
    [Fact]
    public void Nothing_of_a_card_is_seen_while_Shift_moves_a_selection()
    {
        using ShownThread thread = new(High, Message(1, "before"));
        thread.Apply(new ApprovalChanged(Card(5)));
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        ApprovalCardRow card = (ApprovalCardRow)thread.Row(1);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
        thread.Do(() => thread.Selection.Select(At(thread.Row(0), 0), At(thread.Row(0), 3)));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        thread.List.IsSelecting.ShouldBeTrue();
        thread.Settle();
        thread.Harness.Time.Advance(TimeSpan.FromSeconds(2));
        thread.Harness.TakesPress(() => card.AcceptsPointerPress()).ShouldBe((false, false));

        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        thread.List.IsSelecting.ShouldBeFalse();
        thread.Settle();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }

    /// <summary>A row that waits for the user isn't brought from under the pointer that holds a selection, and is once they let go.</summary>
    [Fact]
    public async Task The_end_that_is_revealed_waits_until_the_selection_is_let_go_of()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 60).Select(seq => Message(seq, "message " + seq))]);
        thread.Do(() => thread.ScrollTo(300));
        thread.Settle();
        double at = thread.List.ScrollY;
        int row = Enumerable.Range(0, 60).First(index => thread.List.ShownTopOf(index) > 40);
        thread.Press(thread.PointOf(row, 0));
        thread.Move(thread.PointOf(row, 5));

        thread.Do(thread.Thread.Rows.RevealEnd);
        thread.Settle();
        thread.List.ScrollY.ShouldBe(at);

        await thread.ReleaseAsync();
        thread.Settle();
        thread.List.ScrollY.ShouldBe(thread.List.Extent - thread.List.Height);
    }

    /// <summary>Who scrolled away from the end with a selection is left where they are, though the thread was followed as they began.</summary>
    [Fact]
    public async Task A_selection_that_scrolled_away_from_the_end_stays_there_when_let_go_of()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 60).Select(seq => Message(seq, "message " + seq))]);
        double end = thread.List.ScrollY;
        thread.Press(thread.PointOf(58, 3));
        thread.Move(new Point(0, -40));
        Enumerable.Range(0, 20).ToList().ForEach(_ => thread.Frame());
        thread.Move(new Point(0, 200));
        thread.Settle();
        double at = thread.List.ScrollY;
        at.ShouldBeLessThan(end - 20);

        await thread.ReleaseAsync();
        thread.Settle();

        thread.List.ScrollY.ShouldBe(at);
    }

    /// <summary>AC-6: a text that a press gave the keyboard keeps its view, or GTK would give the keyboard to what comes next: a card's button.</summary>
    [Fact]
    public void The_row_whose_text_has_the_keyboard_is_kept_as_the_view_moves_away()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 100).Select(seq => Message(seq, "message " + seq))]);
        TranscriptRow row = thread.Row(99);
        try
        {
            KeyboardFocus.IsInPlatform = view => ReferenceEquals(view.BindingContext, row);
            thread.Do(() => thread.ScrollTo(200));
            thread.Settle();

            View[] shown = [.. ((Layout)thread.List.Content!).Children.OfType<View>().Where(view => view is { IsVisible: true, BindingContext: TranscriptRow })];
            shown.ShouldContain(view => ReferenceEquals(view.BindingContext, row));
            shown.Length.ShouldBeLessThan(60);
        }
        finally
        {
            KeyboardFocus.IsInPlatform = null;
        }
    }

    /// <summary>AC-1: another thread in the list lets go of this one's, also while the button is down.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Another_thread_in_the_list_lets_go_of_it(bool isHeld)
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));
        if (!isHeld)
        {
            await thread.ReleaseAsync();
        }

        thread.Leave();

        (thread.Selection.Exists, thread.List.IsSelecting, thread.Row(0).Selected).ShouldBe((false, false, null));
    }

    /// <summary>A list or a table's row elsewhere that has the keyboard copies its own.</summary>
    [Fact]
    public async Task Keys_belong_to_a_stop_elsewhere_that_has_the_keyboard()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        ContentView stop = new();
        KeyboardStop.SetKeys(stop, _ => false);
        thread.Do(() => KeyboardStop.SetFocused(stop, true));

        thread.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
        thread.Key(KeyModifiers.Primary, "A").ShouldBeFalse();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeFalse();
        thread.Harness.Copied.ShouldBeEmpty();
        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 4));

        thread.Do(() => KeyboardStop.SetFocused(stop, false));
        (await thread.CopyAsync()).ShouldBe("some");
    }

    [Fact]
    public async Task Under_an_open_menu_or_list_the_keys_are_its_own()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));

        thread.Do(() => thread.Thread.ToggleMoreMenuCommand.Execute(null));
        thread.Thread.IsMoreMenuOpen.ShouldBeTrue();
        thread.Key(KeyModifiers.Primary, "A").ShouldBeFalse();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeFalse();
        thread.Do(() => thread.Thread.ToggleMoreMenuCommand.Execute(null));

        thread.Apply(new ComposerChanged(new ComposerState(SendBlock.None, []) { Allowances = [ThreadAllowance.Reading] }));
        thread.Do(() => thread.Thread.Composer.ToggleAllowanceListCommand.Execute(null));
        thread.Thread.Composer.IsAllowanceListOpen.ShouldBeTrue();
        thread.Key(KeyModifiers.Primary, "A").ShouldBeFalse();
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeFalse();
        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 4));
        thread.Do(() => thread.Thread.Composer.ToggleAllowanceListCommand.Execute(null));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
    }

    /// <summary>With the terminal over all of the thread, Escape and Ctrl+C are the terminal's, and the selection is there when the thread is.</summary>
    [Fact]
    public async Task Escape_and_copy_are_the_threads_only_while_it_is_shown()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        thread.Resize(0);

        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeFalse();
        thread.Key(KeyModifiers.Primary, "C").ShouldBeFalse();
        thread.Selection.Exists.ShouldBeTrue();

        thread.Resize(High);
        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();
        thread.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>Escape in the middle of a drag ends it, also one that has come back to where it began.</summary>
    [Fact]
    public void Escape_ends_a_drag_that_has_selected_nothing_yet()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 2));
        thread.Move(thread.PointOf(0, 6));
        thread.Move(thread.PointOf(0, 2));
        thread.Selection.Exists.ShouldBeFalse();

        thread.Key(KeyModifiers.None, KeyNames.Escape).ShouldBeTrue();

        thread.List.IsSelecting.ShouldBeFalse();
        thread.Move(thread.PointOf(0, 7)).ShouldBeFalse();
        thread.Selection.Exists.ShouldBeFalse();
    }

    /// <summary>There is one selection in the window: what else is selected lets go as this one begins, not at the press.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_else_is_selected_in_the_window_lets_go_as_a_selection_begins(bool isDrag)
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 1), count: isDrag ? 1 : 2);
        if (isDrag)
        {
            thread.Primary.Cleared.ShouldBe(0);
            thread.Move(thread.PointOf(0, 6));
        }

        thread.Primary.Cleared.ShouldBe(1);
    }

    /// <summary>A double press opens nothing where the first press opened nothing.</summary>
    [Fact]
    public void A_double_press_leaves_a_row_that_the_first_press_did_not_open()
    {
        using ShownThread thread = new(High, Command(1, "npm test"));
        Point at = thread.PointOf(0, 1, CallTexts.Target);

        thread.Press(at);
        thread.Press(at, count: 2);

        ((ToolCallRow)thread.Row(0)).IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task A_press_under_the_last_row_is_not_on_its_text()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));

        thread.Press(new Point(200, High - 5)).ShouldBe(TextPress.Passed);

        thread.Selection.Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_button_that_is_hidden_takes_no_press_from_the_text_it_lay_over()
    {
        using ShownThread thread = new(High, Command(1, "npm run build", ToolCallStatus.Running) with { Run = new CommandRun("npm run build", CommandState.Running, null, CommandActor.Agent, null) });
        ContentButton button = ((IVisualTreeElement)thread.ViewOf(0)).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(one => one.IsVisible && Saffron.UI.Design.DesignId.GetId(one) == TranscriptRowTemplate.OpenInTerminalId);
        Point at = new TextOnScreen(thread.List).BoundsOf(button).Center;
        thread.Press(at).ShouldBe(TextPress.Passed);

        thread.Do(() => button.IsVisible = false);

        thread.Press(at).ShouldBe(TextPress.MayBecome);
    }

    /// <summary>A press after one whose release was never seen begins again.</summary>
    [Fact]
    public void A_press_ends_the_one_before_it()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));
        Point at = thread.PointOf(0, 6);

        thread.Press(at);

        thread.List.IsSelecting.ShouldBeFalse();
        thread.Move(new Point(at.X + 2, at.Y)).ShouldBeFalse();
    }

    /// <summary>What was selected can go under the pointer: a card takes its place, the thread is loaded again.</summary>
    [Fact]
    public void A_drag_whose_selection_went_is_over_and_nobody_elses()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));
        thread.Do(thread.Selection.LetGo);

        thread.Move(thread.PointOf(0, 6)).ShouldBeTrue();

        thread.List.IsSelecting.ShouldBeFalse();
        thread.Selection.Exists.ShouldBeFalse();
        thread.Move(thread.PointOf(0, 7)).ShouldBeFalse();
    }

    [Fact]
    public async Task Select_all_in_the_middle_of_a_drag_ends_it()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));

        thread.Key(KeyModifiers.Primary, "A").ShouldBeTrue();

        thread.List.IsSelecting.ShouldBeFalse();
        thread.Move(thread.PointOf(0, 2)).ShouldBeFalse();
        (await thread.CopyAsync()).ShouldBe("some text");
    }

    [Fact]
    public void Shift_with_an_arrow_does_nothing_while_the_button_is_down()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Press(thread.PointOf(0, 0));
        thread.Move(thread.PointOf(0, 4));

        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeFalse();

        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 4));
    }

    /// <summary>Shift let go of in the middle of a drag that began under it ends nothing of the drag.</summary>
    [Fact]
    public async Task A_drag_that_begins_while_Shift_is_down_is_not_ended_with_it()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 2));
        thread.Key(KeyModifiers.Shift, KeyboardStop.Right).ShouldBeTrue();
        thread.Press(thread.PointOf(0, 4));
        thread.Move(thread.PointOf(0, 6));

        thread.Do(thread.Harness.Keyboard.ReleaseShift);
        await thread.Selection.Taking;

        thread.List.IsSelecting.ShouldBeTrue();
        thread.Primary.Taken.ShouldBe(["so"]);
    }

    [Fact]
    public async Task Held_copy_and_select_all_do_it_once()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 4));
        await thread.CopyAsync();
        thread.Harness.Keyboard.IsRepeat = true;

        thread.Key(KeyModifiers.Primary, "C").ShouldBeTrue("nobody else copies");
        thread.Key(KeyModifiers.Primary, "A").ShouldBeTrue();

        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 4));
        thread.Harness.Keyboard.IsRepeat = false;
        await thread.CopyAsync();
        thread.Harness.Copied.ShouldBe(["some", "some"]);
    }

    /// <summary>Up and Down keep to where they began, over a line that is shorter, until something else moves the end.</summary>
    [Theory]
    [InlineData("", 5)]
    [InlineData("left", 1)]
    [InlineData("shift up", 2)]
    [InlineData("another drag", 1)]
    public async Task Up_and_Down_keep_to_their_column(string between, int column)
    {
        const string text = "abcdef\nab\nabcdef";
        using ShownThread thread = new(High, Message(1, text));
        await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 5));
        thread.Key(KeyModifiers.Shift, KeyboardStop.Down);
        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 9), "the end of the short line");

        switch (between)
        {
            case "left":
                thread.Key(KeyModifiers.Shift, KeyboardStop.Left);
                break;
            case "shift up":
                thread.Do(thread.Harness.Keyboard.ReleaseShift);
                await thread.Selection.Taking;
                break;
            case "another drag":
                await thread.DragAsync(thread.PointOf(0, 0), thread.PointOf(0, 8));
                break;
        }

        thread.Key(KeyModifiers.Shift, KeyboardStop.Down);
        Drawn(thread.Row(0)).ShouldBe(new TextPart(0, 10 + column));
    }

    [Fact]
    public void An_opened_output_does_not_follow_its_end_while_a_selection_is_held_in_it()
    {
        using ShownThread thread = new(High, Command(1, "build", ToolCallStatus.Running), Message(2, "after"));
        thread.Apply(new ToolOutputChanged(1, string.Join('\n', Enumerable.Range(1, 100).Select(line => "line " + line))));
        thread.Open(0);
        thread.Do(() => ((IScrollViewController)thread.Output!).SetScrolledPosition(0, 0));
        thread.Settle();
        int first = ((ToolCallRow)thread.Row(0)).FirstLinePart;
        thread.Press(thread.PointOf(0, 0, first));
        thread.Output!.IsSelecting.ShouldBeFalse();

        thread.Move(thread.PointOf(0, 5, first + 1)).ShouldBeTrue();
        thread.Output.IsSelecting.ShouldBeTrue();

        thread.Break();
        thread.Output.IsSelecting.ShouldBeFalse();
    }

    /// <summary>A window that stood still for a while goes on as if it had not.</summary>
    [Fact]
    public void A_frame_that_comes_late_does_not_jump()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 200).Select(seq => Message(seq, "message " + seq))]);
        double top = thread.List.ShownTopOf(199);
        thread.Press(thread.PointOf(199, 0));
        thread.Move(new Point(0, -500));
        thread.Harness.Keyboard.FramePassed = () => thread.Harness.Time.Advance(TimeSpan.FromSeconds(10));

        thread.Frame();
        thread.Harness.Keyboard.FramePassed = null;
        thread.Frame();

        (thread.List.ShownTopOf(199) - top).ShouldBeInRange(1, Saffron.UI.Design.Metrics.TextSelection.ScrollSpeedMost * 0.1);
        thread.Break();
    }

    /// <summary>What Saffron was bringing into view is left as soon as a selection scrolls: the user has the view.</summary>
    [Fact]
    public void A_selection_that_scrolls_is_the_user_scrolling()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 60).Select(seq => Message(seq, "message " + seq))]);
        int scrolls = 0;
        thread.List.UserScrolled += () => scrolls++;

        thread.Harness.Ui.Run(() => thread.List.ScrollBySelection(5)).ShouldBeFalse("it is at its end");
        scrolls.ShouldBe(0);
        thread.Harness.Ui.Run(() => thread.List.ScrollBySelection(-50)).ShouldBeTrue();
        scrolls.ShouldBe(1);
    }

    /// <summary>Two steps before a layout are two steps: the second begins where the first goes.</summary>
    [Fact]
    public void Steps_of_a_selection_add_up_before_the_list_has_scrolled()
    {
        using ShownThread thread = new(400, [.. Enumerable.Range(1, 60).Select(seq => Message(seq, "message " + seq))]);
        double top = thread.List.ShownTopOf(59);

        thread.Do(() => thread.List.ScrollBySelection(-50));
        thread.Do(() => thread.List.ScrollBySelection(-50));
        thread.Settle();

        thread.List.ShownTopOf(59).ShouldBe(top + 100, 0.5);
    }

    /// <summary>A call's boxes are cut to the width there is, and so is what is copied of them.</summary>
    [Fact]
    public void The_selection_knows_how_wide_the_thread_is()
    {
        using ShownThread thread = new(High, Message(1, "some text"));
        thread.Selection.Width.ShouldBe(ShownThread.Width);

        thread.Resize(High, 700);

        thread.Selection.Width.ShouldBe(700);
    }

    /// <summary>A view that showed an opened output is given to a row with fewer lines: nothing looks for the old lines in it.</summary>
    [Fact]
    public void An_opened_output_can_be_scrolled_past()
    {
        using ShownThread thread = WithTwoOutputs();
        View view = thread.ViewOf(0);

        for (double at = 0; at < 3_000; at += 300)
        {
            thread.Do(() => thread.ScrollTo(at));
            thread.Settle();
        }

        view.BindingContext.ShouldNotBe(thread.Row(0));
    }

    /// <summary>As the thread moves on under a drag in an output, its view is given to another row: that one's lines aren't what is selected.</summary>
    [Fact]
    public void A_drag_in_an_output_whose_view_went_changes_nothing()
    {
        using ShownThread thread = WithTwoOutputs();
        View view = thread.ViewOf(0);
        int first = ((ToolCallRow)thread.Row(0)).FirstLinePart;
        Point to = thread.PointOf(0, 5, first + 3);
        thread.Press(thread.PointOf(0, 0, first));
        thread.Move(thread.PointOf(0, 5, first + 1)).ShouldBeTrue();
        RowSelection? was = thread.Row(0).Selected;

        thread.Do(() => view.BindingContext = thread.Row(59));
        thread.Settle();
        ((IDrawsSelection)view).Texts.ShouldContain(text => text.Part >= first, "it shows the other's lines");
        thread.Move(to);

        thread.Row(0).Selected.ShouldBe(was);
        thread.Break();
    }

    // Row 0 and row 59 of 80 are open, with 100 lines each; the first is shown from its first line.
    private static ShownThread WithTwoOutputs()
    {
        ShownThread thread = new(400, [.. Enumerable.Range(1, 80).Select(seq => Command(seq, "build " + seq, ToolCallStatus.Running))]);
        string lines = string.Join('\n', Enumerable.Range(1, 100).Select(line => "line " + line));
        thread.Apply(new ToolOutputChanged(1, lines), new ToolOutputChanged(60, lines));
        thread.Do(() => thread.ScrollTo(0));
        thread.Settle();
        thread.Open(0);
        thread.Do(() =>
        {
            ((IScrollViewController)thread.Output!).SetScrolledPosition(0, 0);
            ((ToolCallRow)thread.Row(59)).ToggleCommand.Execute(null);
        });
        thread.Settle();
        return thread;
    }
}
