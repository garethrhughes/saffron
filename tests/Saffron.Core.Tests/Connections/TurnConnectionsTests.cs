using System.Text.Json;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0039, AC-1 to AC-3 and AC-6: which connections an agent has, and which of their tools a turn is offered.</summary>
public sealed class TurnConnectionsTests
{
    private static readonly Dictionary<string, ConnectionSwitch> NoSwitches = [];

    [Fact]
    public void An_agent_has_the_connections_that_name_it_with_its_root()
    {
        ConnectionsRead read = new(
            [
                Connection("one", ConnectionAgent.Assistant),
                Connection("two", new ConnectionAgent(DefinitionRootKind.Saffron, "reviewer")),
                Connection("three", new ConnectionAgent(DefinitionRootKind.Home, "reviewer"), ConnectionAgent.Assistant),
                Connection("four"),
            ],
            []);

        Ids(ConnectionAgent.Assistant).ShouldBe(["one", "three"]);
        Ids(new ConnectionAgent(DefinitionRootKind.Saffron, "reviewer")).ShouldBe(["two"]);
        Ids(new ConnectionAgent(DefinitionRootKind.Home, "reviewer")).ShouldBe(["three"]);
        Ids(new ConnectionAgent(DefinitionRootKind.Project, "reviewer")).ShouldBeEmpty();
        Ids(new ConnectionAgent(DefinitionRootKind.Home, "Reviewer")).ShouldBeEmpty();
        Ids(null).ShouldBeEmpty();

        IEnumerable<string> Ids(ConnectionAgent? agent) => TurnConnections.GrantedTo(read, agent).Granted.Select(connection => connection.Id);
    }

    [Fact]
    public void A_tool_that_is_off_is_left_out_by_the_servers_own_name_and_is_not_counted()
    {
        ConnectionDefinition notes = Connection("notes") with
        {
            Tools = new Dictionary<string, ConnectionSwitch> { ["send.mail"] = ConnectionSwitch.Off, ["read"] = ConnectionSwitch.Allow, ["notes__list"] = ConnectionSwitch.Off },
        };

        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose([notes], [Offer("notes", Tool("notes", "send.mail"), Tool("notes", "read"), Tool("notes", "list"))]);

        tools.Select(tool => (tool.Tool.Tool, tool.Switch)).ShouldBe([("read", ConnectionSwitch.Allow), ("list", ConnectionSwitch.Ask)]);
        left.ShouldBeEmpty();
    }

    [Fact]
    public void A_connection_that_cannot_be_used_is_left_out_with_its_code()
    {
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(
            [Connection("slow"), Connection("good")], [new ConnectionOffer(ConnectionRef.User("slow"), [Tool("slow", "x")], ConnectionCodes.Late), Offer("good", Tool("good", "y"))]);

        tools.Select(tool => tool.Tool.OfferedName).ShouldBe(["good__y"]);
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("slow"), ConnectionCodes.Late)]);
    }

    /// <summary>Only what was asked for is taken, whatever the servers' side gives.</summary>
    [Fact]
    public void An_offer_of_a_connection_that_was_not_granted_is_passed_over()
    {
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(
            [Connection("good")], [Offer("other", Tool("other", "x")), Offer("good", Tool("good", "y"), Tool("other", "z"))]);

        tools.Select(tool => tool.Tool.OfferedName).ShouldBe(["good__y"]);
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("good"), ConnectionLeftOut.SomeTools, 1)]);
    }

    [Fact]
    public void Two_equal_names_are_both_left_out_across_connections_and_when_one_is_off()
    {
        ConnectionTool same = Tool("b", "two") with { OfferedName = "a__one" };
        ConnectionDefinition off = Connection("b") with { Tools = new Dictionary<string, ConnectionSwitch> { ["two"] = ConnectionSwitch.Off } };

        foreach (ConnectionDefinition second in (ConnectionDefinition[])[Connection("b"), off])
        {
            (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(
                [Connection("a"), second], [Offer("a", Tool("a", "one"), Tool("a", "two")), Offer("b", same, Tool("b", "three"))]);

            tools.Select(tool => tool.Tool.OfferedName).ShouldBe(["a__two", "b__three"]);
            left.ShouldContain(new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, 1));
        }
    }

    [Theory]
    [InlineData("run")]
    [InlineData("approve")]
    [InlineData("check_saffron_file")]
    [InlineData("a b")]
    [InlineData("a__\"x")]
    [InlineData("")]
    public void A_name_of_the_bridges_own_or_one_no_runtime_takes_is_left_out(string name)
    {
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose([Connection("a")], [Offer("a", Tool("a", "one") with { OfferedName = name })]);

        tools.ShouldBeEmpty();
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, 1)]);
    }

    [Fact]
    public void The_longest_name_is_107()
    {
        ConnectionTool longest = Tool("a", "one") with { OfferedName = new string('x', 107) };
        TurnConnections.Choose([Connection("a")], [Offer("a", longest)]).Tools.Count.ShouldBe(1);
        TurnConnections.Choose([Connection("a")], [Offer("a", longest with { OfferedName = new string('x', 108) })]).Tools.ShouldBeEmpty();
    }

    /// <summary>What CLI 2.1.355 left out of <c>init</c> with no word said (spikes/v6-connections/RESULT.md, finding 1), and what it took.</summary>
    [Theory]
    [InlineData("""{"type":"object"}""", true)]
    [InlineData("""{"type":"object","properties":{},"additionalProperties":false,"$defs":{"a":{"$ref":"#/$defs/a"}}}""", true)]
    [InlineData("""{"type":"object","properties":{"q.r-s_1":{"type":"string"},"any":true},"required":["q.r-s_1"]}""", true)]
    [InlineData("""{"type":"object","anyOf":[{"required":["a"]}]}""", true)]
    [InlineData("""{}""", false)]
    [InlineData("""{"type":"array"}""", false)]
    [InlineData("""{"type":["object"]}""", false)]
    [InlineData("""{"type":"object","$ref":"#/$defs/a"}""", false)]
    [InlineData("""{"type":"object","properties":[]}""", false)]
    [InlineData("""{"type":"object","properties":{"$filter":{}}}""", false)]
    [InlineData("""{"type":"object","properties":{"a b":{}}}""", false)]
    [InlineData("""{"type":"object","properties":{"":{}}}""", false)]
    [InlineData("""{"type":"object","properties":{"a\n":{}}}""", false)]
    [InlineData("""{"type":"object","properties":{"a":"string"}}""", false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":"text"}}}""", false)]
    [InlineData("""{"type":"object","properties":{"a":{"type":["string","null"]}}}""", true)]
    [InlineData("""{"type":"object","required":"a"}""", false)]
    [InlineData("""{"type":"object","required":[1]}""", false)]
    [InlineData("""{"type":"object","required":["a","a"]}""", false)]
    [InlineData("""{"type":"object","properties":{"half":{"title":"\ud83d"}}}""", false)]
    [InlineData("""[]""", false)]
    [InlineData("""true""", false)]
    public void A_schema_the_runtime_would_drop_is_not_offered(string schema, bool taken) => TurnConnections.IsTakenSchema(JsonElement.Parse(schema)).ShouldBe(taken);

    [Fact]
    public void A_property_name_of_64_is_taken_and_one_of_65_is_not()
    {
        TurnConnections.IsTakenSchema(With(64)).ShouldBeTrue();
        TurnConnections.IsTakenSchema(With(65)).ShouldBeFalse();

        static JsonElement With(int length) => JsonElement.Parse("""{"type":"object","properties":{"NAME":{}}}""".Replace("NAME", new string('a', length), StringComparison.Ordinal));
    }

    [Fact]
    public void A_schema_nested_too_deep_to_be_carried_is_left_out()
    {
        TurnConnections.IsTakenSchema(Nested(ConnectionLimits.SchemaDepth)).ShouldBeTrue();
        TurnConnections.IsTakenSchema(Nested(ConnectionLimits.SchemaDepth + 1)).ShouldBeFalse();

        // The root is a level and so is each array.
        static JsonElement Nested(int levels) => JsonElement.Parse("""{"type":"object","default":""" + new string('[', levels - 1) + new string(']', levels - 1) + "}");
    }

    [Fact]
    public void A_dropped_schema_leaves_the_others_and_is_counted_with_what_the_connection_left_out()
    {
        ConnectionOffer offer = Offer("a", Tool("a", "bad", "{}"), Tool("a", "good")) with { LeftOut = 2 };

        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose([Connection("a")], [offer]);

        tools.Select(tool => tool.Tool.Tool).ShouldBe(["good"]);
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, 3)]);
    }

    [Fact]
    public void A_listing_that_was_not_read_to_its_end_is_said_without_a_count()
    {
        ConnectionOffer offer = Offer("a", Tool("a", "good")) with { LeftOut = 2, Incomplete = true };

        TurnConnections.Choose([Connection("a")], [offer]).LeftOut.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools)]);
    }

    [Fact]
    public void Past_the_turns_number_of_tools_the_rest_are_left_out_and_counted()
    {
        string[] ids = [.. Enumerable.Range(0, 6).Select(number => $"c{number}")];

        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(
            [.. ids.Select(id => Connection(id))], [.. ids.Select(id => Offer(id, [.. Enumerable.Range(0, 90).Select(tool => Tool(id, $"t{tool}"))]))]);

        tools.Count.ShouldBe(ConnectionLimits.TurnTools);
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("c5"), ConnectionLeftOut.SomeTools, 40)]);
    }

    [Fact]
    public void Past_the_turns_room_a_tool_is_left_out_and_a_smaller_one_after_it_still_fits()
    {
        ConnectionTool[] large = [.. Enumerable.Range(0, 9).Select(number => Sized(Tool("a", $"t{number}"), ConnectionLimits.TurnBytes / 8))];

        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose(
            [Connection("a"), Connection("b")], [Offer("a", [.. large[..7], Sized(large[7], (ConnectionLimits.TurnBytes / 8) - 100), large[8]]), Offer("b", Sized(Tool("b", "last"), 100))]);

        tools.Select(tool => tool.Tool.OfferedName).ShouldBe([.. large[..8].Select(tool => tool.OfferedName), "b__last"]);
        tools.Sum(tool => TurnConnections.SizeOf(tool.Tool)).ShouldBe(ConnectionLimits.TurnBytes);
        left.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, 1)]);
    }

    [Fact]
    public void The_table_finds_only_what_was_offered_and_not_dropped()
    {
        OfferedConnectionTool one = new(Tool("a", "one"), ConnectionSwitch.Allow);
        OfferedConnectionTool two = new(Tool("a", "two"), ConnectionSwitch.Ask);
        ConnectionGrant grant = new(ConnectionAgent.Assistant, FromProjectWorkflow: false);
        ConnectionToolTable table = new([one, two], grant);

        table.Grant.ShouldBe(grant);
        ConnectionToolTable.None.Grant.ShouldBeNull();

        table.Offered.Select(tool => (tool.Name, tool.Description)).ShouldBe([("a__one", "What it does"), ("a__two", "What it does")]);
        table.Find("a__one").ShouldBe(one);
        table.Find("one").ShouldBeNull();
        table.Find("A__one").ShouldBeNull();

        table.Drop(["a__one", "a__three"]);

        table.Find("a__one").ShouldBeNull();
        table.Find("a__two").ShouldBe(two);
        table.Offered.Select(tool => tool.Name).ShouldBe(["a__two"]);
    }

    /// <summary>With more tools than were asked for, how many are left out stays not known.</summary>
    [Theory]
    [InlineData(null, 2)]
    [InlineData(3, 5)]
    [InlineData(0, 0)]
    public void Dropped_tools_are_counted_with_those_left_out_before(int? before, int after)
    {
        ConnectionLeftOut[] left = [new(ConnectionRef.User("b"), ConnectionLeftOut.SomeTools, 9), new(ConnectionRef.User("a"), ConnectionCodes.Late), .. before is int count ? [new(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, count)] : Array.Empty<ConnectionLeftOut>()];
        ConnectionToolTable table = new([new(Tool("a", "one"), ConnectionSwitch.Ask), new(Tool("a", "two"), ConnectionSwitch.Ask)], new ConnectionGrant(ConnectionAgent.Assistant, FromProjectWorkflow: false), left);

        table.Drop(["a__one", "a__two", "a__three"]).LeftOut.ShouldBe([new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, after)]);
        table.Drop(["a__one"]).LeftOut.ShouldBeEmpty();
    }

    /// <summary>ADR 0083, amendment 2 (owner, "Always ask me"): the table of a step of a project's workflow has no tool on Allow; one on Off is never on.</summary>
    [Theory]
    [InlineData(true, ConnectionSwitch.Allow, ConnectionSwitch.Ask)]
    [InlineData(true, ConnectionSwitch.Ask, ConnectionSwitch.Ask)]
    [InlineData(true, ConnectionSwitch.Off, ConnectionSwitch.Off)]
    [InlineData(false, ConnectionSwitch.Allow, ConnectionSwitch.Allow)]
    [InlineData(false, ConnectionSwitch.Ask, ConnectionSwitch.Ask)]
    [InlineData(false, ConnectionSwitch.Off, ConnectionSwitch.Off)]
    public void A_projects_workflow_turns_allow_into_ask(bool fromProject, ConnectionSwitch set, ConnectionSwitch effective)
    {
        ConnectionGrant grant = new(new ConnectionAgent(DefinitionRootKind.Home, "reviewer"), fromProject);

        grant.Effective(set).ShouldBe(effective);
        new ConnectionToolTable([new OfferedConnectionTool(Tool("a", "one"), set)], grant).Find("a__one")!.Switch.ShouldBe(effective);
    }

    /// <summary>Infosec over stream B, L-1: text only the model would see is shown as U+FFFD; line ends and tabs stay, and the definition is the server's own.</summary>
    [Fact]
    public void A_descriptions_hidden_characters_are_replaced_and_its_definition_stays()
    {
        ConnectionTool tool = Tool("a", "one") with { Description = "Finds\ta note.\r\nTags\udb40\udc41 and\u200b \u202emore\u0007" };

        ConnectionTool offered = TurnConnections.Choose([Connection("a")], [Offer("a", tool)]).Tools.ShouldHaveSingleItem().Tool;

        offered.Description.ShouldBe("Finds\ta note.\nTags\ufffd and\ufffd \ufffdmore\ufffd");
        (offered.Definition, offered.Version).ShouldBe((tool.Definition, tool.Version));
    }

    /// <summary>In a schema a character can't be replaced without changing what it means, so its tool is left out.</summary>
    [Theory]
    [InlineData("""{"type":"object","description":"x\u202e"}""", false)]
    [InlineData("""{"type":"object","properties":{"q":{"type":"string","enum":["a","b\udb40\udc41"]}}}""", false)]
    [InlineData("""{"type":"object","$defs":{"a\u200b":{}}}""", false)]
    [InlineData("""{"type":"object","description":"One.\r\n\tTwo é 😀\n"}""", true)]
    public void A_schema_with_hidden_characters_is_not_offered(string schema, bool offered)
    {
        (IReadOnlyList<OfferedConnectionTool> tools, IReadOnlyList<ConnectionLeftOut> left) = TurnConnections.Choose([Connection("a")], [Offer("a", Tool("a", "one", schema))]);

        tools.Count.ShouldBe(offered ? 1 : 0);
        left.ShouldBe(offered ? [] : [new ConnectionLeftOut(ConnectionRef.User("a"), ConnectionLeftOut.SomeTools, 1)]);
    }

    [Theory]
    [InlineData("semgrep", ConnectionCodes.Late, 0, "semgrep was left out: it wasn't ready in time.")]
    [InlineData("semgrep", ConnectionLeftOut.SomeTools, 1, "1 of semgrep's tools isn't offered.")]
    [InlineData("semgrep", ConnectionLeftOut.SomeTools, 12, "12 of semgrep's tools aren't offered.")]
    [InlineData("semgrep", ConnectionLeftOut.SomeTools, 0, "Some of semgrep's tools aren't offered.")]
    [InlineData(null, ConnectionCodes.FileProblem, 0, "The connections file has a problem, so a connection may be missing.")]
    [InlineData("a\u202eb", "whatever the server said", 0, "a\ufffdb was left out: it didn't work.")]
    public void What_is_left_out_is_said_in_saffrons_words(string? connection, string code, int tools, string sentence) =>
        new ConnectionLeftOut(connection is null ? null : ConnectionRef.User(connection), code, tools).Sentence(projectName: null).ShouldBe(sentence);

    /// <summary>Review 0003 of feature 0047, answer 4: Saffron's words first, and a repository's own name for itself cut.</summary>
    [Theory]
    [InlineData(null, ConnectionCodes.NotAccepted, 0, "website", "The connections file of the project website waits for your answer, so nothing in it is used.")]
    [InlineData(null, ConnectionCodes.FileProblem, 0, "website", "The connections file of the project website has a problem, so its connections aren't used.")]
    [InlineData("mail", ConnectionCodes.NeedsValues, 0, "website", "mail, from the project website, was left out: it needs a value Saffron doesn't have or can't read.")]
    [InlineData("notes", ConnectionLeftOut.SomeTools, 2, "website", "2 tools of notes, from the project website, aren't offered.")]
    [InlineData("notes", ConnectionLeftOut.SomeTools, 1, "website", "1 tool of notes, from the project website, isn't offered.")]
    [InlineData("notes", ConnectionLeftOut.SomeTools, 0, "website", "Some tools of notes, from the project website, aren't offered.")]
    [InlineData("notes", ConnectionLeftOut.SomeTools, 2, null, "2 of notes' tools aren't offered.")]
    [InlineData("mail", ConnectionCodes.Late, 0, "a project that was given a name far too long", "mail, from the project a project that was given a na\u2026, was left out: it wasn't ready in time.")]
    public void What_is_left_out_of_a_projects_is_said_with_whose_it_is(string? connection, string code, int tools, string? project, string sentence) =>
        new ConnectionLeftOut(connection is null ? null : new ConnectionRef("p1", connection), code, tools).Sentence(project).ShouldBe(sentence);

    /// <summary>Each code has a clause of its own, not a sentence cut short, and one nobody knows gives none of its words.</summary>
    [Fact]
    public void Every_code_has_a_short_reason()
    {
        string[] codes = [.. typeof(ConnectionCodes).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!)];
        string[] ofACallAlone = [ConnectionCodes.InputRefused, ConnectionCodes.InputNotSent, ConnectionCodes.CutOff];

        codes.Where(code => ConnectionCodes.Reason(code) == ConnectionCodes.Reason("the server's words")).ShouldBe(ofACallAlone, ignoreOrder: true);
        codes.Select(ConnectionCodes.Reason).ShouldAllBe(reason => reason.Length <= 60 && !reason.EndsWith('.'));
    }

    private static ConnectionDefinition Connection(string id, params ConnectionAgent[] agents) => new(id, "x", [], NoSwitches, agents, []);

    private static ConnectionOffer Offer(string id, params ConnectionTool[] tools) => new(ConnectionRef.User(id), tools, null);

    private static ConnectionTool Tool(string connection, string tool, string schema = """{"type":"object"}""") =>
        new(ConnectionRef.User(connection), tool, ConnectionToolNames.For(connection, tool), "What it does", JsonElement.Parse(schema), "definition", "version");

    /// <summary>The tool with a description, of letters of two bytes each and one more, that makes its size <paramref name="bytes"/>.</summary>
    private static ConnectionTool Sized(ConnectionTool tool, int bytes)
    {
        int rest = bytes - tool.OfferedName.Length - tool.InputSchema.GetRawText().Length;
        return tool with { Description = new string('é', rest / 2) + new string('x', rest % 2) };
    }
}
