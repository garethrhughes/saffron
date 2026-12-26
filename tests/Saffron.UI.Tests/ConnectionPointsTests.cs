using Saffron.Contracts.Connections;
using Saffron.UI.Settings;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What was one paragraph is one fact on each line, and none is lost on the way (DQ-315).</summary>
public sealed class ConnectionPointsTests
{
    public static TheoryData<string, int> Texts => new()
    {
        { ConnectionWords.ValueReach, 3 },
        { ConnectionWords.KeyReach("mcp.example.com:8443"), 4 },
        { ConnectionWords.ImportReach, 3 },
        { "One sentence.", 1 },
    };

    [Theory]
    [MemberData(nameof(Texts))]
    public void Every_sentence_is_a_point(string text, int count)
    {
        IReadOnlyList<string> points = ConnectionSentences.Points(text);

        points.Count.ShouldBe(count);
        string.Join(" ", points).ShouldBe(text);
        points.ShouldAllBe(point => point.EndsWith('.'));
    }
}
