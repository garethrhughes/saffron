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
    public void The_first_tool_is_approve_with_the_input_schema_s3_used()
    {
        string json = JsonSerializer.Serialize(McpResults.ToolsList(Server), McpJsonContext.Default.ToolsListResult);
        JsonObject tool = JsonNode.Parse(json)!["tools"]!.AsArray()[0]!.AsObject();
        JsonObject recordedTool = RecordedResult("0")["tools"]!.AsArray()[0]!.AsObject();

        tool["name"]!.GetValue<string>().ShouldBe(McpResults.ApproveTool);
        tool["inputSchema"]!["properties"]!.ToJsonString().ShouldBe(recordedTool["inputSchema"]!["properties"]!.ToJsonString());
    }

    [Fact]
    public void The_second_tool_is_run_with_bashs_fields_less_the_two_the_sandbox_does_not_have()
    {
        string json = JsonSerializer.Serialize(McpResults.ToolsList(Server), McpJsonContext.Default.ToolsListResult);
        JsonObject tool = JsonNode.Parse(json)!["tools"]!.AsArray()[1]!.AsObject();

        tool["name"]!.GetValue<string>().ShouldBe(McpResults.RunTool);
        tool["inputSchema"]!["properties"]!.AsObject().Select(pair => pair.Key + ":" + pair.Value!["type"]).ShouldBe(["command:string", "description:string", "timeout:number", "network:boolean"]);
        tool["inputSchema"]!["required"]!.ToJsonString().ShouldBe("""["command"]""");
        tool["description"]!.GetValue<string>().ShouldContain("There is no network");
    }

    /// <summary>Feature 0038, AC-5: one path in, and what the answer is worth said in the description.</summary>
    [Fact]
    public void The_third_tool_is_check_saffron_file_with_one_required_path()
    {
        string json = JsonSerializer.Serialize(McpResults.ToolsList(Server), McpJsonContext.Default.ToolsListResult);
        JsonObject tool = JsonNode.Parse(json)!["tools"]!.AsArray()[2]!.AsObject();

        tool["name"]!.GetValue<string>().ShouldBe(McpResults.CheckTool);
        tool["inputSchema"]!["properties"]!.AsObject().Select(pair => pair.Key + ":" + pair.Value!["type"]).ShouldBe(["path:string"]);
        tool["inputSchema"]!["required"]!.ToJsonString().ShouldBe("""["path"]""");
        tool["description"]!.GetValue<string>().ShouldContain("Changes nothing");
        McpResults.IsTool("check_saffron_file").ShouldBeTrue();
    }

    /// <summary>Feature 0039, AC-3: a connection's tools come after the bridge's own, their schemas as the server wrote them; the bridge's names win.</summary>
    [Fact]
    public void Connection_tools_follow_the_bridges_own_and_never_replace_one()
    {
        const string Schema = """{"type":"object","properties":{"q":{"type":["string","null"],"x-y":1}},"additionalProperties":false}""";
        ToolDefinition find = new("notes__find", "Finds a note", JsonElement.Parse(Schema));

        string json = JsonSerializer.Serialize(McpResults.ToolsList(Server, [find with { Name = "approve" }, find]), McpJsonContext.Default.ToolsListResult);

        JsonArray tools = JsonNode.Parse(json)!["tools"]!.AsArray();
        tools.Select(tool => tool!["name"]!.GetValue<string>()).ShouldBe(["approve", "run", "check_saffron_file", "notes__find"]);
        tools[0]!["description"]!.GetValue<string>().ShouldStartWith("Asks Saffron");
        tools[3]!.ToJsonString().ShouldBe($$"""{"name":"notes__find","description":"Finds a note","inputSchema":{{Schema}}}""");
    }

    /// <summary>With no connection the list is to the byte what it was before there were any (AC-3).</summary>
    [Fact]
    public void With_no_connection_the_list_is_as_it_was() =>
        JsonSerializer.Serialize(McpResults.ToolsList(Server), McpJsonContext.Default.ToolsListResult)
            .ShouldContain("""{"name":"approve","description":"Asks Saffron whether a tool call may run.","inputSchema":{"type":"object","properties":{"tool_name":{"type":"string"},"input":{"type":"object"},"tool_use_id":{"type":"string"}},"required":["tool_name","input"]}},{"name":"run",""");

    /// <summary>Feature 0055, AC-18: what is in <c>/tmp</c> may be anyone's of the thread, and some runs don't see it.</summary>
    [Fact]
    public void The_run_tool_says_that_tmp_is_kept_whose_it_is_and_who_does_not_see_it()
    {
        McpResults.RunDescription.ShouldContain(
            "\n- /tmp is kept from one call to the next and shared by this thread's agents. A log there may be another agent's, or old, so by itself it proves nothing. "
            + "A run with the network and a check don't see it: theirs is empty. Restarting Saffron empties it. "
            + "Programs a call started end with it, so a lock or pid file left in /tmp is old.\n");
        McpResults.RunDescription.ShouldNotContain("empty at the start of every call");
    }

    [Fact]
    public void The_run_tool_says_a_command_may_ask_for_the_network_with_a_reason_the_user_approves_each_time()
    {
        // Feature 0024, AC-1: the optional network flag, and the description field as its reason.
        McpResults.RunDescription.ShouldContain(
            "- There is no network unless you pass network: true, with the reason in description; the user approves each such run, and may run it without the network.\n");
    }

    /// <summary>Feature 0055, AC-3.</summary>
    [Fact]
    public void The_run_tool_sends_an_agent_that_has_the_file_tools_to_them_to_change_files()
    {
        RunSays(changesFiles: true).ShouldContain(
            "To read or search files, prefer the Read, Grep and Glob tools. Make and change files with your file tools, never with a command: no here-document, `sed -i` or script "
            + "that writes them.\n\nQuote paths");
    }

    [Fact]
    public void The_run_tool_tells_an_agent_without_them_nothing_of_changing_files()
    {
        string told = RunSays(changesFiles: false);

        told.ShouldContain("To read or search files, prefer the Read, Grep and Glob tools.\n\nQuote paths");
        (told.Contains("Edit", StringComparison.Ordinal), told.Contains("Write", StringComparison.Ordinal), told.Contains("sed", StringComparison.Ordinal)).ShouldBe((false, false, false));
    }

    private static string RunSays(bool changesFiles) =>
        McpResults.ToolsList(Server, [], changesFiles).Tools.Single(tool => tool.Name == McpResults.RunTool).Description;

    [Fact]
    public void The_run_tool_says_the_runtimes_empty_placeholders_are_not_the_projects()
    {
        // Issue #2: git status leaves them out, but a listing still shows them.
        McpResults.RunDescription.ShouldContain(
            "- Empty placeholder files and folders that appear in the working folder as a turn starts (such as an empty .env, package.json or node_modules) "
            + "belong to the agent runtime, not to the project: don't treat them as project files or report them. git status leaves them out, and in a project Saffron removes them after the turn.\n");
    }

    [Fact]
    public void A_failed_call_result_says_isError_and_a_good_one_leaves_it_out()
    {
        JsonSerializer.Serialize(McpResults.CallText(Server, "Exit code 1", isError: true), McpJsonContext.Default.CallToolResult).ShouldContain("\"isError\":true");
        JsonSerializer.Serialize(McpResults.CallText(Server, "ok"), McpJsonContext.Default.CallToolResult).ShouldNotContain("isError");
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
