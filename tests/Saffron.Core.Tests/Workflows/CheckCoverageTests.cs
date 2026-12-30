using Saffron.Core.Projects;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0051, AC-18, AC-20 and AC-21: which projects a check covered, and which it didn't.</summary>
public sealed class CheckCoverageTests
{
    private static readonly ProjectPart Top = new("", PartKinds.Dotnet);
    private static readonly ProjectPart Web = new("web", PartKinds.Node);
    private static readonly ProjectPart Api = new("api", PartKinds.Go);

    [Fact]
    public void Only_a_part_whose_own_check_passed_is_covered()
    {
        CheckCoverage coverage = Of(Set([Top, Api, Web]), [Ran("", 0), Ran("api", 1), Ran("web", 0)]);

        coverage.Covered.ShouldBe(["Covered: the top folder, web/.", "Ran for: api/."]);
        coverage.NotCovered.ShouldBeEmpty();
    }

    [Fact]
    public void One_past_its_time_ran_and_one_lost_did_not()
    {
        CheckCoverage coverage = Of(Set([Top, Api, Web]), [new CheckPart("api", "go", CheckPartEnd.TimedOut, null), new CheckPart("web", "node", CheckPartEnd.Lost, null), new CheckPart("", "dotnet", CheckPartEnd.Lost, null)]);

        coverage.Covered.ShouldBe(["Ran for: api/."]);
        coverage.NotCovered.ShouldBe(["web is gone or can't be used, so it wasn't checked.", "The top folder is gone or can't be used, so it wasn't checked."]);
    }

    [Fact]
    public void Every_part_that_did_not_run_is_named_with_why()
    {
        ProjectPart[] parts = [Top, Api with { LeftOut = true }, new("gone", "node"), new("infra", "make+node"), new("past", "node") { PastCap = true }, Web];
        ProjectCommandSet set = Set(parts, ProjectPartsLook.Whole with { Over = 3, Absent = ["gone"] }, "web", "gone");

        CheckCoverage coverage = Of(set, [Ran("web", 0)]);

        coverage.NotCovered.ShouldBe(
        [
            "Not covered: api/ (Go), left out in Settings.",
            "Not covered: gone/ (Node), which wasn't there when this thread started.",
            "Not covered: the top folder (.NET), infra/ (Make, Node), which have no check.",
            "Not covered: past/ (Node) and 2 more, more than Saffron takes.",
        ]);
        CheckCoverage.CountOf(set).ShouldBe(8);
    }

    [Fact]
    public void A_project_of_one_part_that_is_checked_whole_says_nothing_more()
    {
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], new ProjectLook(PartsLookState.Whole) { Parts = [Top], NotKnown = [new("a", "")] }).ShouldBeNull();
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], null).ShouldBeNull();
        CheckCoverage.Of(ProjectCommandSet.Empty, [Ran("", 0)], null).ShouldBeNull();
    }

    /// <summary>Code review of piece 2, suggestion 5: nothing was wrong with the check, and every check of a large repository would say it.</summary>
    [Fact]
    public void A_look_that_was_cut_is_not_said_of_a_project_of_one_part()
    {
        ProjectLook cut = new(PartsLookState.Cut) { Parts = [Top] };
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], cut).ShouldBeNull();
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], cut with { Parts = [Top, Web] })!.NotCovered.ShouldBe(["Not covered: web/ (Node), not among this thread's projects."]);
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], cut with { State = PartsLookState.Late })!.NotCovered.Count.ShouldBe(1);
    }

    /// <summary>Code review of 83f4f37f: of a repository of one part only what came since the thread started is said, beside a line that isn't the one that would be detected now.</summary>
    [Fact]
    public void Of_one_part_only_the_members_that_were_not_there_at_the_start_are_said()
    {
        ProjectPartsLook start = ProjectPartsLook.Whole with { Members = [new("a", "")] };
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top], NotKnown = [new("a", ""), new("b", "")], Changed = [""] };

        Of(Set([Top], start, ""), [Ran("", 0)], look).NotCovered.ShouldBe(["Not known to be covered: b/, a member of the top folder's workspace."]);
        CheckCoverage.Of(Set([Top], start, ""), [Ran("", 0)], look with { NotKnown = [new("a", "")] }).ShouldBeNull();
        CheckCoverage.Of(Set([Top], start, ""), [Ran("", 0)], look with { Changed = [] }).ShouldBeNull();
    }

    [Fact]
    public void A_check_of_a_folder_with_no_project_that_Saffron_knows_counts_and_leaves_the_others_said()
    {
        // command-finder names one for the top folder, though only web/ has a project's files.
        ProjectCommandSet set = new([Check("", ProjectCommandSource.Agent), Check("web", ProjectCommandSource.Detected)], null, new ThreadProjectParts([Web], ProjectPartsLook.Whole));

        CheckCoverage.CountOf(set).ShouldBe(2);
        Of(set, [Ran("", 0), Ran("web", 1)]).Covered.ShouldBe(["Covered: the top folder.", "Ran for: web/."]);
    }

    [Fact]
    public void A_project_that_is_there_now_and_not_among_the_threads_is_named()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, new("tools", "node")] };

        CheckCoverage coverage = CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], look)!;

        coverage.Covered.ShouldBe(["Covered: the top folder."]);
        coverage.NotCovered.ShouldBe(["Not covered: tools/ (Node), not among this thread's projects."]);
    }

    [Theory]
    [InlineData(PartsLookState.Cut, "This folder has more files than Saffron lists, so it didn't look for other projects.")]
    [InlineData(PartsLookState.Late, "Looking for other projects took too long, so there may be some that weren't checked.")]
    [InlineData(PartsLookState.Failed, "Saffron couldn't look for other projects, so there may be some that weren't checked.")]
    public void A_look_that_was_cut_is_said(PartsLookState state, string said) =>
        CheckCoverage.Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0)], new ProjectLook(state) { Parts = [Top, Web] })!.NotCovered.ShouldBe([said]);

    [Fact]
    public void The_projects_own_check_covers_nobody_knows_what()
    {
        ProjectCommandSet set = new([new ProjectCommand("check", "make all", ProjectCommandSource.User, true)], null, new ThreadProjectParts([Top, Api, Web], ProjectPartsLook.Whole));

        CheckCoverage coverage = Of(set, [Ran("", 0)]);

        coverage.Covered.ShouldBeEmpty();
        coverage.NotCovered.ShouldBe(["This is the project's own check. Saffron found 3 projects here, and can't tell which of them it covers."]);
        CheckCoverage.Of(new([new ProjectCommand("check", "make all", ProjectCommandSource.User, true)], null, new ThreadProjectParts([Top], null)), [Ran("", 0)], null).ShouldBeNull();
        CheckCoverage.Of(new([new ProjectCommand("check", "make all", ProjectCommandSource.Repository, true)], null, new ThreadProjectParts([Web], null)), [Ran("", 0)], null)!.NotCovered[0].ShouldContain("found 1 project here");
    }

    [Fact]
    public void A_member_is_covered_only_by_the_detected_check_of_the_part_that_names_it()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Web], Known = [new("src/a", ""), new("src/b", ""), new("web/x", "web")] };

        Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0)], look).NotCovered.ShouldBeEmpty();
        Of(Set([Top with { LeftOut = true }, Web], null, "web"), [Ran("web", 0)], look).NotCovered.ShouldContain("Not covered: src/a/, src/b/, members of the top folder's workspace.");
        ProjectCommandSet replaced = new(
            [Check("", ProjectCommandSource.Detected), Check("web", ProjectCommandSource.User)], null, new ThreadProjectParts([Top, Web], ProjectPartsLook.Whole));
        Of(replaced, [Ran("", 0), Ran("web", 0)], look).NotCovered.ShouldBe(["Not covered: web/x/, a member of web's workspace."]);
    }

    [Fact]
    public void A_folder_whose_tests_the_part_above_may_run_is_not_known_to_be_covered()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Web], NotKnown = [new("web/a", "web"), new("py/x", "py") { IsBelowPytest = true }], MoreNotKnown = 2 };

        Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0), Ran("py", 0)], look).NotCovered.ShouldBe(
            ["Not known to be covered: web/a/, a member of web's workspace.", "Not known to be covered: py/x/ and 2 more, below a folder that runs pytest."]);
    }

    /// <summary>Code review of piece 2: nobody runs what goes with a project where nothing ran.</summary>
    [Fact]
    public void The_members_of_a_lost_project_are_not_covered()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Web], Known = [new("src/a", "")], NotKnown = [new("web/x", "web")], Untested = [new("web", "python", IsKnown: true)] };

        Of(Set([Top, Web], null, "", "web"), [new CheckPart("", "dotnet", CheckPartEnd.Lost, null), new CheckPart("web", "node", CheckPartEnd.Lost, null)], look).NotCovered.Skip(2).ShouldBe(
            ["Not covered: src/a/, a member of the top folder's workspace.", "Not covered: web/x/, a member of web's workspace."]);
    }

    [Fact]
    public void The_tests_of_a_kind_that_the_detected_check_leaves_out_are_named()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Web], Untested = [new("", "node+python", IsKnown: true), new("web", "python", IsKnown: false), new("api", "node", IsKnown: true)] };

        Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0)], look).NotCovered.ShouldBe(["Not covered: the Node and Python tests in the top folder.", "Not known to be covered: the Python tests in web/."]);
    }

    /// <summary>Infosec M-1: what the look counted or couldn't see is said, also where every check passed.</summary>
    [Theory]
    [InlineData(1, "Not covered: 1 folder with project files, too far down.", "Not covered: 1 folder that Saffron couldn't read.", "Not covered: 1 folder whose name isn't text.")]
    [InlineData(3, "Not covered: 3 folders with project files, too far down.", "Not covered: 3 folders that Saffron couldn't read.", "Not covered: 3 folders whose names aren't text.")]
    public void What_the_look_could_only_count_is_said(int count, params string[] said)
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Web], TooDeep = count, Unread = count, NotText = count };

        Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0)], look).NotCovered.ShouldBe(said);
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], look with { Parts = [Top] }, forAgents: true)!.NotCovered.ShouldBe(said);
    }

    [Fact]
    public void New_projects_past_the_most_that_are_named_are_counted()
    {
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, new("a", "node") { PastCap = true }], Over = 3 };

        Of(Set([Top], null, ""), [Ran("", 0)], look).NotCovered.ShouldBe(["Not covered: a/ (Node) and 2 more, not among this thread's projects."]);
        Of(Set([Top], ProjectPartsLook.Whole with { Over = 3 }, ""), [Ran("", 0)], look with { Parts = [Top] }).NotCovered.ShouldBe(["Not covered: 3 more, more than Saffron takes."]);
    }

    /// <summary>Infosec M-2: a folder's name can't pass for a list, for what a check did or for another folder.</summary>
    [Fact]
    public void A_name_that_reads_as_a_part_of_the_sentence_stands_in_quotes()
    {
        ProjectPart[] parts = [new("backend/, frontend", "node"), new("the top folder", "node"), new("web passed, api", "node"), new("a\"b/c", "node"), new("Bücher_1.x-y/z", "node")];

        CheckCoverage coverage = Of(Set(parts), [Ran("backend/, frontend", 0), Ran("the top folder", 0), new CheckPart("web passed, api", "node", CheckPartEnd.Lost, null)]);

        coverage.Covered.ShouldBe(["Covered: \"backend/, frontend/\", \"the top folder/\"."]);
        coverage.NotCovered.ShouldBe(["\"web passed, api\" is gone or can't be used, so it wasn't checked.", "Not covered: \"a\uFFFDb/c/\" (Node), Bücher_1.x-y/z/ (Node), which have no check."]);
        ProjectLook look = new(PartsLookState.Whole) { NotKnown = [new("a, b", "the top folder")] };
        Of(Set([Top, Web], null, "", "web"), [Ran("", 0), Ran("web", 0), Ran("the top folder", 0)], look).NotCovered.ShouldBe(["Not known to be covered: \"a, b/\", a member of \"the top folder\"'s workspace."]);
    }

    /// <summary>Infosec M-3: an agent is told only the names that are in the last commit; of any other folder, that there is one.</summary>
    [Fact]
    public void For_agents_a_folder_that_the_thread_does_not_keep_is_only_counted()
    {
        ProjectLook look = new(PartsLookState.Whole)
        {
            Parts = [Top, Web, new("secret-client", "node")],
            Known = [new("src/hidden", "")],
            NotKnown = [new("web/a", "web"), new("web/ignored", "web"), new("web/ignored-2", "web")],
            MoreNotKnown = 4,
        };
        ProjectCommandSet set = new(
            [Check("", ProjectCommandSource.Agent), Check("web", ProjectCommandSource.Detected)], null,
            new ThreadProjectParts([Top, Web], ProjectPartsLook.Whole with { Members = [new("web/a", "web")] }));

        CheckCoverage.Of(set, [Ran("", 0), Ran("web", 0)], look, forAgents: true)!.NotCovered.ShouldBe(
        [
            "Not covered: 2 folders with project files that aren't among this thread's projects.",
            "Not known to be covered: web/a/, a member of web's workspace.",
            "Not known to be covered: 6 folders with project files that aren't among this thread's projects.",
        ]);
        string.Join(' ', Of(set, [Ran("", 0), Ran("web", 0)], look).NotCovered).ShouldSatisfyAllConditions(
            row => row.ShouldContain("Not covered: secret-client/ (Node), not among this thread's projects."),
            row => row.ShouldContain("Not covered: src/hidden/, a member of the top folder's workspace."),
            row => row.ShouldContain("web/a/, web/ignored/, web/ignored-2/ and 4 more, members of web's workspace."));
        CheckCoverage.Of(Set([Top], null, ""), [Ran("", 0)], new ProjectLook(PartsLookState.Whole) { Parts = [Top, new("x", "node")] }, forAgents: true)!.NotCovered
            .ShouldBe(["Not covered: 1 folder with project files that isn't among this thread's projects."]);
    }

    [Fact]
    public void A_long_list_is_counted_and_a_name_is_drawn_safe()
    {
        ProjectPart[] parts = [Top, .. Enumerable.Range(0, 20).Select(index => new ProjectPart($"p\u202E{index:00}", "node"))];

        string said = Of(Set(parts, null, ""), [Ran("", 0)]).NotCovered.ShouldHaveSingleItem();

        said.ShouldStartWith("Not covered: \"p\uFFFD00/\" (Node), \"p\uFFFD01/\" (Node), ");
        said.ShouldEndWith("\"p\uFFFD15/\" (Node) and 4 more, which have no check.");
    }

    // --- AC-14, AC-15 and AC-20: a loop's round, and what the thread changed

    [Fact]
    public void A_project_that_was_not_run_this_round_is_neither_covered_nor_without_a_check()
    {
        ProjectCommandSet set = Set([Top, Api, Web], null, "", "api", "web");
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top, Api, Web], NotKnown = [new("api/x", "api"), new("web/ui", "web")], Known = [new("src", "")] };

        CheckCoverage coverage = CheckCoverage.Of(set, [Ran("web", 0)], look, round: new CheckRound(["", "api"], "Every project's check last ran before the change.", Changed("web/a.js")))!;

        coverage.Covered.ShouldBe(["Covered: web/."]);
        coverage.NotCovered.ShouldBe(["Not run this round: the top folder, api/.", "Every project's check last ran before the change.", "Not known to be covered: web/ui/, a member of web's workspace."]);
    }

    [Fact]
    public void One_that_passed_before_on_the_same_files_is_covered_and_said_apart()
    {
        CheckCoverage coverage = CheckCoverage.Of(Set([Api, Web], null, "api", "web"), [Ran("api", 1), Ran("web", 0) with { Earlier = true }], null, round: new CheckRound([], "never said", null, FilesChanged: true))!;

        coverage.Covered.ShouldBe(["Passed before, on the same files: web.", "Covered: web/.", "Ran for: api/."]);
        coverage.NotCovered.ShouldBe(["Files changed while the check ran."]);
    }

    /// <summary>Infosec of ce897a38, L-1.</summary>
    [Fact]
    public void That_it_can_not_be_told_whether_files_changed_is_said()
    {
        CheckCoverage.Of(Set([Api, Web], null, "api", "web"), [Ran("api", 0), Ran("web", 0)], null, round: new CheckRound([], string.Empty, null, FilesChanged: null))!.NotCovered
            .ShouldBe(["Saffron couldn't tell whether files changed while the check ran."]);
    }

    [Fact]
    public void What_the_thread_changed_and_no_check_covers_is_said()
    {
        ProjectCommandSet set = Set([Top, Api with { LeftOut = true }, Web], null, "web");
        CheckChanges changes = CheckChanges.Of([.. Entries("App.cs", "api/a.go", "web/a.js", "web/examples/b.js", "web/dist/c.js")], string.Empty, ["", "api", "web"]);

        string[] first = ["Not covered: api/ (Go), left out in Settings.", "Not covered: the top folder (.NET), which has no check.", "Not covered: the top folder (.NET), api/ (Go), which this thread changed."];
        CheckRound round = new([], string.Empty, changes);
        CheckCoverage.Of(set, [Ran("web", 0)], null, round: round)!.NotCovered.ShouldBe([.. first, "Not covered: web/dist/, web/examples/, folders Saffron skips, which this thread changed."]);

        // A folder's name the thread keeps nothing of is the user's alone.
        CheckCoverage.Of(set, [Ran("web", 0)], null, forAgents: true, round)!.NotCovered.ShouldBe([.. first, "Not covered: 2 folders Saffron skips, which this thread changed."]);
    }

    [Theory]
    [InlineData(1, "1 changed file belongs to no project.")]
    [InlineData(3, "3 changed files belong to no project.")]
    public void Changed_files_of_no_project_are_counted(int count, string said)
    {
        CheckChanges changes = CheckChanges.Of([.. Entries([.. Enumerable.Range(0, count).Select(index => $"{index}.txt")])], string.Empty, ["api", "web"]);

        CheckCoverage.Of(Set([Api, Web], null, "api", "web"), [Ran("api", 0), Ran("web", 0)], null, round: new CheckRound([], string.Empty, changes))!.NotCovered.ShouldBe([said]);
    }

    /// <summary>AC-4 and AC-18: of a project of one part, a member that may not be covered is said once the thread has changed it, and nothing else of the changes is.</summary>
    [Fact]
    public void Of_a_project_of_one_part_only_a_changed_member_is_said()
    {
        ProjectCommandSet set = Set([Top], ProjectPartsLook.Whole with { Members = [new("packages/api", ""), new("packages/ui", "")] }, "");
        ProjectLook look = new(PartsLookState.Whole) { Parts = [Top], NotKnown = [new("packages/api", ""), new("packages/ui", "")] };

        CheckCoverage.Of(set, [Ran("", 0)], look, round: new CheckRound([], string.Empty, Changed("packages/api/a.js", "examples/b.js", "c.js")))!.NotCovered
            .ShouldBe(["Not known to be covered: packages/api/, a member of the top folder's workspace."]);
        CheckCoverage.Of(set, [Ran("", 0)], look, round: new CheckRound([], string.Empty, Changed("examples/b.js", "c.js"))).ShouldBeNull();
        CheckCoverage.Of(set, [Ran("", 0)], look, round: new CheckRound([], string.Empty, null)).ShouldBeNull();
    }

    private static CheckChanges Changed(params string[] paths) => CheckChanges.Of([.. Entries(paths)], string.Empty, ["", "api", "web"]);

    private static IEnumerable<Saffron.Core.Git.ChangedEntry> Entries(params string[] paths) =>
        paths.Select(path => new Saffron.Core.Git.ChangedEntry(Saffron.Core.Git.RawChange.Modified, "", "", "", "", System.Text.Encoding.UTF8.GetBytes(path)));

    private static CheckPart Ran(string folder, int code) => new(folder, "node", CheckPartEnd.Exited, code);

    private static ProjectCommand Check(string folder, ProjectCommandSource source) => new("check", "x", source, true) { Folder = folder };

    private static ProjectCommandSet Set(ProjectPart[] parts, ProjectPartsLook? look = null, params string[] checks) =>
        new([.. (checks.Length == 0 ? [] : checks).Select(folder => Check(folder, ProjectCommandSource.Detected))], null, new ThreadProjectParts(parts, look ?? ProjectPartsLook.Whole));

    private static CheckCoverage Of(ProjectCommandSet set, CheckPart[] ran, ProjectLook? look = null) => CheckCoverage.Of(set, ran, look)!;
}
