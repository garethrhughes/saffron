using Saffron.Core.Definitions;
using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>Feature 0051, AC-8, AC-10, AC-11 and AC-24: a project's commands by folder and name.</summary>
public sealed class ProjectCommandPartsTests
{
    private static readonly ProjectPart[] TwoParts = [new("", PartKinds.Dotnet), new("web", PartKinds.Node)];

    [Fact]
    public void A_users_line_belongs_to_its_folder_and_goes_before_the_detected_one()
    {
        ProjectCommandSet set = Set(TwoParts, Detected("", "test", "dotnet test"), Detected("web", "test", "npm test"), Users("web", "test", "npm run mine"));

        set.All.Select(command => (command.Folder, command.Line)).ShouldBe([("", "dotnet test"), ("web", "npm run mine")]);
        set.Find("test")!.Line.ShouldBe("dotnet test");
        set.Lines["test"].ShouldBe("dotnet test");
    }

    [Fact]
    public void The_repositorys_file_is_the_top_folders()
    {
        LoadedCommands file = new([1], "hash", new Dictionary<string, string>(StringComparer.Ordinal) { ["check"] = "make all" });

        ProjectCommandSet set = ProjectCommandSets.Effective(Stored(TwoParts, Detected("web", "check", "npm test")), file);

        set.All.Select(command => (command.Folder, command.Line, command.Source)).ShouldBe([("", "make all", ProjectCommandSource.Repository), ("web", "npm test", ProjectCommandSource.Detected)]);
        set.OwnCheck!.Line.ShouldBe("make all");
    }

    [Fact]
    public void A_line_kept_for_a_folder_that_is_no_part_now_is_not_among_the_commands() =>
        Set(TwoParts, Users("gone", "check", "npm test")).All.ShouldBeEmpty();

    [Fact]
    public void Accepting_and_naming_by_an_agent_leave_the_other_parts_as_they_were()
    {
        ProjectCommandSet set = Set(TwoParts, Detected("web", "check", "npm test"));

        ProjectCommandSet named = ProjectCommandSets.WithAgentNamed(set, [new ProjectCommandLine("check", "make all")], accepted: false);

        named.All.Select(command => (command.Folder, command.Source)).ShouldBe([("", ProjectCommandSource.Agent), ("web", ProjectCommandSource.Detected)], ignoreOrder: true);
        named.Accepted(named.ToAsk()!).Parts.Parts.ShouldBe(TwoParts);
        named.OwnCheck.ShouldBeNull();
    }

    [Theory]
    [InlineData(ProjectCommandSource.Detected, true, false, true)]
    [InlineData(ProjectCommandSource.Detected, false, true, false)]
    [InlineData(ProjectCommandSource.User, true, false, false)]
    [InlineData(ProjectCommandSource.User, true, true, true)]
    public void The_top_folders_check_is_left_out_with_its_part_and_the_projects_own_only_with_every_part(ProjectCommandSource source, bool topOut, bool webOut, bool leftOut)
    {
        ProjectPart[] parts = [new("", PartKinds.Dotnet) { LeftOut = topOut }, new("web", PartKinds.Node) { LeftOut = webOut }];

        ProjectCommandSet set = Set(parts, new StoredProjectCommand("check", "make all", source));

        set.Checks.Count.ShouldBe(leftOut ? 0 : 1);
        set.Lines.ContainsKey("check").ShouldBe(!leftOut);
        set.Find("check").ShouldNotBeNull();
    }

    /// <summary>AC-11, AC-12: which checks run.</summary>
    [Fact]
    public void Each_parts_check_that_isn_t_left_out_runs_in_the_parts_order()
    {
        ProjectPart[] parts = [new("", PartKinds.Dotnet), new("api", PartKinds.Go) { LeftOut = true }, new("mcp", PartKinds.Node), new("web", PartKinds.Node), new("z", PartKinds.Node) { PastCap = true }];
        StoredProjectCommand[] commands = [Detected("web", "check", "npm test"), Detected("mcp", "check", "npm run a"), Users("mcp", "check", "make mine"), Detected("api", "check", "go test ./..."), Detected("", "test", "dotnet test")];

        ProjectCommandSet set = Set(parts, commands);

        set.Checks.Select(check => (check.Folder, check.Line)).ShouldBe([("mcp", "make mine"), ("web", "npm test")]);
        set.Lines["check"].ShouldBe("make mine", "a workflow's run of the check has one to run");
        Set(parts, [.. commands, Detected("", "check", "dotnet test")]).Checks.Select(check => check.Folder).ShouldBe(["", "mcp", "web"]);
        Set(parts, [.. commands, Users("", "check", "make all")]).Checks.Select(check => check.Line).ShouldBe(["make all"]);
        set.WithAbsent(["mcp"]).ChecksHere.Select(check => check.Folder).ShouldBe(["web"]);
        set.WithAbsent(["mcp"]).Checks.Count.ShouldBe(2);
    }

    [Fact]
    public void A_look_with_folders_not_there_is_read_back_as_it_was_written()
    {
        ProjectPartsLook look = ProjectPartsLook.Whole with { Absent = ["web", "a b"] };

        ProjectPartsLook.Read(look.Write()).ShouldBe(look);
        look.ShouldNotBe(ProjectPartsLook.Whole);
        ProjectPartsLook.Read("""{"state":"Whole"}""")!.Absent.ShouldBeEmpty("one from before");
    }

    [Fact]
    public void A_check_of_any_part_is_a_check_of_the_project() =>
        (Set(TwoParts, Detected("web", "check", "npm test")).AnyPartHasCheck, Set(TwoParts, Detected("web", "test", "npm test")).AnyPartHasCheck).ShouldBe((true, false));

    private static StoredProjectCommand Detected(string folder, string name, string line) => new(name, line, ProjectCommandSource.Detected) { Folder = folder };

    private static StoredProjectCommand Users(string folder, string name, string line) => new(name, line, ProjectCommandSource.User) { Folder = folder };

    private static StoredProjectCommands Stored(ProjectPart[] parts, params StoredProjectCommand[] commands) => new(commands, ProjectCommandsState.None) { Parts = parts };

    private static ProjectCommandSet Set(ProjectPart[] parts, params StoredProjectCommand[] commands) => ProjectCommandSets.Effective(Stored(parts, commands), null);
}
