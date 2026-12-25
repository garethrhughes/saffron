using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0042, AC-1, AC-3, AC-15 and AC-17: a web server in the file, how it is told from a command, and how the file is changed by lines.</summary>
public sealed class WebConnectionTests
{
    private const string Whole =
        """
        # Mine, by hand
        connections:
          docs:   # keep
            url: https://Example.com:443/mcp # the address
            headers: [X-Api-Key]
            tools:
              find: allow
            agents: [assistant]
          other: {command: "x", env: [TOKEN]}

        """;

    private static readonly YamlDotNetReader Yaml = new();

    private static ConnectionsRead Parse(string text) => ConnectionsFile.Parse(Yaml, text);

    private static ConnectionDefinition Of(string text, string id = "docs") => Parse(text).Find(ConnectionRef.User(id)).ShouldNotBeNull();

    private static ConnectionDefinition Web(string address, params string[] headers) => OfWeb("docs", address, headers);

    private static ConnectionDefinition OfWeb(string id, string address, params string[] headers) =>
        ConnectionDefinition.OfWeb(id, new ConnectionWeb(Read(address), headers), new Dictionary<string, ConnectionSwitch>(), []);

    private static WebAddress Read(string address) => WebAddress.TryRead(address, out WebAddress? read, out _) ? read : throw new ShouldAssertException(address);

    [Fact]
    public void A_web_server_has_an_address_headers_tools_and_agents()
    {
        ConnectionDefinition docs = Of(Whole);

        docs.Web.ShouldNotBeNull().Address.Text.ShouldBe("https://example.com/mcp");
        docs.WrittenNames.ShouldBe(["X-Api-Key"]);
        docs.ValueNames.ShouldBe(["x-api-key"]);
        (docs.Command, docs.Arguments.Count, docs.EnvironmentNames.Count, docs.ProjectFolders.Count).ShouldBe((string.Empty, 0, 0, 0));
        docs.SwitchOf("find").ShouldBe(ConnectionSwitch.Allow);
        docs.Agents.ShouldBe([ConnectionAgent.Assistant]);
        Of(Whole, "other").Web.ShouldBeNull();
        Of("connections:\n  docs:\n    url: https://example.com\n").WrittenNames.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("command: x\n    url: https://example.com/", 4)]
    [InlineData("url: https://example.com/\n    command: x", 4)]
    [InlineData("url: https://example.com/\n    args: [canary]", 4)]
    [InlineData("args: [canary]\n    url: https://example.com/", 3)]
    [InlineData("url: https://example.com/\n    env: [canary]", 4)]
    [InlineData("url: https://example.com/\n    project_folders: [/canary]", 4)]
    [InlineData("command: x\n    headers: [canary]", 4)]
    [InlineData("url: https://me:canary@example.com/", 3)]
    [InlineData("url: https://example.com/?token=canary", 3)]
    [InlineData("url: [https://canary.example/]", 3)]
    [InlineData("url: ''", 3)]
    [InlineData("url: https://example.com/\n    headers: canary", 4)]
    [InlineData("url: https://example.com/\n    headers: {Authorization: canary}", 4)]
    [InlineData("url: https://example.com/\n    headers: ['Authorization: canary']", 4)]
    [InlineData("url: https://example.com/\n    headers: [Host]", 4)]
    [InlineData("url: https://example.com/\n    headers: [X-Canary,\n     x-canary]", 5)]
    [InlineData("url: http://localhost:3000/\n    headers: [Authorization]", 4)]
    public void A_mistake_is_told_by_its_line_and_without_its_text(string entry, int line)
    {
        ConnectionsRead read = Parse("connections:\n  docs:\n    " + entry + "\n");

        ConnectionProblem problem = read.Problems.ShouldHaveSingleItem();
        (problem.Id, problem.Line).ShouldBe(("docs", line));
        problem.Reason.ShouldNotContain("canary", Case.Insensitive);
        problem.Reason.ShouldNotContain("example.com");
        read.Connections.ShouldBeEmpty();
    }

    /// <summary>AC-17.</summary>
    [Fact]
    public void A_key_over_http_is_refused_with_what_can_be_done_instead()
    {
        Parse("connections:\n  docs:\n    url: http://localhost:3000/\n    headers: [Authorization]\n").Problems.Single().Reason.ShouldContain("can be added as a command");
        Of("connections:\n  docs:\n    url: http://localhost:3000/mcp\n    headers: []\n").Web.ShouldNotBeNull().Address.IsThisComputer.ShouldBeTrue();
    }

    [Fact]
    public void A_connection_has_no_more_than_sixteen_headers()
    {
        string Listing(int count) => "connections:\n  docs:\n    url: https://example.com/\n    headers: [" + string.Join(", ", Enumerable.Range(0, count).Select(at => "X-" + at)) + "]\n";

        Of(Listing(16)).ValueNames.Count.ShouldBe(16);
        Parse(Listing(17)).Problems.ShouldHaveSingleItem();
    }

    /// <summary>Every kept value, switch and grant of a command hangs on this text: it may never become another.</summary>
    [Fact]
    public void A_commands_digest_is_what_it_was_before_there_were_web_servers() =>
        new ConnectionDefinition("notes", "server", ["a", "--b"], new Dictionary<string, ConnectionSwitch>(), [], ["TOKEN", "OTHER"]).RunsAsDigest()
            .ShouldBe("c4d10cd364f2704ea3a7c8b04cbec200594ae1b61ed42cedc9134fca4a58b0e4");

    [Fact]
    public void Another_address_header_or_kind_is_another_connection_and_a_headers_case_is_none()
    {
        ConnectionDefinition docs = Web("https://example.com/mcp", "X-Api-Key");
        ConnectionDefinition[] others =
        [
            Web("https://example.com/mcp"), Web("https://example.com/mcp", "Authorization"), Web("https://example.com/mcp/", "X-Api-Key"), Web("https://example.com/mcp?a=1", "X-Api-Key"),
            Web("https://example.com:8443/mcp", "X-Api-Key"), Web("https://example.com/MCP", "X-Api-Key"),
            new("docs", "web", ["url", "https://example.com/mcp", "x-api-key"], new Dictionary<string, ConnectionSwitch>(), [], []),
            new("docs", "web", [], new Dictionary<string, ConnectionSwitch>(), [], ["url", "https://example.com/mcp", "x-api-key"]),
        ];

        foreach (ConnectionDefinition other in others)
        {
            docs.RunsAs(other).ShouldBeFalse();
            other.RunsAs(docs).ShouldBeFalse();
        }

        others.Select(other => other.RunsAsDigest()).Append(docs.RunsAsDigest()).ShouldBeUnique();
        docs.RunsAs(Web("https://EXAMPLE.com/mcp", "x-api-KEY")).ShouldBeTrue();
        docs.RunsAsDigest().ShouldBe(Web("https://EXAMPLE.com/mcp", "x-api-KEY").RunsAsDigest());
    }

    private static ConnectionsEdit Edit(string text, string id, ConnectionDefinition? meant) => ConnectionsFileEdit.Change(Yaml, text, id, meant);

    [Fact]
    public void The_file_is_changed_by_lines_and_what_is_beside_them_stays()
    {
        ConnectionDefinition docs = Of(Whole);

        Edit(Whole, "docs", docs with { Web = docs.Web! with { Address = Read("https://example.com/v2") } }).Text
            .ShouldBe(Whole.Replace("https://Example.com:443/mcp", "\"https://example.com/v2\"", StringComparison.Ordinal));
        Edit(Whole, "docs", docs.Listing(["X-Api-Key", "Authorization"])).Text.ShouldBe(Whole.Replace("[X-Api-Key]", "[X-Api-Key, \"Authorization\"]", StringComparison.Ordinal));
        Of(Edit(Whole, "docs", docs.Listing([])).Text.ShouldNotBeNull()).WrittenNames.ShouldBeEmpty();
        Edit(Whole, "docs", docs with { Tools = new Dictionary<string, ConnectionSwitch> { ["find"] = ConnectionSwitch.Off } }).Text
            .ShouldBe(Whole.Replace("find: allow", "find: \"off\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData(Whole)]
    [InlineData("connections: {a: {command: x}}\n")]
    public void One_is_added(string text)
    {
        string written = Edit(text, "new", OfWeb("new", "https://example.com/?a=%22%7B&b=1", "Authorization", "X-Other")).Text.ShouldNotBeNull();

        ConnectionDefinition added = Of(written, "new");
        added.Web.ShouldNotBeNull().Address.Text.ShouldBe("https://example.com/?a=%22%7B&b=1");
        added.WrittenNames.ShouldBe(["Authorization", "X-Other"]);
    }

    /// <summary>AC-23: neither kind is made of the other, whichever way it is asked.</summary>
    [Fact]
    public void Neither_kind_becomes_the_other()
    {
        Edit(Whole, "docs", new ConnectionDefinition("docs", "x", [], new Dictionary<string, ConnectionSwitch>(), [], [])).Text.ShouldBeNull();
        Edit(Whole, "other", OfWeb("other", "https://example.com/")).Text.ShouldBeNull();
    }
}
