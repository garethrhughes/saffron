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

    /// <summary>Security, L-2: a name is drawn beside Saffron's own words and is a key in the user's file, so only plain ones are offered.</summary>
    [Theory]
    [InlineData("a", true)]
    [InlineData("Send_mail-2/v1.0", true)]
    [InlineData("a b", false)]
    [InlineData("find: allowed", false)]
    [InlineData("n\u00F6tes", false)]
    [InlineData("find\u200B", false)]
    [InlineData("find\n", false)]
    [InlineData("\u0430ppend", false)]
    public void Only_a_tool_with_a_plain_name_is_offered(string name, bool offered)
    {
        ToolPage page = PageOf(new { name, inputSchema = new { type = "object" } });

        (page.Tools.Count, page.LeftOut).ShouldBe(offered ? (1, 0) : (0, 1));
    }

    /// <summary>Security, M-1: what changed can be told apart, also past the cut of a long description.</summary>
    [Fact]
    public void A_description_and_what_a_tool_takes_have_digests_of_their_own()
    {
        ReadTool one = Read(new string('d', 4096) + "1", "object");
        ReadTool described = Read(new string('d', 4096) + "2", "object");
        ReadTool takes = Read(new string('d', 4096) + "1", "string");

        (described.DescriptionDigest == one.DescriptionDigest, described.SchemaDigest == one.SchemaDigest).ShouldBe((false, true));
        (takes.DescriptionDigest == one.DescriptionDigest, takes.SchemaDigest == one.SchemaDigest).ShouldBe((true, false));
        (one.Description, one.DescriptionIsCut).ShouldBe((new string('d', 4096), true));
        Read(new string('d', 4096), "object").DescriptionIsCut.ShouldBeFalse();

        static ReadTool Read(string description, string type) => PageOf(new { name = "find", description, inputSchema = new { type } }).Tools.ShouldHaveSingleItem();
    }

    private static ToolPage PageOf(object tool) =>
        ServerMessages.Page(JsonSerializer.SerializeToElement(new { tools = new[] { tool } }), 1, "by").ShouldNotBeNull();

    private static ConnectionAnswer? Answer(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return ServerMessages.Answer(document.RootElement);
    }
}
