using System.Diagnostics;
using System.Runtime.Versioning;
using Saffron.UI.Settings;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Issue #86, AC-34: a line is split as <c>sh</c> splits it, or not at all.</summary>
[SupportedOSPlatform("linux")]
public sealed class CommandLineTextTests
{
    public static TheoryData<string> Understood =>
    [
        "npx -y @squirrelnotes.app/mcp-embeddings",
        "  npx\t-y   pkg  ",
        "npx 'a b' \"c d\" e\\ f",
        "npx 'it'\"'\"'s' \"a\\\"b\\\\c\\d\" 'a\\b'",
        "npx a\\\n b \\\n c",
        "npx \"a\\\nb\"",
        "npx \"~\" '~/x' a~b --at=~x \\~ x#y 'a#' \\#",
        "npx \"a;b|c&d<e>f(g)*?[h]{i}!\" '$HOME `x`' \\$x",
        "TOKEN=\"a b\" env B=c npx",
        "npx a=b,c:d ] ^ % @ + - _ . /",
        "npx ü 'ß \u00a0'",
    ];

    [Theory]
    [MemberData(nameof(Understood))]
    public async Task A_line_that_is_understood_has_the_words_of_sh(string line)
    {
        CommandLineText read = CommandLineText.Read(line);

        read.Problem.ShouldBe(CommandLineProblem.None);

        // Behind a word of its own, so that a setting in front is a word here too.
        ProcessStartInfo start = new("/bin/sh", ["-c", "printf '%s\\n' " + line]) { RedirectStandardOutput = true };
        start.Environment["LC_ALL"] = "C.UTF-8";
        using Process shell = Process.Start(start)!;
        string said = await shell.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await shell.WaitForExitAsync(TestContext.Current.CancellationToken);
        string.Concat(read.Words.Select(word => word.Text + "\n")).ShouldBe(said);
        read.Words.ShouldAllBe(word => word.End > word.Start && !CommandLineText.IsBetween(line[word.Start]));
        read.Words[0].ToString().ShouldBe(nameof(CommandWord));
    }

    [Theory]
    [InlineData("npx $HOME", "$")]
    [InlineData("npx \"$HOME\"", "$")]
    [InlineData("npx `x`", "`")]
    [InlineData("npx \"`x`\"", "`")]
    [InlineData("~/bin/npx x", "~")]
    [InlineData("npx ~", "~")]
    [InlineData("TOKEN=~/x npx", "~")]
    [InlineData("P=/a:~/x npx", "~")]
    [InlineData("npx *.js", "*")]
    [InlineData("npx a?", "?")]
    [InlineData("npx [a]", "[")]
    [InlineData("npx {a,b}", "{")]
    [InlineData("npx a}", "}")]
    [InlineData("npx (a", "(")]
    [InlineData("npx a)", ")")]
    [InlineData("! npx", "!")]
    [InlineData("npx x | tee", "|")]
    [InlineData("npx x; ls", ";")]
    [InlineData("npx x && ls", "&")]
    [InlineData("npx x &", "&")]
    [InlineData("npx <in", "<")]
    [InlineData("npx 2>out", ">")]
    [InlineData("npx x # y", "#")]
    [InlineData("npx x\nls", "a line break")]
    [InlineData("npx x\r\nls", "a line break")]
    [InlineData("npx\u00a0-y", "a space that isn't an ordinary one (U+00A0)")]
    [InlineData("npx \0", "a space that isn't an ordinary one (U+0000)")]
    public void A_sign_of_the_shell_is_named_and_nothing_is_split(string line, string sign)
    {
        CommandLineText read = CommandLineText.Read(line);

        (read.Problem, read.Sign, read.Words.Count).ShouldBe((CommandLineProblem.Sign, sign, 0));
    }

    [Theory]
    [InlineData("npx 'a", nameof(CommandLineProblem.Open))]
    [InlineData("npx \"a", nameof(CommandLineProblem.Open))]
    [InlineData("npx \"a\\", nameof(CommandLineProblem.Open))]
    [InlineData("npx a\\", nameof(CommandLineProblem.Open))]
    [InlineData("npx ''", nameof(CommandLineProblem.NotALine))]
    [InlineData("npx \" \"", nameof(CommandLineProblem.NotALine))]
    [InlineData("npx 'a\nb'", nameof(CommandLineProblem.NotALine))]
    [InlineData("npx 'a\u2028b'", nameof(CommandLineProblem.NotALine))]
    [InlineData("npx a\\\rb", nameof(CommandLineProblem.NotALine))]
    public void What_the_form_could_not_hold_is_not_split(string line, string problem)
    {
        CommandLineText read = CommandLineText.Read(line);

        (read.Problem.ToString(), read.Sign, read.Words.Count).ShouldBe((problem, "", 0));
    }

    [Fact]
    public void A_line_can_be_too_long_and_can_begin_after_what_was_read()
    {
        CommandLineText.Read("npx " + new string('a', CommandLineText.MostCharacters)).Problem.ShouldBe(CommandLineProblem.TooLong);
        CommandLineText.Read(new string('a', CommandLineText.MostCharacters)).Problem.ShouldBe(CommandLineProblem.None);
        CommandLineText.Read("/my (app)/x -y", from: 11).Words.ShouldBe([new CommandWord("-y", 12, 14)]);
    }
}
