using System.Text.RegularExpressions;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0039, AC-3: V6's naming rule, with the cases of the spike's <c>cli/naming.py</c>.</summary>
public sealed partial class ConnectionToolNamesTests
{
    /// <summary>What a runtime puts before a bridge tool's name: 21 characters, of the 128 it takes in all.</summary>
    private const int RuntimePrefix = 21;

    private static readonly string[] Connections = ["a", "a-b", "b", "run", new('a', 32)];

    [GeneratedRegex("^[a-zA-Z0-9_-]+\\z")]
    private static partial Regex Allowed();

    /// <summary>Each expected name was printed by the spike's <c>cli/naming.py</c>, so the port is held to it and not to itself.</summary>
    [Theory]
    [InlineData("a", "scan", "a__scan")]
    [InlineData("a-b", "Scan_all-2", "a-b__Scan_all-2")]
    [InlineData("c", "a.b", "c__a_b-h2e7336dc8eba87ef")]
    [InlineData("c", "", "c__-he3b0c44298fc1c14")]
    [InlineData("c", "a__b", "c__a__b")]
    [InlineData("c", "scan-h0123456789abcdef", "c__scan-h0123456789abcdef-hf9c38ca27f5d0b3a")]
    [InlineData("c", "scan-h0123456789ABCDEF", "c__scan-h0123456789ABCDEF")]
    [InlineData("c", "naïve", "c__na_ve-hf86fd89de87a848a")]
    [InlineData("c", "x\U0001F600y", "c__x_y-hd506f8eb09b320da")]
    [InlineData("c", "scan\n", "c__scan_-ha0d5b1d283deb366")]
    public void A_name_is_the_one_the_spike_gives(string connection, string tool, string expected) =>
        ConnectionToolNames.For(connection, tool).ShouldBe(expected);

    [Fact]
    public void A_name_of_73_is_kept_and_one_of_74_is_shortened()
    {
        ConnectionToolNames.For("c", new string('x', 73)).ShouldBe("c__" + new string('x', 73));

        string shortened = ConnectionToolNames.For("c", new string('x', 74));

        shortened.ShouldStartWith("c__" + new string('x', 55) + "-h");
        shortened.Length.ShouldBe(3 + 55 + 2 + 16);
    }

    [Fact]
    public void No_two_tools_get_one_name_none_is_too_long_and_none_is_a_name_of_the_bridges_own()
    {
        const string Alphabet = "ab_-.A/ é";
        Random random = new(6);
        HashSet<string> tools = [string.Empty];
        string[] last = [string.Empty];
        for (int length = 1; length <= 4; length++)
        {
            last = [.. last.SelectMany(start => Alphabet.Select(next => start + next))];
            tools.UnionWith(last);
        }

        tools.UnionWith(Enumerable.Range(60, 140).Select(length => new string('x', length)));
        tools.UnionWith(Enumerable.Range(0, 20_000).Select(_ => new string([.. Enumerable.Range(0, random.Next(50, 131)).Select(_ => Alphabet[random.Next(Alphabet.Length)])])));

        // A server that copies the rule's own output.
        tools.UnionWith(tools.Take(5000).Select(tool => ConnectionToolNames.For("a", tool)[3..]).ToList());

        Dictionary<string, (string, string)> seen = new(StringComparer.Ordinal);
        foreach (string connection in Connections)
        {
            foreach (string tool in tools)
            {
                string name = ConnectionToolNames.For(connection, tool);
                (RuntimePrefix + name.Length).ShouldBeLessThanOrEqualTo(128);
                Allowed().IsMatch(name).ShouldBeTrue(name);
                name.Contains("__", StringComparison.Ordinal).ShouldBeTrue(name);
                seen.TryAdd(name, (connection, tool)).ShouldBeTrue(name);
            }
        }

        seen.Count.ShouldBeGreaterThan(100_000);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("0", true)]
    [InlineData("a-b9", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456", false)]
    [InlineData("", false)]
    [InlineData("-a", false)]
    [InlineData("a-", false)]
    [InlineData("a_b", false)]
    [InlineData("A", false)]
    [InlineData("a\n", false)]
    [InlineData("é", false)]
    public void An_id_is_1_to_32_letters_digits_and_hyphens_and_starts_and_ends_with_no_hyphen(string id, bool good)
    {
        ConnectionToolNames.IsId(id).ShouldBe(good);
        if (!good)
        {
            Should.Throw<ArgumentException>(() => ConnectionToolNames.For(id, "scan"));
        }
    }
}
