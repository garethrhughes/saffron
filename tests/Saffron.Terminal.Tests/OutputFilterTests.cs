using System.Globalization;
using System.Text;
using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>
/// AC-13 and AC-13b: what a program prints is looked at before the engine sees it, and only the control sequences Saffron has decided on are let through, so nothing the engine can do besides
/// is ever reached. The engine's own switches are the second lock (<see cref="EngineSwitchTests"/>).
/// </summary>
public sealed class OutputFilterTests
{
    private const string Esc = "\u001b";

    [Theory]
    [InlineData("plain text\r\n\twith a tab\b\a")]
    [InlineData("caf\u00e9 \u6f22\u5b57 \U0001f469\u200d\U0001f4bb e\u0301")]
    [InlineData(Esc + "[1;31mred" + Esc + "[0m" + Esc + "[4:3m" + Esc + "[38;2;1;2;3m" + Esc + "[38:2::1:2:3m")]
    [InlineData(Esc + "[5;10H" + Esc + "[2J" + Esc + "[K" + Esc + "[3@" + Esc + "[2P" + Esc + "[1L" + Esc + "[1M" + Esc + "[3;6r" + Esc + "[4b" + Esc + "[2 q")]
    [InlineData(Esc + "7" + Esc + "8" + Esc + "M" + Esc + "(0" + Esc + "(B" + Esc + "=" + Esc + ">" + Esc + "#8" + Esc + "c")]
    [InlineData(Esc + "[?1049h" + Esc + "[?2004h" + Esc + "[?1000;1006h" + Esc + "[?25l" + Esc + "[?2026l")]
    [InlineData(Esc + "[c" + Esc + "[>c" + Esc + "[6n" + Esc + "[?2004$p" + Esc + "[>q")]
    public void What_is_allowed_passes_as_it_is(string output) => Passed(output).ShouldBe(output);

    /// <summary>Each by name: what a program could reach out with, and what Saffron hasn't decided on.</summary>
    [Theory]
    [InlineData("a clipboard write", Esc + "]52;c;RVZJTA==\a")]
    [InlineData("a clipboard read", Esc + "]52;c;?\a")]
    [InlineData("kitty's clipboard", Esc + "]5522;type=read;Lg==" + Esc + "\\")]
    [InlineData("a notification (9)", Esc + "]9;note\a")]
    [InlineData("a notification (99)", Esc + "]99;;note" + Esc + "\\")]
    [InlineData("a notification (777)", Esc + "]777;notify;a;b\a")]
    [InlineData("a title", Esc + "]2;EVIL\a" + Esc + "]0;EVIL\a" + Esc + "]1;EVIL\a")]
    [InlineData("a folder", Esc + "]7;file:///EVIL\a")]
    [InlineData("a file or an image (iTerm)", Esc + "]1337;File=name=eA==;size=1;inline=1:QQ==\a")]
    [InlineData("a user variable", Esc + "]1337;SetUserVar=a=RVZJTA==\a")]
    [InlineData("an image (kitty)", Esc + "_Gi=31,s=1,v=1,a=T,f=24;AAAA" + Esc + "\\")]
    [InlineData("an image (sixel)", Esc + "Pq#0;2;0;0;0#0~~" + Esc + "\\")]
    [InlineData("a font", Esc + "]50;?\a")]
    [InlineData("a pointer's shape", Esc + "]22;wait\a")]
    [InlineData("a prompt mark", Esc + "]133;A\a" + Esc + "]633;A\a")]
    [InlineData("sized text", Esc + "]66;s=2;EVIL\a")]
    [InlineData("a macro", Esc + "P1;0;0!zEVIL" + Esc + "\\" + Esc + "[1*z")]
    [InlineData("a function key", Esc + "P1;1|17/4556494c" + Esc + "\\")]
    [InlineData("a privacy message", Esc + "^EVIL" + Esc + "\\")]
    [InlineData("a start of string", Esc + "XEVIL" + Esc + "\\")]
    [InlineData("the window moved, sized, asked", Esc + "[8;5;5t" + Esc + "[2t" + Esc + "[3;0;0t" + Esc + "[9;1t" + Esc + "[14t" + Esc + "[18t" + Esc + "[21t" + Esc + "[22;0t")]
    [InlineData("a checksum of the screen", Esc + "[1;1;1;1;1;5*y")]
    [InlineData("a page's size", Esc + "[132$|" + Esc + "[40*|" + Esc + "[?40h" + Esc + "[?3h" + Esc + "[?3l")]
    [InlineData("a status line", Esc + "[2$~" + Esc + "[1$}")]
    [InlineData("keyboard protocols", Esc + "[>1u" + Esc + "[=1u" + Esc + "[?u" + Esc + "[<u" + Esc + "[>4;2m" + Esc + "[?9001h")]
    [InlineData("the keyboard locked", Esc + "[2h" + Esc + "[?1034h")]
    [InlineData("reports in the stream", Esc + "[?2048h" + Esc + "[?2031h" + Esc + "[?5522h" + Esc + "[?1016h")]
    [InlineData("eight-bit answers and VT52", Esc + " G" + Esc + "[?2l")]
    [InlineData("double-width lines", Esc + "#6" + Esc + "#3")]
    [InlineData("a print", Esc + "[5i" + Esc + "[0i")]
    [InlineData("other states asked", Esc + "[1$w" + Esc + "[2$w" + Esc + "[1$u" + Esc + "[x" + Esc + "[?26n" + Esc + "[?996n")]
    [InlineData("colours set or put back", Esc + "]4;1;#ffffff\a" + Esc + "]10;red\a" + Esc + "]104\a" + Esc + "]110\a")]
    public void What_Saffron_has_not_allowed_never_reaches_the_engine(string what, string output)
    {
        Passed("a" + output + "b").ShouldBe("ab", what);
        Passed("a" + output.Replace(Esc + "\\", "\u009c", StringComparison.Ordinal) + "b").ShouldBe("ab", what + ", ended with the one character");
    }

    /// <summary>What a shell says of its prompts and commands is told, in order, and nothing with it: a command's own text can be as long as it likes.</summary>
    [Fact]
    public void A_shells_marks_are_told_and_not_passed()
    {
        OutputFilter filter = new();
        List<ShellMark> told = [];
        filter.Marked += told.Add;
        string output = Esc + "]133;A;click_events=1\a" + Esc + "]133;B\a" + Esc + "]133;C;cmdline_url=" + new string('x', 5000) + Esc + "\\" + Esc + "]133;D;0\a" + Esc + "]133;A" + Esc + "\\"
            + Esc + "]133;AB\a" + Esc + "]633;A\a" + Esc + "P133;A" + Esc + "\\";

        foreach (byte one in Encoding.UTF8.GetBytes(output))
        {
            filter.Pass([one]).Length.ShouldBe(0);
        }

        told.ShouldBe([ShellMark.Prompt, ShellMark.Command, ShellMark.Prompt]);
    }

    /// <summary>A link's address is dropped, so that no link is ever kept or opened; its text is only text.</summary>
    [Fact]
    public void A_link_is_its_text() =>
        Passed(Esc + "]8;id=1;https://example.invalid/" + Esc + "\\link" + Esc + "]8;;" + Esc + "\\").ShouldBe("link");

    [Theory]
    [InlineData("]4;1;?", "]4;1;?")]
    [InlineData("]4;1;?;255;?", "]4;1;?;255;?")]
    [InlineData("]10;?", "]10;?")]
    [InlineData("]10;?;?", "]10;?;?")]
    [InlineData("]11;?", "]11;?")]
    [InlineData("]12;?", "]12;?")]
    [InlineData("P$qm", "P$qm")]
    [InlineData("P$q q", "P$q q")]
    [InlineData("P$qEVIL", "")]
    [InlineData("P$q$~", "")]
    [InlineData("]4;1;?;2;red", "")]
    [InlineData("]10;?;EVIL", "")]
    public void Only_whole_questions_with_known_words_are_asked_of_the_engine(string asked, string passed)
    {
        string whole = passed.Length == 0 ? string.Empty : Esc + passed + Esc + "\\";

        Passed(Esc + asked + Esc + "\\").ShouldBe(whole);
        Passed(Esc + asked + "\u009c").ShouldBe(whole);
    }

    /// <summary>AC-13b: a name Saffron doesn't know is not passed on, so it is never said back. The clipboard's is one of those.</summary>
    [Fact]
    public void Only_known_capabilities_are_asked()
    {
        Passed($"{Esc}P+q{Hex("Co")};{Hex("EVIL")};{Hex("RGB")}{Esc}\\").ShouldBe($"{Esc}P+q{Hex("Co")};{Hex("RGB")}{Esc}\\");
        Passed($"{Esc}P+q{Hex("Ms")}{Esc}\\").ShouldBeEmpty();
        Passed($"{Esc}P+q{Hex("EVIL;touch x")}{Esc}\\").ShouldBeEmpty();
        Passed($"{Esc}P+qzz;4{Esc}\\").ShouldBeEmpty();
    }

    /// <summary>Several modes in one sequence: those allowed are kept.</summary>
    [Fact]
    public void A_list_of_modes_keeps_the_allowed_ones() => Passed(Esc + "[?3;1049;40;2004h").ShouldBe(Esc + "[?1049;2004h");

    /// <summary>A mode Saffron drops is said to be unknown, or a program would count on it.</summary>
    [Theory]
    [InlineData("?2048", "?2048;0$y")]
    [InlineData("?3", "?3;0$y")]
    [InlineData("12", "12;0$y")]
    public void A_mode_that_is_not_there_is_answered_as_unknown(string mode, string answer)
    {
        OutputFilter filter = new();
        List<string> answers = [];
        filter.Answered += answers.Add;

        Text(filter.Pass(Bytes($"{Esc}[{mode}$p"))).ShouldBeEmpty();

        answers.ShouldBe([Esc + "[" + answer]);
    }

    [Theory]
    [InlineData("\u0084", Esc + "D")]
    [InlineData("\u0085", Esc + "E")]
    [InlineData("\u008d", Esc + "M")]
    [InlineData("\u009b31m", Esc + "[31m")]
    [InlineData("\u009d10;?\u009c", Esc + "]10;?" + Esc + "\\")]
    [InlineData("\u009d52;c;?\u009c", "")]
    [InlineData("\u0090qEVIL\u009c", "")]
    [InlineData("\u009f\u009eEVIL\u009c", "")]
    [InlineData("\u0080\u0099", "")]
    public void The_one_character_forms_are_the_same_as_the_two(string output, string passed) => Passed(output).ShouldBe(passed);

    [Fact]
    public void Every_place_a_read_can_end_gives_the_same()
    {
        string all = string.Concat("a", Esc, "[31mb", Esc, "]52;c;EVIL", Esc, "\\c", Esc, "]10;?\ad", "\u009b1mé漢👍", Esc, "P+q", Hex("Co"), Esc, "\\e", Esc, "[?3;25hf\u009d2;EVIL\u009cg", Esc, "(0h");
        byte[] bytes = Bytes(all);
        string whole = Passed(all);

        for (int cut = 0; cut <= bytes.Length; cut++)
        {
            OutputFilter filter = new();
            byte[] first = [.. filter.Pass(bytes.AsSpan(0, cut))];
            Text([.. first, .. filter.Pass(bytes.AsSpan(cut))]).ShouldBe(whole, cut.ToString(CultureInfo.InvariantCulture));
        }

        OutputFilter slow = new();
        List<byte> passed = [];
        foreach (byte one in bytes)
        {
            passed.AddRange(slow.Pass([one]));
        }

        Text([.. passed]).ShouldBe(whole);
        whole.ShouldNotContain("EVIL");
    }

    [Theory]
    [InlineData("a" + Esc + "[31\u0018b", "ab")]
    [InlineData("a" + Esc + "]52;c;EV\u0018b", "ab")]
    [InlineData("a" + Esc + "]52;c;EV\u001ab", "ab")]
    [InlineData("a" + Esc + "]2;EVIL" + Esc + "[31mb", "a" + Esc + "[31mb")]
    [InlineData("a" + Esc + Esc + "[31mb", "a" + Esc + "[31mb")]
    [InlineData("a" + Esc + "[3" + Esc + "[31mb", "a" + Esc + "[31mb")]
    [InlineData("a" + Esc + "[3\n1mb", "a\n" + Esc + "[31mb")]
    [InlineData("a" + Esc + "[31\u00e9b", "a\u00e9b")]
    [InlineData("a" + Esc + "[3$1mb", "ab")]
    public void A_sequence_cut_short_or_broken_does_no_harm(string output, string passed) => Passed(output).ShouldBe(passed);

    /// <summary>AC-7a: the length of a sequence is capped, and what is past the cap is dropped, not kept.</summary>
    [Fact]
    public void An_endless_sequence_is_dropped_and_kept_nowhere()
    {
        OutputFilter filter = new();
        byte[] block = Bytes(new string('9', 100_000));

        filter.Pass(Bytes("a" + Esc + "]10;"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 100; index++)
        {
            filter.Pass(block).Length.ShouldBe(0);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(1024 * 1024);
        Text(filter.Pass(Bytes("\ab"))).ShouldBe("b");
        Passed(Esc + "[" + new string('9', 100_000) + "mb").ShouldBe("b");
    }

    /// <summary>The engine keeps every underline colour it has ever seen, for all shells: past the cap a new one is left out, and the rest of its sequence stays.</summary>
    [Fact]
    public void Endless_underline_colours_are_left_out_past_the_cap()
    {
        OutputFilter filter = new(new UnderlineColours(2));

        Text(filter.Pass(Bytes(Esc + "[4;58;2;1;2;3;31m"))).ShouldBe(Esc + "[4;58;2;1;2;3;31m");
        Text(filter.Pass(Bytes(Esc + "[58:2::9:9:9m"))).ShouldBe(Esc + "[58:2::9:9:9m");
        Text(filter.Pass(Bytes(Esc + "[4;58;2;7;7;7;31m"))).ShouldBe(Esc + "[4;31m");
        Text(filter.Pass(Bytes(Esc + "[1;58:2::7:7:7m"))).ShouldBe(Esc + "[1m");
        Text(filter.Pass(Bytes(Esc + "[58;2;7;7;7m"))).ShouldBeEmpty();
        Text(filter.Pass(Bytes(Esc + "[58;2;1;2;3m"))).ShouldBe(Esc + "[58;2;1;2;3m");
        Text(filter.Pass(Bytes(Esc + "[38;5;58;1m"))).ShouldBe(Esc + "[38;5;58;1m", "58 is a colour's number here");
        Text(filter.Pass(Bytes(Esc + "[58;5;7m"))).ShouldBe(Esc + "[58;5;7m", "one of the 256 is bounded by itself");
    }

    /// <summary>AC-15 (c) and (d): the filter says, in order, when a program turns bracketed paste on and off, which is how a prompt that came back is known.</summary>
    [Fact]
    public void Bracketed_paste_is_said_in_order()
    {
        OutputFilter filter = new();
        List<bool> said = [];
        filter.BracketedPasteSet += said.Add;

        filter.Pass(Bytes(Esc + "[?2004h" + Esc + "[?25;2004l" + "\u009b?2004h" + Esc + "c" + Esc + "[?20040h"));

        said.ShouldBe([true, false, true, false]);
    }

    private static string Hex(string name) => Convert.ToHexStringLower(Encoding.ASCII.GetBytes(name));

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);

    private static string Passed(string output) => Text(new OutputFilter().Pass(Bytes(output)));
}
