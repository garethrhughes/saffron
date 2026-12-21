using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Threads;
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

    // --- what is listed (AC-5) and asked to be accepted (AC-7)

    [Fact]
    public void Detected_and_the_users_commands_are_listed()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), User("test", "mine")]), repositoryFile: null);

        set.Listed.ShouldBe(new Dictionary<string, string> { ["build"] = "b", ["test"] = "mine" }, ignoreOrder: true);
    }

    [Fact]
    public void The_files_commands_are_not_listed_until_accepted()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b")]), File(("lint", "l")));

        set.Listed.ShouldBe(new Dictionary<string, string> { ["build"] = "b" });
    }

    [Fact]
    public void The_files_accepted_commands_are_listed()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([], acceptedFile: FileHash), File(("lint", "l")));

        set.Listed.ShouldBe(new Dictionary<string, string> { ["lint"] = "l" });
    }

    [Fact]
    public void An_agents_commands_are_not_listed_until_accepted()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "make test")]), repositoryFile: null);

        set.Listed.ShouldBeEmpty();
    }

    [Fact]
    public void An_agents_accepted_commands_are_listed()
    {
        string accepted = ProjectCommandSets.AgentSetSha256([new("test", "make test")]);

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "make test")], acceptedAgents: accepted), repositoryFile: null);

        set.Listed.ShouldBe(new Dictionary<string, string> { ["test"] = "make test" });
    }

    [Fact]
    public void Only_the_files_and_an_agents_unaccepted_commands_are_to_accept()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), User("check", "c"), Agent("test", "t")]), File(("lint", "l")));

        set.ToAccept.Select(command => command.Name).ShouldBe(["lint", "test"]);
    }

    [Fact]
    public void Nothing_is_to_accept_once_both_are_accepted()
    {
        string agents = ProjectCommandSets.AgentSetSha256([new("test", "t")]);

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t")], acceptedFile: FileHash, acceptedAgents: agents), File(("lint", "l")));

        set.ToAccept.ShouldBeEmpty();
    }

    [Fact]
    public void The_set_keeps_the_hash_of_every_usable_agent_command_even_one_another_source_overrides()
    {
        // ADR 0074 point 7: acceptance is of the whole agent-named set, as Effective checks it.
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t"), Agent("lint", "make lint")]), File(("test", "npm test")));

        set.AgentSetHash.ShouldBe(ProjectCommandSets.AgentSetSha256([new("test", "t"), new("lint", "make lint")]));
    }

    [Fact]
    public void A_set_with_no_agent_command_has_no_agent_hash()
    {
        ProjectCommandSets.Effective(Stored([Detected("build", "b")]), repositoryFile: null).AgentSetHash.ShouldBeNull();
    }

    [Fact]
    public void Accepting_both_asked_hashes_marks_the_files_and_the_agents_commands_accepted_and_keeps_the_rest()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Detected("build", "b"), Agent("test", "t")]), File(("lint", "l")));

        ProjectCommandSet accepted = set.Accepted(set.ToAsk()!);

        accepted.All.ShouldBe(
            [new ProjectCommand("lint", "l", ProjectCommandSource.Repository, Accepted: true), new ProjectCommand("build", "b", ProjectCommandSource.Detected, Accepted: true),
             new ProjectCommand("test", "t", ProjectCommandSource.Agent, Accepted: true)]);
        (accepted.RepositoryFile, accepted.AgentSetHash).ShouldBe((set.RepositoryFile, set.AgentSetHash));
    }

    [Fact]
    public void Accepting_only_the_files_hash_leaves_the_agents_commands_unaccepted()
    {
        // Round 2, Minor 3: only the sources whose hash was asked are marked.
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t")]), File(("lint", "l")));

        ProjectCommandSet accepted = set.Accepted(new CommandsAsked(FileHash, AgentSha256: null, []));

        accepted.All.Select(command => (command.Name, command.Accepted)).ShouldBe([("lint", true), ("test", false)]);
    }

    [Fact]
    public void Accepting_only_the_agents_hash_leaves_the_files_commands_unaccepted()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t")]), File(("lint", "l")));

        ProjectCommandSet accepted = set.Accepted(new CommandsAsked(FileSha256: null, set.AgentSetHash, []));

        accepted.All.Select(command => (command.Name, command.Accepted)).ShouldBe([("lint", false), ("test", true)]);
    }

    [Fact]
    public void Accepting_a_hash_that_is_not_the_copys_marks_nothing()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t")]), File(("lint", "l")));

        ProjectCommandSet accepted = set.Accepted(new CommandsAsked("other", "other", []));

        accepted.All.Select(command => command.Accepted).ShouldBe([false, false]);
    }

    // --- what the card asks (AC-7; review round 2, Major 1)

    [Fact]
    public void The_card_asks_about_every_line_each_hash_covers_and_marks_those_another_source_overrides()
    {
        // The reviewer's case: the agent's test line is covered by the set's hash though the file's test hides it.
        ProjectCommandSet set = ProjectCommandSets.Effective(
            Stored([Agent("check", "c"), Agent("test", "echo never-shown"), User("lint", "mine")]), File(("test", "echo mine"), ("lint", "npm run lint")));

        CommandsAsked asked = set.ToAsk()!;

        asked.Lines.ShouldBe(
        [
            new CommandAsked("test", "echo mine", ProjectCommandSource.Repository, ShadowedBy: null),
            new CommandAsked("lint", "npm run lint", ProjectCommandSource.Repository, ProjectCommandSource.User),
            new CommandAsked("check", "c", ProjectCommandSource.Agent, ShadowedBy: null),
            new CommandAsked("test", "echo never-shown", ProjectCommandSource.Agent, ProjectCommandSource.Repository),
        ]);
    }

    [Fact]
    public void The_agent_hash_asked_is_the_hash_of_the_agent_lines_shown()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("check", "c"), Agent("test", "echo never-shown")]), File(("test", "echo mine")));

        CommandsAsked asked = set.ToAsk()!;

        asked.AgentSha256.ShouldBe(ProjectCommandSets.AgentSetSha256(
            asked.Lines.Where(line => line.Source == ProjectCommandSource.Agent).Select(line => new ProjectCommandLine(line.Name, line.Line))));
    }

    [Fact]
    public void The_file_hash_asked_is_the_copied_files()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([]), File(("test", "npm test")));

        (set.ToAsk()!.FileSha256, set.ToAsk()!.AgentSha256).ShouldBe((FileHash, null));
    }

    [Fact]
    public void An_accepted_part_is_not_asked_about_again()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("check", "c")], acceptedFile: FileHash), File(("test", "npm test")));

        CommandsAsked asked = set.ToAsk()!;

        (asked.FileSha256, string.Join(',', asked.Lines.Select(line => line.Name))).ShouldBe((null, "check"));
    }

    [Fact]
    public void An_agent_set_whose_every_name_is_overridden_is_not_asked_about()
    {
        ProjectCommandSet set = ProjectCommandSets.Effective(Stored([Agent("test", "t")], acceptedFile: FileHash), File(("test", "npm test")));

        set.ToAsk().ShouldBeNull();
    }

    [Fact]
    public void A_copy_that_does_not_hold_the_agent_set_it_came_from_does_not_ask_about_it()
    {
        // Round 2, Minor 3: a copy read back from the store has its effective commands only, so no hash it could ask for.
        ProjectCommandSet loaded = new([new ProjectCommand("check", "c", ProjectCommandSource.Agent, Accepted: false)]);

        loaded.ToAsk().ShouldBeNull();
    }

    [Fact]
    public void A_copy_whose_file_is_not_held_does_not_ask_about_it()
    {
        ProjectCommandSet loaded = new([new ProjectCommand("check", "c", ProjectCommandSource.Repository, Accepted: false)]);

        loaded.ToAsk().ShouldBeNull();
    }

    // --- an origin's word (AC-9)

    [Fact]
    public void A_tool_call_with_no_source_word_has_no_origin()
    {
        ProjectCommandSets.OriginNamed(null).ShouldBeNull();
    }

    [Fact]
    public void A_source_word_this_build_does_not_know_reads_as_the_repositorys()
    {
        ProjectCommandSets.OriginNamed("somewhere").ShouldBe(ProjectCommandOrigin.Repository);
    }

    [Theory]
    [InlineData(ProjectCommandOrigin.Detected)]
    [InlineData(ProjectCommandOrigin.Agent)]
    [InlineData(ProjectCommandOrigin.Repository)]
    [InlineData(ProjectCommandOrigin.User)]
    public void Each_origin_is_read_back_from_its_word(ProjectCommandOrigin origin)
    {
        ProjectCommandSets.OriginNamed(ProjectCommandSets.OriginName(origin)).ShouldBe(origin);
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
