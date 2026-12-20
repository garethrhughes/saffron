using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Definitions;
using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>
/// Feature 0034, AC-3 and AC-4 (ADR 0074 points 5, 7 and 8): the effective set by precedence, each command's source and
/// acceptance, the line rules a stored command must meet, and the agent-named set's hash.
/// </summary>
public sealed class ProjectCommandSetsTests
{
    private const string FileHash = "f1";

    // --- precedence

    [Fact]
    public void The_users_command_wins_over_the_repositorys_file()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([User("test", "mine")]), File(("test", "npm test")));

        set.Find("test").ShouldBe(new ProjectCommand("test", "mine", ProjectCommandSource.User, Accepted: true));
    }

    [Fact]
    public void The_repositorys_file_wins_over_an_agents_command()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "make test")]), File(("test", "npm test")));

        set.Find("test")!.Source.ShouldBe(ProjectCommandSource.Repository);
    }

    [Fact]
    public void An_agents_command_wins_over_a_detected_one()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "dotnet build"), Agent("build", "make")]), repositoryFile: null);

        set.Find("build")!.Line.ShouldBe("make");
    }

    [Fact]
    public void A_name_only_one_source_gives_comes_from_that_source()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "dotnet build")]), File(("test", "npm test")));

        set.Lines.ShouldBe(new Dictionary<string, string> { ["test"] = "npm test", ["build"] = "dotnet build" }, ignoreOrder: true);
    }

    [Fact]
    public void The_files_names_come_first_in_its_order_then_the_stored_ones()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), Detected("test", "t")]), File(("lint", "l"), ("check", "c"), ("test", "x")));

        set.All.Select(command => command.Name).ShouldBe(["lint", "check", "test", "build"]);
    }

    [Fact]
    public void Only_the_repositorys_names_are_given_as_from_the_repository()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), User("test", "mine")]), File(("test", "npm test"), ("lint", "l")));

        set.FromRepository.ShouldBe(new Dictionary<string, string> { ["lint"] = "l" });
    }

    [Fact]
    public void The_copy_keeps_the_repositorys_file_bytes_and_hash()
    {
        LoadedCommands file = File(("test", "npm test"));

        ProjectCommandSet set = ProjectCommandSets.Effective(StoredProjectCommands.None, file);

        (set.RepositoryFile!.Hash, set.RepositoryFile.Bytes).ShouldBe((file.Hash, file.Bytes));
    }

    // --- acceptance

    [Fact]
    public void Detected_and_the_users_commands_are_accepted_with_nothing_accepted_for_the_project()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), User("test", "t")]), repositoryFile: null);

        set.All.ShouldAllBe(command => command.Accepted);
    }

    [Fact]
    public void The_files_commands_are_not_accepted_until_its_hash_is()
    {
        ProjectCommandSets.Effective(StoredProjectCommands.None, File(("test", "npm test"))).Find("test")!.Accepted.ShouldBeFalse();
    }

    [Fact]
    public void The_files_commands_are_accepted_when_its_hash_is_the_accepted_one()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([], acceptedFile: FileHash), File(("test", "npm test")));

        set.Find("test")!.Accepted.ShouldBeTrue();
    }

    [Fact]
    public void An_agents_commands_are_accepted_when_the_whole_sets_hash_is_the_accepted_one()
    {
        StoredProjectCommand[] agents = [Agent("build", "make"), Agent("test", "make test")];
        string accepted = ProjectCommandSets.AgentSetSha256([new("test", "make test"), new("build", "make")]);

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored(agents, acceptedAgents: accepted), repositoryFile: null);

        set.All.ShouldAllBe(command => command.Accepted);
    }

    [Fact]
    public void An_agents_commands_are_not_accepted_when_the_set_changed_since()
    {
        string accepted = ProjectCommandSets.AgentSetSha256([new("build", "make")]);

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("build", "make"), Agent("test", "make test")], acceptedAgents: accepted), repositoryFile: null);

        set.All.ShouldAllBe(command => !command.Accepted);
    }

    [Fact]
    public void A_file_stored_before_this_feature_is_all_from_the_repository_and_accepted_only_by_its_hash()
    {
        Saffron.Core.Storage.DefinitionFileCopy file = new("commands.yml", FileHash, [1]);
        Dictionary<string, string> commands = new() { ["check"] = "make check" };

        ProjectCommandSets.FromFileOnly(commands, file, acceptedFileSha256: null).All.Single().ShouldBe(new ProjectCommand("check", "make check", ProjectCommandSource.Repository, false));
        ProjectCommandSets.FromFileOnly(commands, file, FileHash).All.Single().Accepted.ShouldBeTrue();
    }

    // --- the line rules

    [Theory]
    [InlineData("check", "make check", true)]
    [InlineData("check", "", false)]
    [InlineData("check", "   ", false)]
    [InlineData("check", "make\ncheck", false)]
    [InlineData("check", "make\rcheck", false)]
    [InlineData("Check", "make", false)]
    [InlineData("a b", "make", false)]
    [InlineData("check\n", "make", false)]
    public void A_stored_command_is_usable_only_as_commands_yml_allows(string name, string line, bool usable) =>
        ProjectCommandSets.IsUsable(name, line).ShouldBe(usable);

    [Fact]
    public void A_line_longer_than_a_commands_file_allows_is_not_usable()
    {
        ProjectCommandSets.IsUsable("check", new string('x', 4096)).ShouldBeTrue();
        ProjectCommandSets.IsUsable("check", new string('x', 4097)).ShouldBeFalse();
    }

    [Fact]
    public void A_stored_command_that_breaks_the_rules_is_dropped()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "make\nrm -rf ~"), Detected("test", "make test")]), repositoryFile: null);

        set.All.Select(command => command.Name).ShouldBe(["test"]);
    }

    [Fact]
    public void A_dropped_agents_command_does_not_count_in_the_sets_hash()
    {
        string accepted = ProjectCommandSets.AgentSetSha256([new("test", "make test")]);

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("build", ""), Agent("test", "make test")], acceptedAgents: accepted), repositoryFile: null);

        set.Find("test")!.Accepted.ShouldBeTrue();
    }

    // --- the agent-named set's hash

    [Fact]
    public void The_agent_sets_hash_is_sha256_of_its_sorted_name_equals_line_lines()
    {
        string expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("build=make\ntest=make test\n")));

        ProjectCommandSets.AgentSetSha256([new("test", "make test"), new("build", "make")]).ShouldBe(expected);
    }

    [Fact]
    public void Two_sets_that_differ_in_one_line_hash_differently()
    {
        ProjectCommandSets.AgentSetSha256([new("test", "make test")]).ShouldNotBe(ProjectCommandSets.AgentSetSha256([new("test", "make tests")]));
    }

    private static StoredProjectCommands Stored(IReadOnlyList<StoredProjectCommand> commands, string? acceptedFile = null, string? acceptedAgents = null) =>
        new(commands, new ProjectCommandsState("fp", null, acceptedFile, acceptedAgents));

    private static LoadedCommands File(params (string Name, string Line)[] commands)
    {
        OrderedDictionary<string, string> map = new(StringComparer.Ordinal);
        foreach ((string name, string line) in commands)
        {
            map.Add(name, line);
        }

        return new LoadedCommands([1, 2, 3], FileHash, map);
    }

    private static StoredProjectCommand Detected(string name, string line) => new(name, line, ProjectCommandSource.Detected);

    private static StoredProjectCommand Agent(string name, string line) => new(name, line, ProjectCommandSource.Agent);

    private static StoredProjectCommand User(string name, string line) => new(name, line, ProjectCommandSource.User);
}
