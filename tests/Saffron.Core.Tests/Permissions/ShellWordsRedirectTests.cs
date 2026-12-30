using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0054: a blank before <c>/dev/null</c> is read as none (feature 0031's redirects), and nothing else is taken for it.</summary>
public sealed class ShellWordsRedirectTests
{
    [Theory]
    [InlineData("ls > /dev/null", "ls >/dev/null")]
    [InlineData("ls 2> /dev/null", "ls 2>/dev/null")]
    [InlineData("ls >  \t/dev/null", "ls >/dev/null")]
    [InlineData("ls > /dev/null 2>&1", "ls >/dev/null 2>&1")]
    [InlineData("ls 2> /dev/null | head -5", "ls 2>/dev/null | head -5")]
    [InlineData("ls 2> /dev/null|head -5; cat a > /dev/null&& ls", "ls 2>/dev/null|head -5; cat a >/dev/null&& ls")]
    [InlineData("> /dev/null ls", ">/dev/null ls")]
    [InlineData("ls 2 > /dev/null", "ls 2 >/dev/null")]

    // The word after the target is the command's own, and is judged as one.
    [InlineData("ls > /dev/null a b", "ls a b")]
    [InlineData("sort > /dev/null -o f", "sort -o f")]
    [InlineData("ls > /dev/null /dev/zero", "ls /dev/zero")]
    public void A_blank_before_dev_null_changes_nothing(string spaced, string same)
    {
        Read(spaced).ShouldBe(Read(same).ShouldNotBeNull());
        CommandAllowances.Classify(spaced).ShouldBe(CommandAllowances.Classify(same));
    }

    [Theory]
    [InlineData("ls > /dev/nullx")]
    [InlineData("ls > /dev/null/x")]
    [InlineData("ls > /dev/null/../x")]
    [InlineData("ls > /dev/./null")]
    [InlineData("ls > //dev/null")]
    [InlineData("ls > /dev/zero")]
    [InlineData("ls > dev/null")]
    [InlineData("ls > ./dev/null")]
    [InlineData("ls > '/dev/null'")]
    [InlineData("ls > \"/dev/null\"")]
    [InlineData("ls > /dev/null''")]
    [InlineData("ls > /dev/null\"x\"")]
    [InlineData("ls > /dev/nul\\l")]
    [InlineData("ls > /dev/nul?")]
    [InlineData("ls > /dev/null*")]
    [InlineData("ls > $X")]
    [InlineData("ls > /dev/null$X")]
    [InlineData("ls > /dev/{null,x}")]
    [InlineData("ls > a /dev/null")]
    [InlineData("ls > /dev/null > a")]
    [InlineData("ls > /dev/null>a")]
    [InlineData("ls >")]
    [InlineData("ls > ")]
    [InlineData("ls > > /dev/null")]
    [InlineData("ls >\n/dev/null")]
    [InlineData("ls > /dev/null\nls")]
    [InlineData("ls > /dev/null &")]
    [InlineData("ls > /dev/null#x")]
    [InlineData("ls >\u00a0/dev/null")]
    [InlineData("ls >> /dev/null")]
    [InlineData("ls >| /dev/null")]
    [InlineData("ls >& /dev/null")]
    [InlineData("ls 1> /dev/null")]
    [InlineData("ls 3> /dev/null")]
    [InlineData("ls < /dev/null")]
    [InlineData("ls <> /dev/null")]
    [InlineData("ls a> /dev/null")]
    [InlineData("ls 2 >& 1")]
    [InlineData("ls 2>& 1")]
    [InlineData("ls 2> &1")]
    public void Only_dev_null_written_out_is_taken(string command)
    {
        ShellWords.Parts(command).ShouldBeNull();
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    private static string? Read(string command) =>
        ShellWords.Parts(command) is { } parts ? string.Join('\n', parts.Select(part => string.Join('\u001f', part.Select(word => word.ToString())))) : null;
}
