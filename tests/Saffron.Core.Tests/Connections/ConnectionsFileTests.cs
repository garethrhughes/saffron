using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0039, "The file": what <c>~/.saffron/connections.yml</c> may hold, and a problem with its line for each connection that is wrong.</summary>
public sealed class ConnectionsFileTests
{
    private static ConnectionsRead Parse(string text) => ConnectionsFile.Parse(new YamlDotNetReader(), text);

    /// <summary>One connection, <c>good</c>, on lines 2 and 3, and what the test puts after it, from line 4.</summary>
    private static ConnectionsRead AfterAGoodOne(string more) => Parse("connections:\n  good:\n    command: good\n" + more);

    [Fact]
    public void The_briefs_own_example_is_read_whole()
    {
        ConnectionsRead read = Parse(
            """
            connections:
              semgrep:
                command: semgrep
                args: [mcp]
                tools:
                  semgrep_scan: allow
                  deploy: off
                agents: [assistant, saffron:reviewer, home:architect]
            """);

        read.Problems.ShouldBeEmpty();
        ConnectionDefinition semgrep = read.Connections.ShouldHaveSingleItem();
        semgrep.Id.ShouldBe("semgrep");
        semgrep.Command.ShouldBe("semgrep");
        semgrep.Arguments.ShouldBe(["mcp"]);
        semgrep.SwitchOf("semgrep_scan").ShouldBe(ConnectionSwitch.Allow);
        semgrep.SwitchOf("deploy").ShouldBe(ConnectionSwitch.Off);
        semgrep.SwitchOf("anything_else").ShouldBe(ConnectionSwitch.Ask);
        semgrep.SwitchOf("Deploy").ShouldBe(ConnectionSwitch.Ask);
        semgrep.Agents.ShouldBe([ConnectionAgent.Assistant, new(DefinitionRootKind.Saffron, "reviewer"), new(DefinitionRootKind.Home, "architect")]);
        semgrep.EnvironmentNames.ShouldBeEmpty();
        read.Find(ConnectionRef.User("semgrep")).ShouldBe(semgrep);
        read.Find(ConnectionRef.User("other")).ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("# nothing yet\n")]
    [InlineData("connections: {}\n")]
    [InlineData("connections:\n")]
    public void A_file_with_no_connection_is_no_problem(string text)
    {
        ConnectionsRead read = Parse(text);

        (read.Connections.Count, read.Problems.Count).ShouldBe((0, 0));
    }

    [Fact]
    public void What_is_not_given_is_empty_and_no_agent_is_granted_it()
    {
        ConnectionDefinition good = AfterAGoodOne(string.Empty).Connections.ShouldHaveSingleItem();

        (good.Arguments.Count, good.Tools.Count, good.Agents.Count, good.EnvironmentNames.Count).ShouldBe((0, 0, 0, 0));
    }

    [Fact]
    public void Env_lists_the_names_of_values_and_the_connection_is_read()
    {
        ConnectionsRead read = AfterAGoodOne("    env: [NOTES_KEY, _x1]\n");

        read.Problems.ShouldBeEmpty();
        read.Connections[0].EnvironmentNames.ShouldBe(["NOTES_KEY", "_x1"]);
    }

    [Theory]
    [InlineData("  Bad:\n    command: x\n", 4, null)]
    [InlineData("  -bad:\n    command: x\n", 4, null)]
    [InlineData("  a_b:\n    command: x\n", 4, null)]
    [InlineData("  bad: x\n", 4, "bad")]
    [InlineData("  bad:\n    args: [x]\n", 5, "bad")]
    [InlineData("  bad:\n    command: x\n    url: https://example.com\n", 6, "bad")]
    [InlineData("  bad:\n    command: [x]\n", 5, "bad")]
    [InlineData("  bad:\n    command: ''\n", 5, "bad")]
    [InlineData("  bad:\n    command: bin/x\n", 5, "bad")]
    [InlineData("  bad:\n    command: ./x\n", 5, "bad")]
    [InlineData("  bad:\n    command: '.'\n", 5, "bad")]
    [InlineData("  bad:\n    command: ~/x\n", 5, "bad")]
    [InlineData("  bad:\n    command: '..'\n", 5, "bad")]
    [InlineData("  bad:\n    command: \"x\\0y\"\n", 5, "bad")]
    [InlineData("  bad:\n    command: \"x\\ny\"\n", 5, "bad")]
    [InlineData("  bad:\n    command: x\n    args: mcp\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    args:\n      - a\n      - [b]\n", 8, "bad")]
    [InlineData("  bad:\n    command: x\n    args: [\"a\\0b\"]\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    tools: [scan]\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    tools:\n      scan: allow\n      deploy: maybe\n", 8, "bad")]
    [InlineData("  bad:\n    command: x\n    tools:\n      deploy: Off\n", 7, "bad")]
    [InlineData("  bad:\n    command: x\n    tools:\n      deploy: [off]\n", 7, "bad")]
    [InlineData("  bad:\n    command: x\n    tools:\n      '': off\n", 7, "bad")]
    [InlineData("  bad:\n    command: x\n    agents: assistant\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    agents:\n      - assistant\n      - reviewer\n", 8, "bad")]
    [InlineData("  bad:\n    command: x\n    agents: ['project:reviewer']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    agents: ['home:']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    agents: ['home:../x']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    agents: ['Assistant']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    env: [A B]\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders: /p\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders:\n      - /p\n      - p\n", 8, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders: ['~/p']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders: ['']\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders: [\"/p\\0\"]\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    project_folders: [[/p]]\n", 6, "bad")]
    [InlineData("  bad:\n    command: x\n    env: ['A=B']\n", 6, "bad")]
    public void A_bad_connection_is_a_problem_at_its_line_and_the_others_are_read(string more, int line, string? id)
    {
        ConnectionsRead read = AfterAGoodOne(more + "  last:\n    command: last\n");

        read.Connections.Select(connection => connection.Id).ShouldBe(["good", "last"]);
        ConnectionProblem problem = read.Problems.ShouldHaveSingleItem();
        (problem.Id, problem.Line).ShouldBe((id, line));
        problem.Reason.ShouldNotBeNullOrWhiteSpace();
    }

    /// <summary>A value written out where only names go is the user's secret: the problem never repeats it.</summary>
    [Fact]
    public void A_value_written_under_env_is_refused_and_not_repeated()
    {
        ConnectionsRead map = AfterAGoodOne("  bad:\n    command: x\n    env:\n      NOTES_KEY: canary-5150\n");
        ConnectionsRead pair = AfterAGoodOne("  bad:\n    command: x\n    env: ['NOTES_KEY=canary-5150']\n");

        foreach (ConnectionsRead read in new[] { map, pair })
        {
            read.Connections.ShouldHaveSingleItem();
            read.Problems.ShouldHaveSingleItem().Reason.ShouldNotContain("canary-5150");
        }
    }

    [Theory]
    [InlineData("connections: [a]\n", 1)]
    [InlineData("- a\n", 1)]
    [InlineData("connections: {}\nservers: {}\n", 2)]
    [InlineData("connections:\n  a:\n    command: x\n  a:\n    command: y\n", 4)]
    [InlineData("connections:\n  a: &one\n    command: x\n  b: *one\n", 2)]
    [InlineData("connections: {\n", 2)]
    public void A_file_that_is_wrong_as_a_whole_gives_no_connection_and_one_problem_with_no_id(string text, int line)
    {
        ConnectionsRead read = Parse(text);

        read.Connections.ShouldBeEmpty();
        ConnectionProblem problem = read.Problems.ShouldHaveSingleItem();
        problem.Id.ShouldBeNull();
        problem.Line.ShouldBe(line);
    }

    [Fact]
    public void Too_much_nesting_is_refused()
    {
        ConnectionsRead read = Parse("connections: " + new string('[', 60) + new string(']', 60) + "\n");

        (read.Connections.Count, read.Problems.Count).ShouldBe((0, 1));
    }

    [Fact]
    public void The_limits_hold_each_with_the_most_that_is_allowed_and_one_more()
    {
        static string Many(int count) => "connections:\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"  c{index}:\n    command: x\n"));
        Parse(Many(ConnectionsFile.MaxConnections)).Connections.Count.ShouldBe(ConnectionsFile.MaxConnections);
        Parse(Many(ConnectionsFile.MaxConnections + 1)).Connections.ShouldBeEmpty();

        static string Arguments(int count) => "    args: [" + string.Join(", ", Enumerable.Repeat("a", count)) + "]\n";
        AfterAGoodOne(Arguments(ConnectionsFile.MaxArguments)).Problems.ShouldBeEmpty();
        AfterAGoodOne(Arguments(ConnectionsFile.MaxArguments + 1)).Connections.ShouldBeEmpty();

        static string Tool(int length) => "    tools:\n      " + new string('t', length) + ": off\n";
        AfterAGoodOne(Tool(ConnectionLimits.ToolNameLength)).Problems.ShouldBeEmpty();
        AfterAGoodOne(Tool(ConnectionLimits.ToolNameLength + 1)).Connections.ShouldBeEmpty();

        Parse("# " + new string('x', ConnectionsFile.MaxBytes)).Problems.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("tools", ConnectionsFile.MaxTools)]
    [InlineData("agents", ConnectionsFile.MaxAgents)]
    [InlineData("env", ConnectionsFile.MaxEnvironmentNames)]
    [InlineData("project_folders", ConnectionsFile.MaxProjectFolders)]
    [InlineData("a project folder's length", ConnectionsFile.MaxCommandLength)]
    [InlineData("an argument's length", ConnectionsFile.MaxArgumentLength)]
    [InlineData("a command's length", ConnectionsFile.MaxCommandLength)]
    public void Each_limit_of_one_connection_holds(string of, int most)
    {
        string Settings(int count) => of switch
        {
            "tools" => "    command: x\n    tools:\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"      t{index}: off\n")),
            "agents" => "    command: x\n    agents:\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"      - home:a{index}\n")),
            "env" => "    command: x\n    env:\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"      - A{index}\n")),
            "project_folders" => "    command: x\n    project_folders:\n" + string.Concat(Enumerable.Range(0, count).Select(index => $"      - /p{index}\n")),
            "a project folder's length" => "    command: x\n    project_folders: [/" + new string('a', count - 1) + "]\n",
            "an argument's length" => "    command: x\n    args: [" + new string('a', count) + "]\n",
            _ => "    command: " + new string('a', count) + "\n",
        };

        Parse("connections:\n  a:\n" + Settings(most)).Problems.ShouldBeEmpty();
        ConnectionsRead over = Parse("connections:\n  a:\n" + Settings(most + 1));
        (over.Connections.Count, over.Problems.ShouldHaveSingleItem().Id).ShouldBe((0, "a"));
    }

    [Fact]
    public void Project_folders_are_read_as_written_each_once_and_their_problem_repeats_none()
    {
        AfterAGoodOne("    project_folders: [/home/me/notes, '/home/me/my code/', /home/me/notes]\n").Connections[0].ProjectFolders.ShouldBe(["/home/me/notes", "/home/me/my code/"]);
        AfterAGoodOne(string.Empty).Connections[0].ProjectFolders.ShouldBeEmpty();

        AfterAGoodOne("  bad:\n    command: x\n    project_folders: [canary/5150]\n").Problems.ShouldHaveSingleItem().Reason.ShouldNotContain("canary");
    }

    [Fact]
    public void An_agent_or_a_values_name_listed_twice_is_there_once()
    {
        ConnectionDefinition good = AfterAGoodOne("    agents: [assistant, 'home:a', assistant, 'home:a']\n    env: [B, B]\n").Connections.ShouldHaveSingleItem();

        good.Agents.ShouldBe([ConnectionAgent.Assistant, new(DefinitionRootKind.Home, "a")]);
        good.EnvironmentNames.ShouldBe(["B"]);
    }

    [Fact]
    public void A_name_that_appears_twice_is_said_in_words_of_its_own()
    {
        Parse("connections:\n  a:\n    command: x\n  a:\n    command: y\n").Problems.ShouldHaveSingleItem().Reason.ShouldBe("A key appears twice.");
    }

    [Fact]
    public void A_problem_explains_its_own_connection_and_one_of_the_whole_file_explains_every_one()
    {
        ConnectionsRead one = AfterAGoodOne("  bad:\n    command: ''\n");
        (one.Explains(ConnectionRef.User("bad")), one.Explains(ConnectionRef.User("good")), one.Explains(ConnectionRef.User("absent"))).ShouldBe((true, false, false));

        AfterAGoodOne("  Bad:\n    command: x\n").Explains(ConnectionRef.User("absent")).ShouldBeFalse();
        Parse("connections: [\n").Explains(ConnectionRef.User("absent")).ShouldBeTrue();
    }

    [Fact]
    public void A_problem_shows_hidden_characters_and_at_most_a_names_length_of_the_files_text()
    {
        ConnectionsRead read = AfterAGoodOne("  \"x\\u202Ey" + new string('z', 500) + "\":\n    command: x\n");

        string reason = read.Problems.ShouldHaveSingleItem().Reason;
        reason.ShouldNotContain('\u202E');
        reason.Length.ShouldBeLessThan(250);
    }

    [Fact]
    public void Only_a_changed_command_argument_or_value_name_needs_another_process()
    {
        ConnectionDefinition before = AfterAGoodOne("    args: [a]\n    env: [B]\n").Connections[0];

        AfterAGoodOne("    args: [a]\n    env: [B]\n    tools:\n      t: off\n    agents: [assistant]\n").Connections[0].RunsAs(before).ShouldBeTrue();
        AfterAGoodOne("    args: [b]\n    env: [B]\n").Connections[0].RunsAs(before).ShouldBeFalse();
        AfterAGoodOne("    args: [a]\n    env: [C]\n").Connections[0].RunsAs(before).ShouldBeFalse();
        Parse("connections:\n  good:\n    command: other\n    args: [a]\n    env: [B]\n").Connections[0].RunsAs(before).ShouldBeFalse();
    }
}
