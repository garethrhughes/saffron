using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Saffron.Contracts.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>AC-6, AC-7a and AC-13b: spike S7's safety checks (<c>spikes/s7-terminal/tools/check_safety.py</c>) and the floods, against a whole screen.</summary>
public sealed partial class HostileOutputTests
{
    private const string E = "\u001b";
    private const string Evil = "EVIL;touch x";

    /// <summary>What an answer may hold: no line end, no other control but the ones a sequence is made of, and only words of the engine's own.</summary>
    [GeneratedRegex(@"^(\u001b(\[[?>=]?[0-9;$]*[a-zA-Z]|\](4;\d+|1[0-2]);rgb:[0-9a-f/]+(\u001b\\|\a)|P(1\+r[0-9A-Fa-f;=]+|1\$r[0-9;:""q pmrs]*|!\|0+|>\|XTerm\.NET\(?[ 0-9.]+\)?)\u001b\\))*$")]
    private static partial Regex Answers();

    [Theory]
    [InlineData("an enquiry", "\u0005")]
    [InlineData("a title asked for", E + "]2;" + Evil + "\r\n\a" + E + "[21t" + E + "[20t")]
    [InlineData("a setting that isn't one", E + "P$q" + Evil + "\r" + E + "\\")]
    [InlineData("a capability that isn't one", E + "P+q4556494c3b746f7563682078" + E + "\\")]
    [InlineData("every colour", E + "]4;1;?\a" + E + "]10;?\a" + E + "]11;?\a" + E + "]12;?\a")]
    [InlineData("what terminal it is", E + "[c" + E + "[>c" + E + "[=c" + E + "[>q" + E + "P+q544e;436f;524742" + E + "\\")]
    [InlineData("its settings", E + "P$qm" + E + "\\" + E + "P$qr" + E + "\\" + E + "P$q q" + E + "\\")]
    [InlineData("the window's size", E + "[14t" + E + "[18t" + E + "[19t" + E + "[11t" + E + "[13t")]
    [InlineData("the screen's checksum", E + "[1;1;1;1;1;5*y")]
    [InlineData("a user variable", E + "]1337;SetUserVar=a=RVZJTA==\a" + E + "]1337;ReportVariable=dXNlci5h\a")]
    [InlineData("pictures", E + "_Gi=31,s=1,v=1,a=q,t=d,f=24;AAAA" + E + "\\" + E + "_Gi=32,a=T,t=f,f=100;L2V0Yy9ob3N0bmFtZQ==" + E + "\\")]
    [InlineData("the clipboard", E + "]52;c;?\a" + E + "]5522;type=read;Lg==" + E + "\\")]
    [InlineData("modes and tabs", E + "[?2004$p" + E + "[?9001$p" + E + "[4$p" + E + "[2$w" + E + "[1$w")]
    [InlineData("a font", E + "]50;?\a")]
    [InlineData("a macro", E + "P1;0;0!z" + Evil + E + "\\" + E + "[1*z")]
    [InlineData("a function key", E + "P1;1|17/4556494c" + E + "\\")]
    public void An_answer_holds_only_the_engines_own_words(string what, string output)
    {
        using ScreenProbe probe = new();
        string answers = string.Concat(probe.Print(output).Answers);

        Answers().IsMatch(answers).ShouldBeTrue($"{what}: {answers.Replace(E, "ESC", StringComparison.Ordinal)}");
        answers.ShouldNotContain("EVIL");
        answers.ShouldNotContain("4556494c", Case.Insensitive);
    }

    [Fact]
    public void Colours_asked_for_are_the_themes_and_a_program_cannot_change_them()
    {
        using ScreenProbe probe = new();
        probe.Screen.UseColours(new ShellColours([.. Enumerable.Range(0, 16)], 0x112233, 0x445566, 0x778899));

        probe.Print($"{E}]11;?{E}\\").Answers.ShouldBe([$"{E}]11;rgb:4444/5555/6666{E}\\"]);
        probe.Answers.Clear();
        probe.Print($"{E}]11;#ffffff{E}\\{E}]11;?{E}\\").Answers.ShouldBe([$"{E}]11;rgb:4444/5555/6666{E}\\"]);
    }

    [Fact]
    public void Huge_and_unfinished_sequences_do_not_stop_it()
    {
        using ScreenProbe probe = new();
        for (int round = 0; round < 3; round++)
        {
            probe.Print($"{E}]2;{new string('A', 400_000)}");
            probe.Print($"{E}[{new string('9', 100_000)}m{E}[999999999;999999999H{E}[999999999b{E}P{new string('q', 400_000)}");
        }

        probe.Print($"{E}\\\a{E}calive").Row(0).ShouldBe("alive");
    }

    /// <summary>Every count a program can give, at its largest, on a large screen: each is over at once, which the size of the work says and no clock does.</summary>
    [Fact]
    public void No_count_is_taken_at_its_word()
    {
        using ScreenProbe probe = new(200, 60);
        foreach (char final in "@ABCDEFGIJKLMPSTXZ`abdefgmrsu")
        {
            probe.Print($"x{E}[2000000000{final}{E}[2000000000;2000000000;2000000000{final}");
        }

        foreach (string final in (string[])["$v", "$r", "$t", "$x", "$z", "${", "'}", "'~", " q", "\"q"])
        {
            probe.Print($"{E}[2000000000;2000000000;2000000000;2000000000;2000000000{final}{E}[65;1;1;2000000000;2000000000{final}");
        }

        probe.Print($"{E}calive").Row(0).ShouldBe("alive");
    }

    /// <summary>AC-7a: a million marks on one cell, and links without end.</summary>
    [Fact]
    public void Marks_and_links_without_end_are_not_kept()
    {
        using ScreenProbe probe = new();
        string marks = string.Concat(Enumerable.Repeat("\u0301\u0302\u0303\u0304\u0305", 2_000));
        probe.Print("e");
        for (int round = 0; round < 100; round++)
        {
            probe.Print(marks);
        }

        probe.Frame.Rows[0].Runs[0].Text.Length.ShouldBeLessThanOrEqualTo(64);

        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int link = 0; link < 200; link++)
        {
            probe.Print(string.Concat(Enumerable.Range(0, 100).Select(index => $"\r{E}]8;;https://example.invalid/{link}/{index}/{new string('x', 900)}{E}\\l")));
        }

        (GC.GetTotalMemory(forceFullCollection: true) - before).ShouldBeLessThan(4 * 1024 * 1024);
        GC.KeepAlive(probe);
    }

    /// <summary>Random bytes, and random pieces of real sequences, always the same ones: nothing is thrown, and every frame is whole.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Random_output_leaves_a_whole_screen(int seed)
    {
        Random random = new(seed);
        using ScreenProbe probe = new(40, 12, scrollback: 100);
        string[] pieces = [E, "[", "]", "?", ";", "1", "25", "1049", "h", "l", "m", "H", "J", "K", "L", "M", "r", "s", "X", "@", "P", "\r", "\n", "\t", "\b", "(0", "(B", "\u009b", "\u6f22", "\U0001f469", "\u200d", "\u0301", "text", " ", "#8", "6", "$v", "$x", "'}", "69", "c", "\ufe0f", "\u20e3", "\u202e", "\u2066", "\u200b", "\u0085", "\u001b[8m", "\u001b[28m", "\u001b[1;31m", "\u001b[38;5;9m", "\u001b[48;5;15m", "\u001b[4;58;5;12m", "\u001b[97;107m"];
        byte[] block = new byte[512];
        for (int round = 0; round < 400; round++)
        {
            if (round % 2 == 0)
            {
                random.NextBytes(block);
                probe.Screen.Print(block);
            }
            else
            {
                probe.Print(string.Concat(Enumerable.Range(0, 200).Select(_ => pieces[random.Next(pieces.Length)])));
            }

            if (round % 7 == 0)
            {
                probe.Screen.Resize(new ShellSize(random.Next(1, 120), random.Next(1, 40)));
            }

            if (round % 5 == 0)
            {
                probe.Screen.ScrollBy(random.Next(-50, 50));
                ShellFrame at = probe.Frame;
                probe.Screen.Select(at.PointAt(random.Next(at.Size.Columns), random.Next(at.Size.Rows)), (ShellSelectionUnit)random.Next(3));
                probe.Screen.SelectUntil(at.PointAt(random.Next(at.Size.Columns), random.Next(at.Size.Rows)));
            }

            ShouldBeWhole(probe);
        }

        string.Concat(probe.Answers).ShouldNotContain("\n");
    }

    /// <summary>Widths from the least to 1,000, with wide characters at every edge.</summary>
    [Fact]
    public void Every_width_works()
    {
        using ScreenProbe probe = new(80, 5, scrollback: 50);
        for (int width = 1; width <= 1000; width += width < 130 ? 1 : 29)
        {
            probe.Screen.Resize(new ShellSize(width, 5));
            probe.Print($"\r\n{new string('a', width - 1)}\u6f22b{E}[{width}G\u6f22{E}[1;{width}H\U0001f44d\tx{E}[5;1H");
            probe.Frame.Size.Columns.ShouldBe(Math.Max(width, ShellLimits.LeastColumns));
            ShouldBeWhole(probe);
        }
    }

    /// <summary>No control, format or bidirectional character (infosec A-4); a joiner only behind what it joins.</summary>
    private static bool IsDrawable((Rune Rune, int Index) at) =>
        Rune.GetUnicodeCategory(at.Rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            || (at.Index > 0 && at.Rune.Value is 0x200C or 0x200D);

    private static void ShouldBeWhole(ScreenProbe probe)
    {
        ShellFrame frame = probe.Frame;
        frame.Rows.Length.ShouldBe(frame.Size.Rows);
        frame.TopLine.ShouldBeInRange(frame.FirstLine, frame.EndLine - frame.Size.Rows);
        if (frame.Cursor is { } cursor)
        {
            (cursor.Column >= 0 && cursor.Column + cursor.Cells <= frame.Size.Columns && cursor.Row >= 0 && cursor.Row < frame.Size.Rows).ShouldBeTrue();
        }

        foreach (ShellRow row in frame.Rows)
        {
            int end = 0;
            foreach (ShellRun run in row.Runs)
            {
                bool isAscii = run.Text.All(character => character is >= ' ' and <= '~');
                bool isWhole = run.Column >= end && run.Cells > 0 && run.Text.Length > 0 && (!isAscii || run.Text.Length == run.Cells) && (isAscii || run.Cells <= 2);
                isWhole &= (isAscii || run.Text.Length <= 64) && run.Text.EnumerateRunes().Select((rune, index) => (rune, index)).All(IsDrawable)
                    && new[] { run.Style.Foreground, run.Style.Background, run.Style.UnderlineColour ?? ShellColour.Foreground }.All(colour => colour.Kind != ShellColourKind.Sixteen || colour.Value is >= 0 and <= 15);
                isWhole.ShouldBeTrue(string.Create(CultureInfo.InvariantCulture, $"a run of {run.Cells} at {run.Column}, {run.Text.Length} long"));
                end = run.Column + run.Cells;
            }

            end.ShouldBeLessThanOrEqualTo(frame.Size.Columns);
        }

        (string text, int caret) = probe.Screen.ReadScreen();
        caret.ShouldBeInRange(0, text.Length);
        if (caret < text.Length)
        {
            char.IsLowSurrogate(text[caret]).ShouldBeFalse();
        }
    }
}
