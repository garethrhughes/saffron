using Saffron.Contracts.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>AC-18 and AC-18a: what is selected is what was marked, as it is drawn, and never anything else.</summary>
public sealed class SelectionTests
{
    private const string E = "\u001b";

    [Fact]
    public void A_drag_selects_what_it_covers_either_way()
    {
        using ScreenProbe probe = new();
        probe.Print("select this text please");

        Drag(probe, (7, 0), (16, 0)).ShouldBe("this text");
        Drag(probe, (16, 0), (7, 0)).ShouldBe("this text");
        ShellFrame frame = probe.Frame;
        frame.SelectedCells(0).ShouldBe((7, 16));
    }

    [Fact]
    public void Nothing_is_selected_until_the_pointer_moves()
    {
        using ScreenProbe probe = new();
        ShellFrame frame = probe.Print("text").Frame;

        probe.Screen.Select(frame.PointAt(1, 0), ShellSelectionUnit.Character);

        probe.Frame.Selection.ShouldBeNull();
    }

    [Theory]
    [InlineData(5, "two-2_x.cs")]
    [InlineData(3, " ")]
    [InlineData(16, "\u6f22\u5b57")]
    [InlineData(17, "\u6f22\u5b57")]
    [InlineData(21, "(")]
    public void Two_presses_select_a_word(int column, string word)
    {
        using ScreenProbe probe = new();
        ShellFrame frame = probe.Print("one two-2_x.cs, \u6f22\u5b57 (end)").Frame;

        probe.Screen.Select(frame.PointAt(column, 0), ShellSelectionUnit.Word);

        if (word == " ")
        {
            probe.Frame.SelectedCells(0).ShouldBe((3, 4));
        }
        else
        {
            Selected(probe).ShouldBe(word);
        }
    }

    [Fact]
    public void A_line_the_terminal_broke_is_one_line()
    {
        using ScreenProbe probe = new(10, 5);
        ShellFrame frame = probe.Print("before\r\nabcdefghijklmno  \r\nafter").Frame;

        probe.Screen.Select(frame.PointAt(2, 2), ShellSelectionUnit.Line);
        Selected(probe).ShouldBe("abcdefghijklmno");

        probe.Screen.Select(frame.PointAt(2, 2), ShellSelectionUnit.Word);
        Selected(probe).ShouldBe("abcdefghijklmno");

        probe.Screen.SelectAll();
        Selected(probe).ShouldBe("before\nabcdefghijklmno\nafter");
    }

    [Fact]
    public void Half_a_wide_character_is_the_whole_one()
    {
        using ScreenProbe probe = new();
        probe.Print("a\u6f22b");

        Drag(probe, (2, 0), (4, 0)).ShouldBe("\u6f22b");
        Drag(probe, (0, 0), (2, 0)).ShouldBe("a\u6f22");
    }

    [Fact]
    public void It_stays_on_its_text_as_the_screen_scrolls()
    {
        using ScreenProbe probe = new(20, 5);
        probe.Print("first\r\nkeep me\r\n");
        Drag(probe, (0, 1), (7, 1)).ShouldBe("keep me");
        long id = probe.Frame.Selection!.Id;

        probe.Print("\r\n\r\n\r\n\r\n\r\n");

        probe.Frame.Selection!.Id.ShouldBe(id);
        probe.Screen.ReadSelection(id).ShouldBe("keep me");
        probe.Frame.SelectedCells(0).ShouldBeNull();
        probe.Screen.ScrollTo(1);
        probe.Frame.SelectedCells(0).ShouldBe((0, 7));
    }

    /// <summary>What is copied is what was marked: text that changed under the mark takes it away, though the same text written again doesn't.</summary>
    [Fact]
    public void It_goes_when_its_text_changes()
    {
        using ScreenProbe probe = new();
        probe.Print("one\r\ntwo\r\nthree");
        Drag(probe, (0, 0), (3, 1)).ShouldBe("one\ntwo");
        long id = probe.Frame.Selection!.Id;

        probe.Print($"{E}[1;1Hone{E}[3;1HTHREE").Screen.ReadSelection(id).ShouldBe("one\ntwo");
        probe.Print($"{E}[2;1Hrm").Frame.Selection.ShouldBeNull();
        probe.Screen.ReadSelection(id).ShouldBeNull();
    }

    [Theory]
    [InlineData("\u001b[?1049h")]
    [InlineData("\u001bc")]
    [InlineData("\u001b[2J")]
    public void It_goes_with_its_screen(string output)
    {
        using ScreenProbe probe = new();
        probe.Print("one\r\ntwo");
        Drag(probe, (0, 0), (3, 1)).ShouldBe("one\ntwo");

        probe.Print(output).Frame.Selection.ShouldBeNull();
    }

    /// <summary>A reset blanks the lines above the screen where they are: nothing keeps their text, and their numbers are of a layout that is over.</summary>
    [Fact]
    public void It_goes_with_a_reset_from_above_the_screen_too()
    {
        using ScreenProbe probe = new(20, 3);
        probe.Print("old 1\r\nold 2\r\nold 3\r\nold 4\r\nold 5\r\nold 6");
        probe.Screen.ScrollTo(0);
        Drag(probe, (0, 1), (5, 2)).ShouldBe("old 2\nold 3");
        ShellFrame before = probe.Frame;
        long id = before.Selection!.Id;

        probe.Print($"{E}c");

        probe.Screen.ReadSelection(id).ShouldBeNull();
        probe.Frame.Selection.ShouldBeNull();
        probe.Frame.Layout.ShouldNotBe(before.Layout);
    }

    /// <summary>The lines above the screen are cleared: those that stay keep their numbers.</summary>
    [Fact]
    public void It_stays_when_only_the_lines_above_the_screen_go()
    {
        using ScreenProbe probe = new(20, 3);
        probe.Print("old 1\r\nold 2\r\nold 3\r\nold 4");
        Drag(probe, (0, 2), (5, 2)).ShouldBe("old 4");
        ShellFrame before = probe.Frame;

        probe.Print($"{E}[3J");

        ShellFrame after = probe.Frame;
        (after.Layout, after.TopLine, after.FirstLine).ShouldBe((before.Layout, before.TopLine, before.TopLine));
        Selected(probe).ShouldBe("old 4");
    }

    /// <summary>After a smaller size the engine can keep lines below the last row: no row shows them, so no selection reaches them.</summary>
    [Fact]
    public void It_ends_at_the_last_row()
    {
        Random random = new(11);
        string[] pieces = ["text text text text text ", "\r\n", $"{E}[H", $"{E}[2K", $"{E}[5S", $"{E}[3L", $"{E}[3M", $"{E}[3;1H", "\u6f22\u6f22\u6f22\u6f22", "more_and_more_and_more"];
        using ScreenProbe probe = new(30, 8, scrollback: 20);
        for (int step = 0; step < 3_000; step++)
        {
            probe.Print(pieces[random.Next(pieces.Length)]);
            if (random.Next(4) == 0)
            {
                probe.Screen.Resize(new ShellSize(random.Next(3, 40), random.Next(1, 10)));
            }

            foreach (ShellSelectionUnit unit in (ShellSelectionUnit[])[ShellSelectionUnit.Word, ShellSelectionUnit.Line])
            {
                ShellFrame frame = probe.Frame;
                probe.Screen.Select(frame.PointAt(0, frame.Size.Rows - 1), unit);
                (probe.Frame.Selection?.End.Line ?? 0).ShouldBeLessThan(probe.Frame.EndLine);
            }
        }
    }

    [Fact]
    public void It_goes_when_its_lines_are_let_go()
    {
        using ScreenProbe probe = new(20, 5, scrollback: 10);
        probe.Print("keep\r\n");
        Drag(probe, (0, 0), (4, 0)).ShouldBe("keep");

        probe.Print(string.Concat(Enumerable.Repeat("x\r\n", 13))).Frame.Selection.ShouldNotBeNull();
        probe.Print("x\r\n").Frame.Selection.ShouldBeNull();
    }

    [Fact]
    public void Another_selection_has_another_name_and_a_point_of_a_layout_that_is_over_is_ignored()
    {
        using ScreenProbe probe = new();
        ShellFrame old = probe.Print("one two").Frame;
        Drag(probe, (0, 0), (3, 0)).ShouldBe("one");
        long id = probe.Frame.Selection!.Id;
        Drag(probe, (4, 0), (7, 0)).ShouldBe("two");

        probe.Frame.Selection!.Id.ShouldNotBe(id);
        probe.Screen.ReadSelection(id).ShouldBeNull();

        probe.Screen.Resize(new ShellSize(100, 24));
        probe.Screen.Select(old.PointAt(0, 0), ShellSelectionUnit.Word);
        probe.Frame.Selection.ShouldBeNull();
    }

    /// <summary>Infosec A-5: whatever is printed, a selection stays the one the user made or goes. Its name is new only by the user's act.</summary>
    [Fact]
    public void Nothing_printed_makes_a_selection()
    {
        Random random = new(7);
        string[] pieces = ["text ", "\r\n", $"{E}[H", $"{E}[2K", $"{E}[?1049h", $"{E}[?1049l", $"{E}[5S", $"{E}[3L", $"{E}[?1003h", "\u6f22", $"{E}c", $"{E}[?5h"];
        using ScreenProbe probe = new(20, 5, scrollback: 10);
        probe.Print("one two\r\nthree");
        int kept = 0;
        for (int round = 0; round < 300; round++)
        {
            ShellFrame frame = probe.Frame;
            probe.Screen.Select(frame.PointAt(random.Next(20), random.Next(5)), ShellSelectionUnit.Line);
            long? id = probe.Frame.Selection?.Id;
            for (int step = 0; step < 5; step++)
            {
                probe.Print(pieces[random.Next(pieces.Length)]);
                long? now = probe.Frame.Selection?.Id;
                (now is null || now == id).ShouldBeTrue();
                id = now;
                kept += now is null ? 0 : 1;
            }
        }

        kept.ShouldBeGreaterThan(50);
    }

    [Theory]
    [InlineData("a\u00adb\u3164c", "abc")]
    [InlineData("\U0001f469\u200d\U0001f4bb \u2764\ufe0f \ue0b0", "\U0001f469\u200d\U0001f4bb \u2764\ufe0f \ue0b0")]
    [InlineData("a\ufe01b", "ab")]
    public void What_is_copied_has_nothing_that_draws_as_nothing(string text, string copied) => Rows.ForClipboard(text).ShouldBe(copied);

    private static string Drag(ScreenProbe probe, (int Column, int Row) from, (int Column, int Row) to)
    {
        ShellFrame frame = probe.Frame;
        probe.Screen.Select(frame.PointAt(from.Column, from.Row), ShellSelectionUnit.Character);
        probe.Screen.SelectUntil(frame.PointAt(to.Column, to.Row));
        return Selected(probe);
    }

    private static string Selected(ScreenProbe probe) => probe.Screen.ReadSelection(probe.Frame.Selection.ShouldNotBeNull().Id).ShouldNotBeNull();
}
