using System.Text.Json;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0039, AC-16 and AC-17: what is taken from a server's answer, and what is not.</summary>
public sealed class ServerMessagesTests
{
    [Fact]
    public void Texts_are_joined_and_anything_else_is_named_and_not_passed_on()
    {
        ConnectionAnswer answer = Answer("""
            {"content":[{"type":"text","text":"one"},{"type":"image","mimeType":"image/png","data":"SECRETDATA"},{"type":"audio","data":"SECRETDATA"},
            {"type":"resource_link","uri":"file:///a","name":"A"},{"type":"resource","resource":{"uri":"file:///b","text":"SECRETDATA"}},{"type":"new"},7,{"type":"text","text":"two"}]}
            """).ShouldNotBeNull();

        answer.Text.Split('\n').ShouldBe(
        [
            "one", "[An image, not shown: image/png]", "[A sound, not passed on]", "[A link to a file, not opened: file:///a]",
            "[A file, not passed on: file:///b]", "[Something Saffron does not know, not passed on]", "[Something Saffron does not know, not passed on]", "two",
        ]);
        (answer.IsError, answer.CutNotice).ShouldBe((false, null));
    }

    [Fact]
    public void Structured_content_is_used_only_when_there_is_nothing_else()
    {
        Answer("""{"content":[],"structuredContent":{"a":1}}""")!.Text.ShouldBe("""{"a":1}""");
        Answer("""{"content":[{"type":"text","text":"one"}],"structuredContent":{"a":1}}""")!.Text.ShouldBe("one");
        Answer("{}")!.Text.ShouldBeEmpty();
    }

    [Fact]
    public void A_long_result_is_cut_and_says_so()
    {
        ConnectionAnswer whole = Answer(Json(new string('x', 30_000)))!;
        ConnectionAnswer cut = Answer(Json(new string('x', 30_001)))!;
        ConnectionAnswer halved = Answer(Json(new string('x', 29_999) + "\U0001F600"))!;

        (whole.Text.Length, whole.CutNotice).ShouldBe((30_000, null));
        cut.Text.Length.ShouldBe(30_000);
        cut.CutNotice.ShouldBe("Saffron cut this result: the first 30,000 of 30,001 characters are here.");
        (halved.Text.Length, halved.FullLength).ShouldBe((29_999, 30_001));

        static string Json(string text) => JsonSerializer.Serialize(new { content = new[] { new { type = "text", text } } });
    }

    /// <summary>Infosec over stream A, F-4: 4 MB of the smallest parts grew to some 200 MB, each named by a sentence of Saffron's.</summary>
    [Fact]
    public void An_answer_of_a_million_parts_is_not_built_past_the_limit()
    {
        using JsonDocument document = JsonDocument.Parse("{\"content\":[" + string.Join(',', Enumerable.Repeat("7", 1_000_000)) + "]}");
        long before = GC.GetAllocatedBytesForCurrentThread();

        ConnectionAnswer answer = ServerMessages.Answer(document.RootElement).ShouldNotBeNull();

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(4 * 1024 * 1024);
        answer.Text.Length.ShouldBeLessThanOrEqualTo(ConnectionLimits.ResultLength);
        answer.CutNotice.ShouldNotBeNull();
    }

    [Fact]
    public void At_most_1000_parts_are_shown_and_the_rest_are_counted()
    {
        string json = "{\"content\":[" + string.Join(',', Enumerable.Repeat("{\"type\":\"text\",\"text\":\"a\\n\"}", 1500)) + "]}";

        ConnectionAnswer answer = Answer(json)!;

        answer.Text.ShouldBe(string.Join('\n', Enumerable.Repeat("a\n", 1000)));
        answer.FullLength.ShouldBe((1500 * 3) - 1);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{\"content\":\"text\"}")]
    public void What_is_not_a_result_is_none(string json) => Answer(json).ShouldBeNull();

    /// <summary>
    /// What a thread's allowance is tied to: every part of what was approved, the end of a description that is cut included.
    /// </summary>
    [Fact]
    public void A_definition_is_another_when_any_part_of_it_is()
    {
        string described = new('a', ConnectionLimits.DescriptionLength);
        string first = DefinitionOf("n", described + "1", "{\"type\":\"object\"}", "server");

        DefinitionOf("n", described + "1", "{\"type\":\"object\"}", "server").ShouldBe(first);
        new[]
        {
            first,
            DefinitionOf("m", described + "1", "{\"type\":\"object\"}", "server"),
            DefinitionOf("n", described + "2", "{\"type\":\"object\"}", "server"),
            DefinitionOf("n", described + "1", "{\"type\":\"object\",\"properties\":{}}", "server"),
            DefinitionOf("n", described + "1", "{\"type\":\"object\"}", "other"),
        }.ShouldBeUnique();
        Digest.Of(["ab", "c"]).ShouldNotBe(Digest.Of(["a", "bc"]));
    }

    private static string DefinitionOf(string name, string description, string schema, string definedBy)
    {
        using JsonDocument document = JsonDocument.Parse($"{{\"tools\":[{{\"name\":\"{name}\",\"description\":\"{description}\",\"inputSchema\":{schema}}}]}}");
        return ServerMessages.Page(document.RootElement, 1, definedBy).ShouldNotBeNull().Tools.ShouldHaveSingleItem().Definition;
    }

    private static ConnectionAnswer? Answer(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return ServerMessages.Answer(document.RootElement);
    }
}
