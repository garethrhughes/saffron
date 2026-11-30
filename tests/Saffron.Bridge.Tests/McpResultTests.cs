using System.Text.Json;
using System.Text.Json.Nodes;
using Saffron.Bridge.Protocol.Mcp;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>Feature 0003, section 2.3 and departure Y-2: what the bridge answers the CLI's MCP client with.</summary>
public sealed class McpResultTests
{
    private static readonly ServerInfo Server = new("saffron-bridge", "1.0.0");

    [Fact]
    public void The_discover_answer_has_the_shape_y2_names()
    {
        string json = JsonSerializer.Serialize(McpResults.Discover(Server), McpJsonContext.Default.DiscoverResult);

        json.ShouldBe("""{"supportedVersions":["2026-07-28"],"capabilities":{"tools":{}},"resultType":"complete","_meta":{"io.modelcontextprotocol/serverInfo":{"name":"saffron-bridge","version":"1.0.0"}}}""");
    }

    [Fact]
    public void The_discover_answer_uses_only_names_the_recorded_answer_used()
    {
        JsonObject recorded = RecordedResult("\"server-discover-probe-1\"");
        JsonObject ours = JsonNode.Parse(JsonSerializer.Serialize(McpResults.Discover(Server), McpJsonContext.Default.DiscoverResult))!.AsObject();

        ours.Select(pair => pair.Key).ShouldBeSubsetOf(recorded.Select(pair => pair.Key));
        ours["supportedVersions"]!.ToJsonString().ShouldBe(recorded["supportedVersions"]!.ToJsonString());
        ours["_meta"]!.AsObject().Select(pair => pair.Key).ShouldBe(recorded["_meta"]!.AsObject().Select(pair => pair.Key));
    }

    [Fact]
    public void The_one_tool_is_approve_with_the_input_schema_s3_used()
    {
        string json = JsonSerializer.Serialize(McpResults.ToolsList(Server), McpJsonContext.Default.ToolsListResult);
        JsonObject tool = JsonNode.Parse(json)!["tools"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        JsonObject recordedTool = RecordedResult("0")["tools"]!.AsArray()[0]!.AsObject();

        tool["name"]!.GetValue<string>().ShouldBe(McpResults.ApproveTool);
        tool["inputSchema"]!["properties"]!.ToJsonString().ShouldBe(recordedTool["inputSchema"]!["properties"]!.ToJsonString());
    }

    [Fact]
    public void A_call_result_carries_the_hubs_text_as_one_text_block()
    {
        string json = JsonSerializer.Serialize(McpResults.CallText(Server, """{"behavior":"allow"}"""), McpJsonContext.Default.CallToolResult);
        JsonNode content = JsonNode.Parse(json)!["content"]!.AsArray().ShouldHaveSingleItem()!;

        content["type"]!.GetValue<string>().ShouldBe("text");
        content["text"]!.GetValue<string>().ShouldBe("""{"behavior":"allow"}""");
    }

    /// <summary>The result the CLI was given for the request whose id, as JSON, is <paramref name="idJson"/>, in V2b-1's recording.</summary>
    private static JsonObject RecordedResult(string idJson)
    {
        string path = RepositoryRoot.Combine("tests", "Saffron.Providers.ClaudeCode.Tests", "Fixtures", "bash-mcp-exchange.jsonl");
        return File.ReadLines(path)
            .Select(line => JsonNode.Parse(line)!)
            .Where(line => line["direction"]!.GetValue<string>() == "to_client")
            .Select(line => line["message"]!)
            .Single(message => message["id"]!.ToJsonString() == idJson)["result"]!.AsObject();
    }
}
