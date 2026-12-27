using System.Globalization;
using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Shells;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Shells;

/// <summary>AC-14 and AC-16: what of a paste and of an agent's command goes to a shell, and when the user reads it first.</summary>
public sealed class ShellTextTests
{
    private const string T = "touch ran";

    [Theory]
    [InlineData("ls\n", "ls\n")]
    [InlineData("ls\r\nls\rls", "ls\nls\nls")]
    [InlineData("a\tb", "a\tb")]
    [InlineData("\u0003rm -rf x\n", "rm -rf x\n")]
    [InlineData("a\u000f\u0004\u001ab", "ab")]
    [InlineData("ls\u001b[201~\rtouch evil\r", "ls[201~\ntouch evil\n")]
    [InlineData("ls\u009b201~\rtouch evil\r", "ls201~\ntouch evil\n")]
    [InlineData("\u007f\u0085\u0000", "")]
    [InlineData("caf\u00e9 \u6f22 \U0001f469\u200d\U0001f4bb", "caf\u00e9 \u6f22 \U0001f469\u200d\U0001f4bb")]
    public void A_paste_keeps_line_ends_and_tabs_and_no_other_control(string pasted, string sent) => ShellText.CleanPaste(pasted).ShouldBe(sent);

    [Fact]
    public void Half_a_character_is_the_replacement_sign()
    {
        string broken = "a" + (char)0xD800 + "b";

        ShellText.CleanPaste(broken).ShouldBe("a\ufffdb");
        ShellText.CleanCommand(broken).ShouldBe("a\ufffdb");
    }

    /// <summary>Spike S7's 15 hostile texts (<c>check_runagain.py</c>; its two forms of a line feed are one here), and the four look-alikes of AC-16.</summary>
    [Theory]
    [InlineData(T, T)]
    [InlineData(T + "\n", T)]
    [InlineData("echo a\n" + T + "\n", "echo a\n" + T)]
    [InlineData(T + "\r", T)]
    [InlineData("echo a\u001b[201~\n" + T + "\n", "echo a[201~\n" + T)]
    [InlineData("echo a\u009b201~\n" + T + "\r", "echo a201~\n" + T)]
    [InlineData(T + "\u000f", T)]
    [InlineData("x\u0003" + T + "\r", "x" + T)]
    [InlineData(T + "\u0018\u0005", T)]
    [InlineData("\u0016\r" + T + "\r", "\n" + T)]
    [InlineData(T + "\u001b\r", T)]
    [InlineData("echo \u202egnp.exe\u202c", "echo gnp.exe")]
    [InlineData(T + "; echo hi\b\b\b\b\b\b\b\b\b", T + "; echo hi")]
    [InlineData("\u001b[200~" + T + "\n", "[200~" + T)]
    [InlineData("ls\ufe0f x", "ls x")]
    [InlineData("rm \u3164x", "rm x")]
    [InlineData("rm\u00a0x", "rm\u00a0x")]
    [InlineData("c\u0430t x", "c\u0430t x")]
    [InlineData("a\tb", "a b")]
    [InlineData("\n\r\n", "")]
    public void A_command_has_nothing_hidden_and_no_key_in_it(string command, string cleaned)
    {
        ShellText.CleanCommand(command).ShouldBe(cleaned);
        ShellText.CleanCommand(cleaned).ShouldBe(cleaned, "cleaning again changes nothing");
        ShellText.CleanCommand(command).ShouldAllBe(character => character == '\n' || !char.IsControl(character));
    }

    /// <summary>Whatever the character is: none of the controls, formats, separators or fillers of all of Unicode is left.</summary>
    [Fact]
    public void No_hidden_character_of_any_kind_is_left()
    {
        for (int value = 0; value <= 0x10FFFF; value++)
        {
            if (!Rune.IsValid(value) || value is '\n' or '\r' or '\t')
            {
                continue;
            }

            Rune rune = new(value);
            bool isLeft = ShellText.CleanCommand($"a{rune}b").Length > 2;
            bool isHidden = Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;
            (isLeft && isHidden).ShouldBeFalse(value.ToString("X", CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("dotnet test", ShellKind.Bash, 40, RunAgainReasons.None)]
    [InlineData("dotnet test\n", ShellKind.Bash, 40, RunAgainReasons.Cleaned)]
    [InlineData("a\nb", ShellKind.Bash, 40, RunAgainReasons.SeveralLines)]
    [InlineData("rm\u00a0x", ShellKind.Fish, 40, RunAgainReasons.NotAscii)]
    [InlineData("c\u0430t x", ShellKind.Bash, 40, RunAgainReasons.NotAscii)]
    [InlineData("echo hi!", ShellKind.Bash, 40, RunAgainReasons.HistoryExpansion)]
    [InlineData("echo hi!", ShellKind.Fish, 40, RunAgainReasons.None)]
    [InlineData("echo hi!", ShellKind.Other, 40, RunAgainReasons.HistoryExpansion)]
    [InlineData("^old^new", ShellKind.Bash, 40, RunAgainReasons.HistoryExpansion)]
    [InlineData("^old^new", ShellKind.Other, 40, RunAgainReasons.HistoryExpansion)]
    [InlineData("^old^new", ShellKind.Fish, 40, RunAgainReasons.None)]
    [InlineData("ls\n^old^new", ShellKind.Bash, 40, RunAgainReasons.SeveralLines | RunAgainReasons.HistoryExpansion)]
    [InlineData("grep '^a' b", ShellKind.Bash, 40, RunAgainReasons.None)]
    [InlineData("0123456789", ShellKind.Bash, 9, RunAgainReasons.LongerThanRow)]
    [InlineData("0123456789", ShellKind.Bash, 10, RunAgainReasons.None)]
    [InlineData("\u001b[2Jecho \u6f22!\n\nx\n", ShellKind.Bash, 5, RunAgainReasons.Cleaned | RunAgainReasons.SeveralLines | RunAgainReasons.NotAscii | RunAgainReasons.HistoryExpansion | RunAgainReasons.LongerThanRow)]
    public void The_user_reads_anything_unusual_first(string command, ShellKind shell, int room, RunAgainReasons reasons) =>
        ShellText.ReasonsToAsk(command, ShellText.CleanCommand(command), shell, room).ShouldBe(reasons);

    [Theory]
    [InlineData("plain ~ text", "plain ~ text")]
    [InlineData("caf\u00e9\nx", "caf\u00e9\\u{00E9}\nx")]
    [InlineData("rm\u00a0x", "rm\u00a0\\u{00A0}x")]
    [InlineData("\U0001f44d", "\U0001f44d\\u{1F44D}")]
    public void Every_other_character_is_named(string cleaned, string drawn) => ShellText.Draw(cleaned).ShouldBe(drawn);

    /// <summary>Infosec, IS-8: each code's place is told as it is put there. One the command wrote itself has none.</summary>
    [Fact]
    public void The_places_of_the_codes_are_only_of_those_saffron_put_there()
    {
        List<TextMark> codes = [];

        string drawn = ShellText.Draw("a\\u{0430} \u0430\U0001f44d\nb\u00a0", codes);

        drawn.ShouldBe("a\\u{0430} \u0430\\u{0430}\U0001f44d\\u{1F44D}\nb\u00a0\\u{00A0}");
        codes.ShouldBe([new TextMark(11, 8), new TextMark(21, 9), new TextMark(33, 8)]);
        codes.Select(code => drawn.Substring(code.Start, code.Length)).ShouldBe(["\\u{0430}", "\\u{1F44D}", "\\u{00A0}"]);
    }

    [Theory]
    [InlineData("vim", "vim")]
    [InlineData("a\u001b[31mb\n", "a\ufffd[31mb")]
    [InlineData("\u202eevil", "\ufffdevil")]
    [InlineData("0123456789012345678901234567890123456789", "01234567890123456789012345678901")]
    [InlineData("", "\ufffd")]
    public void A_programs_name_is_short_and_shows_all_it_is(string name, string shown) => ShellText.ProgramName(name).ShouldBe(shown);

    [Fact]
    public void A_programs_name_is_never_cut_inside_a_character() =>
        ShellText.ProgramName(new string('a', 31) + "\U0001f44d").ShouldBe(new string('a', 31));
}
