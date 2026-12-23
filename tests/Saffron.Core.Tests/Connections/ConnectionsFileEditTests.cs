using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-9 and AC-10: an edit changes the lines of one connection and no other character, or changes nothing.</summary>
public sealed class ConnectionsFileEditTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private const string Whole =
        """
        # Mine, by hand
        connections:
          # The first
          notes:   # keep
            command: notes-server
            args: [ --stdio , 'a b' ]   # two
            tools:
              find: allow     # quick
              'send mail': off
            agents:
              - assistant
              -   home:architect # she plans
            env: [TOKEN]
            # commented: out

          other: {command: "x", tools: {a: ask}, agents: [assistant]}
        # the end

        """;

    private static ConnectionsRead Parse(string text) => ConnectionsFile.Parse(Yaml, text);

    private static ConnectionDefinition Of(string text, string id = "notes") => Parse(text).Find(ConnectionRef.User(id)).ShouldNotBeNull();

    private static ConnectionDefinition New(string id, string command, params string[] arguments) => new(id, command, arguments, new Dictionary<string, ConnectionSwitch>(), [], []);

    private static string Edited(string text, string id, Func<ConnectionDefinition, ConnectionDefinition> change)
    {
        ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, id, change(Of(text, id)));
        edit.Outcome.ShouldBe(ConnectionChangeOutcome.Done, edit.Reason);
        return edit.Text.ShouldNotBeNull();
    }

    private static string Added(string text, ConnectionDefinition added)
    {
        ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, added.Id, added);
        edit.Outcome.ShouldBe(ConnectionChangeOutcome.Done, edit.Reason);
        return edit.Text.ShouldNotBeNull();
    }

    private static string Removed(string text, string id)
    {
        ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, id, null);
        edit.Outcome.ShouldBe(ConnectionChangeOutcome.Done, edit.Reason);
        return edit.Text.ShouldNotBeNull();
    }

    private static Func<ConnectionDefinition, ConnectionDefinition> Tool(string tool, ConnectionSwitch to) =>
        connection => connection with { Tools = new Dictionary<string, ConnectionSwitch>(connection.Tools) { [tool] = to } };

    private static ConnectionDefinition WithAgent(ConnectionDefinition connection) => connection with { Agents = [.. connection.Agents, new(DefinitionRootKind.Saffron, "reviewer")] };

    private static ConnectionDefinition WithoutAssistant(ConnectionDefinition connection) => connection with { Agents = [.. connection.Agents.Where(agent => agent != ConnectionAgent.Assistant)] };

    [Fact]
    public void A_switch_changes_its_own_word_and_nothing_else()
    {
        Edited(Whole, "notes", Tool("find", ConnectionSwitch.Off)).ShouldBe(Whole.Replace("find: allow ", "find: \"off\" ", StringComparison.Ordinal));
        Edited(Whole, "notes", Tool("send mail", ConnectionSwitch.Ask)).ShouldBe(Whole.Replace("mail': off", "mail': \"ask\"", StringComparison.Ordinal));
        Edited(Whole, "other", Tool("a", ConnectionSwitch.Allow)).ShouldBe(Whole.Replace("{a: ask}", "{a: \"allow\"}", StringComparison.Ordinal));
        Edited(Whole, "other", Tool("a", ConnectionSwitch.Ask)).ShouldBe(Whole);
    }

    [Fact]
    public void A_tool_an_agent_a_name_or_a_folder_is_added_after_the_last_one()
    {
        Edited(Whole, "notes", Tool("list", ConnectionSwitch.Allow)).ShouldBe(Whole.Replace("mail': off\n", "mail': off\n      \"list\": \"allow\"\n", StringComparison.Ordinal));
        Edited(Whole, "other", Tool("b", ConnectionSwitch.Off)).ShouldBe(Whole.Replace("{a: ask}", "{a: ask, \"b\": \"off\"}", StringComparison.Ordinal));
        Edited(Whole, "notes", WithAgent).ShouldBe(Whole.Replace("she plans\n", "she plans\n      -   \"saffron:reviewer\"\n", StringComparison.Ordinal));
        Edited(Whole, "other", WithAgent).ShouldBe(Whole.Replace("[assistant]", "[assistant, \"saffron:reviewer\"]", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { EnvironmentNames = ["TOKEN", "OTHER_KEY"] }).ShouldBe(Whole.Replace("[TOKEN]", "[TOKEN, \"OTHER_KEY\"]", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { ProjectFolders = ["/home/me/it's"] }).ShouldBe(Whole.Replace("# commented: out\n", "# commented: out\n    project_folders: [\"/home/me/it's\"]\n", StringComparison.Ordinal));
        Edited(Whole, "other", connection => connection with { EnvironmentNames = ["KEY"] }).ShouldBe(Whole.Replace("[assistant]}", "[assistant], env: [\"KEY\"]}", StringComparison.Ordinal));
    }

    /// <summary>AC-29: each argument that is another changes where it stands, so what is written beside the others stays.</summary>
    [Fact]
    public void The_command_and_its_arguments_are_changed_one_by_one()
    {
        const string Lines = "connections:\n  n:\n    command: old  # why\n    args:\n      - one # first\n      # about two\n      - two\n      - 'three'   # last\n    agents: [assistant]\n";

        Edited(Whole, "notes", connection => connection with { Command = "/opt/a b" }).ShouldBe(Whole.Replace("command: notes-server", "command: \"/opt/a b\"", StringComparison.Ordinal));
        Edited(Whole, "other", connection => connection with { Command = "y", Arguments = ["-v"] }).ShouldBe(Whole.Replace("{command: \"x\", tools: {a: ask}, agents: [assistant]}", "{command: \"y\", tools: {a: ask}, agents: [assistant], args: [\"-v\"]}", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { Arguments = ["--stdio", "c"] }).ShouldBe(Whole.Replace("'a b' ]", "\"c\" ]", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { Arguments = ["first", "--stdio", "a b"] }).ShouldBe(Whole.Replace("[ --stdio", "[ \"first\", --stdio", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { Arguments = [] }).ShouldBe(Whole.Replace("[ --stdio , 'a b' ]", "[  ]", StringComparison.Ordinal));
        Edited(Lines, "n", connection => connection with { Arguments = ["one", "2", "three"] }).ShouldBe(Lines.Replace("- two", "- \"2\"", StringComparison.Ordinal));
        Edited(Lines, "n", connection => connection with { Arguments = ["one", "and", "two", "three", "four"] }).ShouldBe(
            Lines.Replace("      - two\n", "      - \"and\"\n      - two\n", StringComparison.Ordinal).Replace("# last\n", "# last\n      - \"four\"\n", StringComparison.Ordinal));
        Edited(Lines, "n", connection => connection with { Arguments = ["two", "three"] }).ShouldBe(Lines.Replace("      - one # first\n", string.Empty, StringComparison.Ordinal));
        Edited(Lines, "n", connection => connection with { Arguments = [] }).ShouldBe("connections:\n  n:\n    command: old  # why\n    args: []\n      # about two\n    agents: [assistant]\n");
        Edited("connections:\n  n:\n    command: old\n", "n", connection => connection with { Arguments = ["a", "b"] }).ShouldBe("connections:\n  n:\n    command: old\n    args: [\"a\", \"b\"]\n");
    }

    [Theory]
    [InlineData("connections:\n  n:\n    command: >-\n      old\n")]
    [InlineData("connections:\n  n:\n    command: 'old\n      er'\n")]
    [InlineData("connections:\n  n:\n    command: old\n    args:\n      - |-\n        one\n")]
    public void A_command_or_an_argument_written_over_several_lines_is_left_alone(string text) =>
        ConnectionsFileEdit.Change(Yaml, text, "n", Of(text, "n") with { Command = "new", Arguments = ["b"] }).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);

    [Fact]
    public void What_the_reader_would_not_take_as_a_command_or_an_argument_is_refused()
    {
        foreach (Func<ConnectionDefinition, ConnectionDefinition> change in new Func<ConnectionDefinition, ConnectionDefinition>[]
            { now => now with { Command = string.Empty }, now => now with { Command = "./x" }, now => now with { Arguments = ["a\0b"] }, now => now with { Arguments = [.. Enumerable.Repeat("a", ConnectionsFile.MaxArguments + 1)] } })
        {
            ConnectionsFileEdit.Change(Yaml, Whole, "notes", change(Of(Whole))).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        }
    }

    [Fact]
    public void The_first_of_its_kind_brings_its_heading()
    {
        const string Bare = "connections:\n  notes:\n    command: x\n";

        Edited(Bare, "notes", Tool("find", ConnectionSwitch.Allow)).ShouldBe(Bare + "    tools:\n      \"find\": \"allow\"\n");
        Edited(Bare, "notes", WithAgent).ShouldBe(Bare + "    agents: [\"saffron:reviewer\"]\n");
        Edited("connections: {notes: {command: x}}", "notes", Tool("find", ConnectionSwitch.Allow)).ShouldBe("connections: {notes: {command: x, tools: {\"find\": \"allow\"}}}");
        Edited(Bare + "    tools: {}\n    agents: [ ]\n", "notes", connection => WithAgent(Tool("find", ConnectionSwitch.Allow)(connection)))
            .ShouldBe(Bare + "    tools: {\"find\": \"allow\"}\n    agents: [\"saffron:reviewer\" ]\n");
    }

    [Fact]
    public void An_agent_or_a_name_is_taken_out_with_its_line_and_the_last_leaves_an_empty_list()
    {
        Edited(Whole, "notes", WithoutAssistant).ShouldBe(Whole.Replace("      - assistant\n", string.Empty, StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { Agents = [ConnectionAgent.Assistant] }).ShouldBe(Whole.Replace("      -   home:architect # she plans\n", string.Empty, StringComparison.Ordinal));
        Edited(Whole, "other", WithoutAssistant).ShouldBe(Whole.Replace("[assistant]", "[]", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { EnvironmentNames = [] }).ShouldBe(Whole.Replace("[TOKEN]", "[]", StringComparison.Ordinal));
        Edited(Whole, "notes", connection => connection with { Agents = [] }).ShouldBe(
            Whole.Replace("agents:\n      - assistant\n      -   home:architect # she plans\n", "agents: []\n", StringComparison.Ordinal));

        // Written twice, it is taken out twice.
        Edited("connections:\n  notes:\n    command: x\n    agents: [assistant, home:a, assistant, home:b]\n", "notes", WithoutAssistant).ShouldBe("connections:\n  notes:\n    command: x\n    agents: [home:a, home:b]\n");
    }

    /// <summary>A comment under a connection, set in from its name, is the connection's; what is above it is not known to be.</summary>
    [Fact]
    public void A_connection_is_taken_out_with_its_lines_and_every_other_stays()
    {
        int from = Whole.IndexOf("  notes:", StringComparison.Ordinal);
        int to = Whole.IndexOf("\n  other:", StringComparison.Ordinal);

        Removed(Whole, "notes").ShouldBe(Whole[..from] + Whole[to..]);
        Removed(Whole, "other").ShouldBe(Whole.Replace("  other: {command: \"x\", tools: {a: ask}, agents: [assistant]}\n", string.Empty, StringComparison.Ordinal));
        Removed("connections:\n  a:\n    command: x\n", "a").ShouldBe("connections:\n");
        Removed("connections: {a: {command: x}, b: {command: y}}", "a").ShouldBe("connections: {b: {command: y}}");
        Removed("connections: {a: {command: x}, b: {command: y}}", "b").ShouldBe("connections: {a: {command: x}}");
        Removed("connections: {a: {command: x}}", "a").ShouldBe("connections: {}");
    }

    [Theory]
    [InlineData("", "connections:\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n")]
    [InlineData("# only this", "# only this\nconnections:\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]")]
    [InlineData("# mine\r\n", "# mine\r\nconnections:\r\n  \"n\":\r\n    command: \"x\"\r\n    args: [\"-y\", \"a b\"]\r\n")]
    [InlineData("connections:", "connections:\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]")]
    [InlineData("connections:   # none yet\n# end\n", "connections:   # none yet\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n# end\n")]
    [InlineData("connections: {}\n", "connections:\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n")]
    [InlineData("connections: {\n}\n", "connections:\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n")]
    [InlineData("connections: {}  # none yet\n", "connections:   # none yet\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n")]
    [InlineData("connections: {a: {command: y}}\n", "connections: {a: {command: y}, \"n\": {command: \"x\", args: [\"-y\", \"a b\"]}}\n")]
    [InlineData("connections:\r\n    a:\r\n      command: y", "connections:\r\n    a:\r\n      command: y\r\n    \"n\":\r\n      command: \"x\"\r\n      args: [\"-y\", \"a b\"]")]
    [InlineData("connections:\n  a:\n    command: y\n    # b: c\n\n# end\n", "connections:\n  a:\n    command: y\n    # b: c\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n\n# end\n")]
    [InlineData("connections:\n  a:\n    command: y\n    args: [\n      a, # one\n    ]\n", "connections:\n  a:\n    command: y\n    args: [\n      a, # one\n    ]\n  \"n\":\n    command: \"x\"\n    args: [\"-y\", \"a b\"]\n")]
    public void A_connection_is_added_after_the_last_one_in_the_files_own_way(string before, string after)
    {
        ConnectionDefinition added = New("n", "x", "-y", "a b");

        Added(before, added).ShouldBe(after);
        Removed(after, "n");
    }

    /// <summary>To add under the heading the empty braces have to go, and a comment among them is the user's.</summary>
    [Theory]
    [InlineData("connections: {\n  # my note\n}")]
    [InlineData("connections: { # my note\n}\n")]
    [InlineData("connections:\n  # my note\n  {}\n")]
    [InlineData("connections: # my note\n  {}\n")]
    [InlineData("connections: {\n}  # my note\n")]
    [InlineData("connections: {}  # my note\n")]
    [InlineData("connections:\n  {}\n# my note\n")]
    public void A_comment_by_the_empty_braces_is_never_lost(string text)
    {
        ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, "n", New("n", "x"));

        if (edit.Text is string written)
        {
            written.ShouldContain("# my note");
        }
        else
        {
            edit.Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);
        }
    }

    /// <summary>Every name and text Saffron writes is quoted: one that YAML would read as something else is still itself.</summary>
    [Theory]
    [InlineData("true")]
    [InlineData("1.0")]
    [InlineData("a: b")]
    [InlineData("#x")]
    [InlineData("a\nb")]
    [InlineData("a\r\nb: c\n- d")]
    [InlineData("\"quoted\\\"")]
    [InlineData(" spaces ")]
    [InlineData("tab\tand \u0001\u007F\u0085\u200B\u2028\u202E\uFEFF")]
    [InlineData("caf\u00E9 \u4E2D \U0001F600 \U000E0041")]
    [InlineData("{}[],&*!|>%@`")]
    [InlineData("---")]
    [InlineData("null")]
    [InlineData("~")]
    public void A_name_that_yaml_reads_as_something_else_is_written_as_itself(string name)
    {
        foreach (string text in new[] { Whole, "connections: {notes: {command: x}}" })
        {
            string edited = Edited(text, "notes", Tool(name, ConnectionSwitch.Off));

            Of(edited).Tools[name].ShouldBe(ConnectionSwitch.Off);
            edited.Split('\n').Length.ShouldBeLessThanOrEqualTo(text.Split('\n').Length + 2);
            edited.ShouldNotContain('\u202E');
        }

        Of(Added(Whole, New("n", "x", name, "after")), "n").Arguments.ShouldBe([name, "after"]);
    }

    /// <summary>What can't be changed by whole lines, or would change more than was meant, is left alone.</summary>
    [Theory]
    [InlineData("connections:\n  ? notes\n  : command: x\n")]
    [InlineData("? connections\n: notes:\n    command: x\n")]
    [InlineData("connections:\n  notes:\n    command: x\n    agents: [assistant]\n...\n# after\n")]
    [InlineData("{connections: {notes: {command: x}} }")]
    public void A_form_that_cannot_be_edited_is_left_alone(string text)
    {
        ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, "added", New("added", "x"));

        if (edit.Text is string written)
        {
            // Where it could be after all, it is what was meant.
            Parse(written).Connections.Select(each => each.Id).ShouldBe(["notes", "added"]);
        }
        else
        {
            edit.Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);
            edit.Reason.ShouldNotBeNull();
        }
    }

    [Fact]
    public void A_comment_that_would_be_lost_inside_brackets_keeps_the_file_as_it_is()
    {
        const string Text = "connections:\n  notes:\n    command: x\n    agents: [assistant, # me\n      home:a]\n";

        ConnectionsFileEdit.Change(Yaml, Text, "notes", WithoutAssistant(Of(Text))).Outcome.ShouldBe(ConnectionChangeOutcome.FormNotChangeable);
    }

    [Fact]
    public void Nothing_is_changed_in_a_file_with_a_mistake_or_to_what_the_reader_would_refuse()
    {
        ConnectionsEdit broken = ConnectionsFileEdit.Change(Yaml, Whole + "  bad:\n    command: ''\n", "notes", New("notes", "x"));
        (broken.Text, broken.Outcome, broken.Line).ShouldBe((null, ConnectionChangeOutcome.FileHasProblem, 19));
        ConnectionsFileEdit.Change(Yaml, "\uFEFF" + Whole, "n", New("n", "x")).Outcome.ShouldBe(ConnectionChangeOutcome.FileHasProblem);

        foreach (ConnectionDefinition refused in new[] { New("Bad", "x"), New("n", ""), New("n", "./x"), New("n", "x", "a\0b"), New("n", "x", new string('a', ConnectionsFile.MaxArgumentLength + 1)) })
        {
            ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, Whole, refused.Id, refused);
            (edit.Text, edit.Outcome).ShouldBe((null, ConnectionChangeOutcome.NotAccepted));
            edit.Reason.ShouldNotBeNullOrEmpty();
        }

        ConnectionsFileEdit.Change(Yaml, Whole, "gone", null).Outcome.ShouldBe(ConnectionChangeOutcome.Gone);
        ConnectionsFileEdit.Change(Yaml, Whole + "#" + new string('x', ConnectionsFile.MaxBytes - Whole.Length - 10), "n", New("n", "x")).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
        string full = "connections:\n" + string.Concat(Enumerable.Range(0, ConnectionsFile.MaxConnections).Select(index => $"  c{index}: {{command: x}}\n"));
        ConnectionsFileEdit.Change(Yaml, full, "n", New("n", "x")).Outcome.ShouldBe(ConnectionChangeOutcome.NotAccepted);
    }

    /// <summary>Every edit of every connection, on each of many ways to write one file: the rest is as it was, or nothing is written.</summary>
    [Fact]
    public void Whatever_the_layout_only_what_was_meant_changes()
    {
        string[] layouts = [.. Layouts()];
        int written = 0;
        foreach (string text in layouts)
        {
            ConnectionsRead before = Parse(text);
            before.Problems.ShouldBeEmpty(text);
            foreach (ConnectionDefinition connection in before.Connections)
            {
                ConnectionDefinition?[] changes =
                [
                    null, Tool("one", ConnectionSwitch.Off)(connection), Tool("new: one", ConnectionSwitch.Allow)(connection), WithAgent(connection), WithoutAssistant(connection),
                    connection with { EnvironmentNames = [.. connection.EnvironmentNames, "ADDED"] }, connection with { EnvironmentNames = [.. connection.EnvironmentNames.Skip(1)] }, connection with { ProjectFolders = ["/a", .. connection.ProjectFolders.Skip(1)] },
                    connection with { Command = "changed: it", Arguments = ["new", .. connection.Arguments, "# last"] }, connection with { Arguments = [.. connection.Arguments.Skip(1)] }, connection with { Arguments = [.. connection.Arguments.Take(1), "in place"] },
                ];
                foreach (ConnectionDefinition? meant in changes)
                {
                    ConnectionsEdit edit = ConnectionsFileEdit.Change(Yaml, text, connection.Id, meant);
                    if (edit.Text is not string after)
                    {
                        // The one form of these it leaves alone: a switch written over several lines.
                        (edit.Outcome, text.Contains(">-", StringComparison.Ordinal)).ShouldBe((ConnectionChangeOutcome.FormNotChangeable, true), text);
                        continue;
                    }

                    written++;
                    ConnectionsRead now = Parse(after);
                    now.Problems.ShouldBeEmpty(after);
                    now.Connections.Count.ShouldBe(before.Connections.Count - (meant is null ? 1 : 0), after);
                    foreach (string comment in text.Split('\n').Where(line => line.TrimStart().StartsWith("# keep", StringComparison.Ordinal)))
                    {
                        after.ShouldContain(comment);
                    }

                    foreach (ConnectionDefinition other in before.Connections.Where(each => each.Id != connection.Id))
                    {
                        now.Find(other.Ref).ShouldNotBeNull().DefinedBy().ShouldBe(other.DefinedBy(), after);
                    }
                }
            }
        }

        written.ShouldBeGreaterThan(layouts.Length * 10);
    }

    private static IEnumerable<string> Layouts()
    {
        string[] lists = [" [assistant, home:a]", " [ assistant ,\n      home:a, ]", "\n    - assistant\n    - home:a", "\n      - assistant\n\n      # keep within\n      -  home:a", " []"];
        string[] tools = [" {one: ask, 'two': off}", "\n      one: ask\n      \"two\": off", "\n         one:   allow # why\n         two: >-\n           off\n", " {}"];
        foreach (string list in lists)
        {
            foreach (string tool in tools)
            {
                foreach (string ending in new[] { "\n", string.Empty, "\n\n# keep last\n" })
                {
                    foreach (string line in new[] { "\n", "\r\n" })
                    {
                        string one = $"  a:\n    command: x\n    args:{list.Replace("assistant", "one", StringComparison.Ordinal)}\n    agents:{list}\n    tools:{tool}\n    env: [K, L]\n";
                        string two = $"  b:\n    tools:{tool}\n    command: 'y'\n    agents:{list}";
                        yield return $"# keep first\nconnections:\n{one}\n  # keep between\n{two}{ending}".Replace("\n", line, StringComparison.Ordinal);
                    }
                }
            }
        }
    }

    /// <summary>
    /// The last word on an edit is what is read from its text. No file is known that gets that far (some 600,000 made-up edits did not), so the reader is
    /// one that finds something else in the new text.
    /// </summary>
    [Theory]
    [InlineData("another connection is another", "command: other", "command: elsewhere")]
    [InlineData("there is a mistake elsewhere in it", "command: other", "command: other\n  third: 5")]
    [InlineData("the change is not in it", "find: \"off\"", "find: \"ask\"")]
    public void An_edit_that_does_not_read_as_what_was_meant_is_not_made(string why, string written, string found)
    {
        const string text = "connections:\n  notes:\n    command: server\n    tools:\n      find: allow\n  mail:\n    command: other\n";
        YamlDotNetReader reader = new();
        ConnectionDefinition meant = ConnectionsFile.Parse(reader, text).Connections[0] with { Tools = new Dictionary<string, ConnectionSwitch> { ["find"] = ConnectionSwitch.Off } };
        ConnectionsFileEdit.Change(reader, text, "notes", meant).Text.ShouldBe(text.Replace("allow", "\"off\"", StringComparison.Ordinal));

        ConnectionsEdit edit = ConnectionsFileEdit.Change(new OtherwiseRead(text, written, found), text, "notes", meant);

        (edit.Text, edit.Outcome).ShouldBe((null, ConnectionChangeOutcome.FormNotChangeable), why);
    }

    private sealed class OtherwiseRead(string text, string written, string found) : IYamlReader
    {
        private readonly YamlDotNetReader _reader = new();

        public YamlNode Read(string yaml) => _reader.Read(yaml == text ? yaml : yaml.Replace(written, found, StringComparison.Ordinal));
    }
}
