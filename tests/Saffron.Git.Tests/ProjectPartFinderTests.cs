using System.Diagnostics;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;
using Saffron.Core.Projects;
using Saffron.Core.Workflows;
using Saffron.Platform.Linux.Files;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0051, AC-1 to AC-8: a project's parts and their commands, in real repositories and folders.</summary>
[HostOnly(HostNeed.RealGit)]
public sealed class ProjectPartFinderTests : IDisposable
{
    private const string Node = """{ "scripts": { "test": "x" } }""";
    private const string NodeCheck = "npm install --no-package-lock && npm test";

    private readonly GitSandbox _sandbox = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _sandbox.Dispose();

    [Fact]
    public async Task Each_folder_with_project_files_has_its_own_commands()
    {
        string repository = Repository(("App.slnx", "<Solution><Project Path=\"src/App.Tests/App.Tests.csproj\" /></Solution>"), ("src/App.Tests/App.Tests.csproj", "<Project />"),
            ("web/package.json", Node), ("infra/package.json", Node), ("docs/readme.md", "x"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.ShouldBe([new ProjectPart("", "dotnet"), new ProjectPart("infra", "node"), new ProjectPart("web", "node")]);
        found.Commands.Where(command => command.Name == "check").Select(command => (command.Folder, command.Line)).ShouldBe(
            [("", "dotnet build App.slnx && dotnet test App.slnx"), ("infra", NodeCheck), ("web", NodeCheck)]);
        found.Look.Write().ShouldBe(ProjectPartsLook.Whole.Write());
    }

    [Fact]
    public async Task The_top_folder_is_not_a_part_when_it_has_no_project_files()
    {
        string repository = Repository(("backend/go.mod", "module x"));

        (await (await DetectorAsync()).DetectAsync(repository, Token)).Parts.ShouldBe([new ProjectPart("backend", "go")]);
    }

    [Fact]
    public async Task No_name_of_a_repository_is_in_any_line()
    {
        string[] folders = ["-rf", "a b", "$(id)", "a;b", "ü", "x\u202Ey"];
        string repository = Repository([.. folders.Select(folder => (folder + "/package.json", """{ "name": "marked-text", "scripts": { "test": "marked-text", "build": "marked-text" } }""")), ("n/marked name.sln", "")]);

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe([.. folders.Append("n").Order(StringComparer.Ordinal)]);
        string[] allowed = ["npm install --no-package-lock", "npm run build", "npm test", "npm install --no-package-lock && npm run build && npm test", "dotnet build"];
        found.Commands.Select(command => command.Line).Distinct().ShouldBe(allowed, ignoreOrder: true);
    }

    [Fact]
    public async Task What_is_not_committed_is_no_part_but_the_top_folder_is_read_as_it_is()
    {
        string repository = Repository(("web/package.json", Node));
        Write(repository, "new/package.json", Node);
        Write(repository, "go.mod", "module x");

        (await (await DetectorAsync()).DetectAsync(repository, Token)).Parts.Select(part => part.Folder).ShouldBe(["", "web"]);
    }

    [Fact]
    public async Task A_ci_file_chooses_only_for_the_top_folder()
    {
        string repository = Repository(("package.json", Node), ("web/package.json", Node), (".github/workflows/ci.yml", "run: pnpm install\n"), ("web/.github/workflows/ci.yml", "run: pnpm install\n"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Commands.Where(command => command.Name == "test").Select(command => command.Line).ShouldBe(["pnpm test", "npm test"]);
    }

    [Fact]
    public async Task A_workspaces_member_is_no_part_and_is_named_as_not_known_to_be_covered()
    {
        string repository = Repository(("package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }"""), ("packages/api/package.json", Node), ("other/package.json", Node));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["", "other"]);
        found.Look.Members.ShouldBe([new PartMember("packages/api", "")]);
    }

    [Fact]
    public async Task A_makefile_or_a_python_project_is_a_part_only_by_what_it_holds()
    {
        string repository = Repository(
            ("docs/Makefile", "html:\n\tx\n"), ("tool/Makefile", "test:\n\tx\n"), ("py/pyproject.toml", "[tool.pytest]\n"), ("lib/pyproject.toml", "[build]\n"),
            ("py/app/tests/test_a.py", "x"), ("svc/tests/test_b.py", "x"));

        (await (await DetectorAsync()).DetectAsync(repository, Token)).Parts.ShouldBe([new ProjectPart("py", "python"), new ProjectPart("svc", "python"), new ProjectPart("tool", "make")]);
    }

    [Fact]
    public async Task A_solutions_project_with_python_tests_of_its_own_is_a_part_since_nothing_above_runs_them()
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"svc/svc.csproj\" /><Project Path=\"App.Tests/App.Tests.csproj\" /></Solution>"), ("svc/svc.csproj", "<Project />"), ("svc/tests/test_a.py", "x"),
            ("App.Tests/App.Tests.csproj", "<Project />"));

        (await (await DetectorAsync()).DetectAsync(repository, Token)).Parts.Select(part => part.Folder).ShouldBe(["", "svc"]);
    }

    [Fact]
    public async Task A_solutions_project_with_python_tests_below_a_part_that_runs_pytest_is_not_known_to_be_covered()
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"py/svc/svc.Tests.csproj\" /></Solution>"), ("py/pytest.ini", "[pytest]\n"), ("py/svc/svc.Tests.csproj", "<Project />"), ("py/svc/tests/test_a.py", "x"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["", "py"]);
        found.Look.Members.ShouldBe([new PartMember("py/svc", "py") { IsBelowPytest = true }], "the solution's check tests its project, and nothing says for sure that pytest looks there");
    }

    /// <summary>pytest's own settings can keep it out of a folder below, so a part above that runs pytest says nothing for sure of another folder's tests.</summary>
    [Fact]
    public async Task Python_tests_below_a_part_that_runs_pytest_are_not_known_to_be_covered()
    {
        string repository = Repository(
            ("pyproject.toml", "[tool.pytest.ini_options]\ntestpaths = [\"tests\"]\n"), ("tests/test_top.py", "x"), ("svc/tests/test_a.py", "x"),
            ("web/pytest.ini", "[pytest]\n"), ("web/app/tests/test_b.py", "x"), ("a/b/c/d/e/tests/test_c.py", "x"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["", "web"]);
        found.Look.Members.ShouldBe([new PartMember("svc", "") { IsBelowPytest = true }, new PartMember("web/app", "web") { IsBelowPytest = true }]);
        found.Look.TooDeep.ShouldBe(1, "it isn't known to be tested");
    }

    /// <summary>AC-4: what a check runs tests with is its test stage's tool, not every tool in it.</summary>
    [Fact]
    public async Task A_cargo_workspace_that_the_check_above_builds_and_does_not_test_is_said()
    {
        string repository = Repository(("package.json", Node), ("Cargo.toml", "[workspace]\nmembers = [\"crates/*\"]\n"), ("crates/a/Cargo.toml", "[package]\nname = \"a\"\n"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Commands.Single(command => command.Name == "check").Line.ShouldBe("npm install --no-package-lock && cargo build && npm test");
        (found.Parts.Single().Folder, found.Look.Members.ShouldHaveSingleItem()).ShouldBe(("", new PartMember("crates/a", "")));
    }

    [Fact]
    public async Task Python_tests_below_a_top_folder_with_pytest_settings_whose_check_runs_dotnet_test_are_a_part()
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"App.Tests/App.Tests.csproj\" /></Solution>"), ("App.Tests/App.Tests.csproj", "<Project />"), ("pytest.ini", "[pytest]\n"), ("svc/tests/test_a.py", "x"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Commands.Where(command => command.Name == "check").Select(command => (command.Folder, command.Line)).ShouldBe([("", "dotnet build App.slnx && dotnet test App.slnx"), ("svc", "python -m pytest")]);
    }

    [Theory]
    [InlineData("svc/Makefile", "html:\n\tx\n", false)]
    [InlineData("svc/pyproject.toml", "[build]\n", false)]
    [InlineData("svc/Extra.csproj", "<Project />", false)]
    [InlineData("svc/package.json", "{}", false)]
    [InlineData("svc/Makefile", "test:\n\tx\n", true)]
    [InlineData("svc/package.json", "{\"scripts\":{\"test\":\"x\"}}", true)]
    [InlineData("svc/pyproject.toml", "[tool.pytest]\n", true)]
    [InlineData("svc/go.mod", "module x", true)]
    public async Task A_marker_that_gives_no_command_makes_no_part_of_a_folder_another_marker_of_which_is_named_above(string path, string text, bool isPart)
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"svc/svc.csproj\" /><Project Path=\"App.Tests/App.Tests.csproj\" /></Solution>"), ("svc/svc.csproj", "<Project />"), ("App.Tests/App.Tests.csproj", "<Project />"), (path, text));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(isPart ? ["", "svc"] : [""]);
        found.Look.Members.ShouldBe(isPart ? [] : [new PartMember("svc", "")]);
    }

    [Fact]
    public async Task A_project_too_far_down_that_the_solution_above_builds_and_tests_is_not_counted()
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"a/b/c/d/e/App.Tests.csproj\" /></Solution>"), ("a/b/c/d/e/App.Tests.csproj", "<Project />"), ("a/b/c/d/f/Other.csproj", "<Project />"));

        (await (await DetectorAsync()).DetectAsync(repository, Token)).Look.TooDeep.ShouldBe(1);
    }

    [Fact]
    public async Task Of_the_members_and_the_folders_past_a_cap_the_first_are_kept_by_name_and_the_rest_counted()
    {
        string repository = Repository(
            [("package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }"""),
             .. Enumerable.Range(100, ProjectPartFinder.MostMembersKept + 3).Select(number => ($"packages/p{number}/package.json", Node)),
             .. Enumerable.Range(100, ProjectPartFinder.MostParts - 1 + ProjectPartFinder.MostPastCapKept + 2).Select(number => ($"web{number}/package.json", Node))]);

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        (found.Look.Members.Count, found.Look.MoreMembers, found.Look.Members[^1].Folder).ShouldBe((64, 3, "packages/p163"));
        (found.Parts.Count(part => part.PastCap), found.Look.Over, found.Parts[^1].Folder).ShouldBe((32, 34, "web146"));
    }

    [Fact]
    public async Task Past_the_most_folders_that_are_looked_into_the_rest_are_only_counted()
    {
        string folder = _sandbox.Combine("plain");
        Write(folder, "package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }""");
        foreach (int number in Enumerable.Range(10_000, ProjectPartFinder.MostCandidates + 2))
        {
            Write(folder, $"packages/p{number}/package.json", "{}");
        }

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(folder, Token);

        (found.Look.Over, found.Look.Members.Count + found.Look.MoreMembers).ShouldBe((2, ProjectPartFinder.MostCandidates));
    }

    /// <summary>Infosec L-3: a project the last commit holds is never dropped with nothing said.</summary>
    [Fact]
    public async Task A_project_of_the_last_commit_that_is_not_there_now_is_counted()
    {
        string repository = Repository(("api/package.json", Node), ("web/package.json", Node), ("gone/tests/test_a.py", "x"), ("docs/Makefile", "html:\n\tx\n"), ("lib/pyproject.toml", "[build]\n"));
        Directory.Delete(Path.Combine(repository, "web"), recursive: true);
        Directory.Delete(Path.Combine(repository, "gone", "tests"), recursive: true);

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["api"]);
        found.Look.NotThere.ShouldBe(2, "a Makefile with no check, and a pyproject.toml with no tests, are simply no projects");
        ProjectPartsLook.Read(found.Look.Write()).ShouldBe(found.Look);
    }

    /// <summary>What of a folder's project files couldn't be read is said too, and never as gone.</summary>
    [Theory]
    [InlineData("many entries")]
    [InlineData("many tests")]
    [InlineData("a file with no permission")]
    [InlineData("a folder with no permission")]
    [InlineData("tests with no permission")]
    [InlineData("a large file")]
    public async Task A_project_that_is_there_and_cannot_be_read_is_counted(string what)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Nothing is kept from root.");
        bool python = what.Contains("tests", StringComparison.Ordinal);
        string repository = Repository(("api/package.json", Node), what == "a large file" ? ("web/Makefile", "test:\n\tx\n") : python ? ("web/tests/test_a.py", "x") : ("web/package.json", Node));
        string web = Path.Combine(repository, "web");
        string? shut = what switch
        {
            "a file with no permission" => Path.Combine(web, "package.json"),
            "a folder with no permission" => web,
            "tests with no permission" => Path.Combine(web, "tests"),
            _ => null,
        };
        if (shut is not null)
        {
            Permit(shut, UnixFileMode.None);
        }
        else if (what == "a large file")
        {
            File.WriteAllText(Path.Combine(web, "Makefile"), "test:\n\tx\n" + new string('#', MarkerFileReader.MaxFileBytes));
        }
        else
        {
            for (int number = 0; number <= MarkerFileReader.MaxEntriesListed; number++)
            {
                File.WriteAllText(Path.Combine(web, python ? "tests" : ".", $"n{number}"), string.Empty);
            }
        }

        try
        {
            ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

            found.Parts.Select(part => part.Folder).ShouldBe(["api"]);
            (found.Look.Unread, found.Look.NotThere).ShouldBe((1, 0));
            ProjectPartsLook.Read(found.Look.Write()).ShouldBe(found.Look);
        }
        finally
        {
            if (shut is not null)
            {
                Permit(shut, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_folder_whose_python_tests_are_gone_or_links_is_counted_as_not_there(bool link)
    {
        string repository = Repository(("api/package.json", Node), ("svc/tests/test_a.py", "x"), ("svc/tests/other.py", "x"));
        string test = Path.Combine(repository, "svc", "tests", "test_a.py");
        File.Delete(test);
        if (link)
        {
            File.CreateSymbolicLink(test, "other.py");
        }

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        (found.Parts.Single().Folder, found.Look.NotThere, found.Look.Unread).ShouldBe(("api", 1, 0));
    }

    private static void Permit(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }

    /// <summary>Infosec L-6: between the look at a folder and the read of its files, the folder is changed for a link.</summary>
    [Fact]
    public async Task A_folder_that_becomes_a_link_before_its_files_are_opened_gives_nothing()
    {
        string repository = Repository(("web/package.json", Node), ("other/docs/package.json", Node));
        string web = Path.Combine(repository, "web");
        SwappingReader reader = new(new StatxFileIdentityReader(), relative =>
        {
            if (relative.StartsWith("web/", StringComparison.Ordinal) && Directory.Exists(web) && new DirectoryInfo(web).LinkTarget is null)
            {
                Directory.Delete(web, recursive: true);
                Directory.CreateSymbolicLink(web, Path.Combine("other", "docs"));
            }
        });

        FoundParts found = await new ProjectPartFinder(reader, await _sandbox.ToolAsync()).FindAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["other/docs"]);
        found.Look.NotThere.ShouldBe(1);
    }

    [Fact]
    public async Task A_link_on_the_way_is_never_followed()
    {
        string repository = Repository(("web/app/package.json", Node), ("api/package.json", Node));
        string elsewhere = _sandbox.Combine("elsewhere");
        Write(elsewhere, "app/package.json", Node);
        Directory.Delete(Path.Combine(repository, "web"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(repository, "web"), elsewhere);
        File.Delete(Path.Combine(repository, "api", "package.json"));
        File.CreateSymbolicLink(Path.Combine(repository, "api", "package.json"), Path.Combine(elsewhere, "app", "package.json"));

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.ShouldBeEmpty();
        found.Look.NotThere.ShouldBe(2);
    }

    [Fact]
    public async Task Sixteen_parts_have_commands_and_the_rest_are_counted()
    {
        string repository = Repository([.. Enumerable.Range(10, 20).Select(number => ($"p{number}/package.json", Node))]);

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(repository, Token);

        found.Parts.Count(part => !part.PastCap).ShouldBe(ProjectPartFinder.MostParts);
        found.Parts.Where(part => part.PastCap).Select(part => (part.Folder, part.Kind)).ShouldBe([("p26", "node"), ("p27", "node"), ("p28", "node"), ("p29", "node")]);
        found.Look.Over.ShouldBe(4);
        found.Commands.ShouldAllBe(command => string.CompareOrdinal(command.Folder, "p26") < 0);
    }

    [Fact]
    public async Task Five_hundred_and_twelve_files_are_read_and_a_part_that_is_not_read_whole_is_counted()
    {
        // Each part takes 64 files that say what they hold, so the ninth can't be read whole.
        List<(string, string)> files = [];
        foreach (int part in Enumerable.Range(1, 9))
        {
            files.AddRange(Enumerable.Range(0, 64).Select(number => ($"p{part}/a{number}.csproj", "<Project />")));
        }

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(Repository([.. files]), Token);

        (found.Parts.Count(part => !part.PastCap), found.Look.Over).ShouldBe((8, 1));
    }

    [Fact]
    public async Task A_list_that_was_cut_is_not_used_in_part_and_the_fingerprint_is_the_top_folders()
    {
        string repository = Repository(("go.mod", "module x"), ("a/package.json", Node), ("b/package.json", Node));
        GitTool tool = await _sandbox.ToolAsync();
        ProjectPartFinder cut = new(new StatxFileIdentityReader(), tool) { ListBytes = 20 };

        FoundParts found = await cut.FindAsync(repository, Token);

        found.Parts.Select(part => part.Folder).ShouldBe([""]);
        found.Look.State.ShouldBe(PartsLookState.Cut);
    }

    /// <summary>AC-20: what is in the thread's folder now, committed or not, by the walk and never by git.</summary>
    [Fact]
    public async Task A_look_at_a_check_finds_what_is_on_the_disk_now()
    {
        string repository = Repository(
            ("App.slnx", "<Solution><Project Path=\"src/App/App.csproj\" /><Project Path=\"src/App.Tests/App.Tests.csproj\" /></Solution>"), ("src/App/App.csproj", "<Project />"), ("src/App.Tests/App.Tests.csproj", "<Project />"),
            ("web/package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }"""), ("web/packages/a/package.json", Node), (".gitignore", "ignored/\n"));
        Write(repository, "tools/package.json", Node);
        Write(repository, "ignored/package.json", Node);
        Write(repository, "node_modules/x/package.json", Node);

        ProjectLook look = await (await DetectorAsync()).LookAsync(repository, ProjectCommandSet.Empty, Token);

        look.State.ShouldBe(PartsLookState.Whole);
        look.Parts.ShouldBe([new ProjectPart("", "dotnet"), new ProjectPart("ignored", "node"), new ProjectPart("tools", "node"), new ProjectPart("web", "node")]);
        look.Known.ShouldBe([new PartMember("src/App", ""), new PartMember("src/App.Tests", "")]);
        look.NotKnown.ShouldBe([new PartMember("web/packages/a", "web")]);
        look.Untested.ShouldBeEmpty();
    }

    /// <summary>Infosec M-1: what a look could only count, or couldn't see into, comes with it.</summary>
    [Fact]
    public async Task A_look_counts_what_is_too_far_down_and_what_it_could_not_list()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "Nothing is kept from root.");
        string repository = Repository(("web/package.json", Node), ("a/b/c/d/e/package.json", Node), ("shut/x/package.json", Node), ("closed/package.json", Node), ("closed/readable", "x"));
        string[] shut = [Path.Combine(repository, "shut"), Path.Combine(repository, "closed", "package.json")];
        Array.ForEach(shut, path => Permit(path, UnixFileMode.None));
        try
        {
            ProjectLook look = await (await DetectorAsync()).LookAsync(repository, ProjectCommandSet.Empty, Token);

            (look.State, look.TooDeep, look.Unread, look.NotText, look.Over).ShouldBe((PartsLookState.Whole, 1, 2, 0, 0));
            look.Parts.ShouldBe([new ProjectPart("web", "node")]);
        }
        finally
        {
            Array.ForEach(shut, path => Permit(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        }
    }

    [Fact]
    public async Task A_look_counts_the_folders_whose_names_are_not_text_and_not_the_files()
    {
        string repository = Repository(("web/package.json", Node));
        await ShellAsync("mkdir \"$(printf 'b\\377d')\" && echo x > \"$(printf 'f\\377le')\"");
        try
        {
            ProjectLook look = await (await DetectorAsync()).LookAsync(repository, ProjectCommandSet.Empty, Token);

            (look.NotText, look.Unread).ShouldBe((1, 0));
        }
        finally
        {
            // .NET can't name them, so it can't remove them.
            await ShellAsync("rmdir \"$(printf 'b\\377d')\" && rm \"$(printf 'f\\377le')\"");
        }

        async Task ShellAsync(string line)
        {
            using Process shell = Process.Start(new ProcessStartInfo("/bin/sh", ["-c", line]) { WorkingDirectory = repository })!;
            await shell.WaitForExitAsync(CancellationToken.None);
            shell.ExitCode.ShouldBe(0);
        }
    }

    [Fact]
    public async Task A_look_gives_every_folder_that_a_part_above_tests()
    {
        int many = ProjectPartFinder.MostMembersKept + 6;
        string solution = string.Concat(Enumerable.Range(0, many).Select(number => $"<Project Path=\"p{number}/P{number}.Tests.csproj\" />"));
        string repository = Repository([("App.slnx", $"<Solution>{solution}</Solution>"), .. Enumerable.Range(0, many).Select(number => ($"p{number}/P{number}.Tests.csproj", "<Project />"))]);

        (await (await DetectorAsync()).LookAsync(repository, ProjectCommandSet.Empty, Token)).Known.Count.ShouldBe(many);
    }

    [Fact]
    public async Task A_look_that_was_cut_gives_the_top_folder_only()
    {
        string repository = Repository(("package.json", Node), ("web/package.json", Node));
        ProjectPartFinder finder = new(new StatxFileIdentityReader(), await _sandbox.ToolAsync()) { EntriesWalked = 2 };

        ProjectLook look = await finder.LookAsync(repository, ProjectCommandSet.Empty, Token);

        (look.State, look.Parts.Count).ShouldBe((PartsLookState.Cut, 1));
    }

    [Fact]
    public async Task A_folder_of_two_kinds_says_whose_tests_its_check_leaves_out()
    {
        string repository = Repository(
            ("app/App.Tests.csproj", "<Project />"), ("app/package.json", Node), ("app/pytest.ini", ""),
            ("api/go.mod", "module x"), ("api/package.json", """{ "scripts": { "lint": "x" } }"""),
            ("all/Makefile", "check:\n\tx\n"), ("all/go.mod", "module x"), ("all/package.json", Node));

        ProjectLook look = await (await DetectorAsync()).LookAsync(repository, ProjectCommandSet.Empty, Token);

        UntestedKinds left = look.Untested.ShouldHaveSingleItem();
        (left.Folder, left.Kinds, left.IsKnown).ShouldBe(("app", "node+python", true));
    }

    // --- The code review's Major: judged by the line the thread kept at its start, not by the one Saffron would detect now

    private const string Solution = "<Solution><Project Path=\"src/A/A.csproj\" /><Project Path=\"src/A.Tests/A.Tests.csproj\" /></Solution>";
    private static readonly (string, string)[] DotnetSolution = [("App.slnx", Solution), ("src/A/A.csproj", "<Project />"), ("src/A.Tests/A.Tests.csproj", "<Project />")];

    [Fact]
    public async Task A_solution_added_to_a_node_project_is_not_covered_by_its_npm_check() =>
        (await CoverageAfterAsync([("package.json", Node), ("web/package.json", Node)], DotnetSolution)).ShouldBe(
        [
            "Covered: the top folder, web/.",
            "Not covered: src/A/ (.NET), src/A.Tests/ (.NET), not among this thread's projects.",
            "Not covered: the .NET tests in the top folder.",
        ]);

    [Fact]
    public async Task Node_tests_added_to_a_project_that_runs_pytest_are_not_covered() =>
        (await CoverageAfterAsync([("svc/pytest.ini", ""), ("web/package.json", Node)], [("svc/package.json", Node)])).ShouldBe(["Covered: svc/, web/.", "Not covered: the Node tests in svc/."]);

    [Fact]
    public async Task A_script_added_beside_the_tests_does_not_take_away_what_the_check_leaves_out() =>
        (await CoverageAfterAsync(
            [("svc/package.json", Node), ("svc/pytest.ini", ""), ("web/package.json", Node)], [("svc/package.json", """{ "scripts": { "test": "x", "lint": "y" } }""")]))
        .ShouldBe(["Covered: svc/, web/.", "Not covered: the Python tests in svc/."]);

    [Fact]
    public async Task A_solution_added_to_a_project_of_one_part_is_said() =>
        (await CoverageAfterAsync([("package.json", Node)], DotnetSolution)).ShouldBe(
            ["Covered: the top folder.", "Not covered: src/A/ (.NET), src/A.Tests/ (.NET), not among this thread's projects.", "Not covered: the .NET tests in the top folder."]);

    /// <summary>The line names the solution it builds: another one beside it takes nothing in and hides nothing.</summary>
    [Fact]
    public async Task A_member_is_covered_by_the_solution_that_the_kept_line_names() =>
        (await CoverageAfterAsync(
            [.. DotnetSolution, ("web/package.json", Node)],
            [("App.slnx", Solution.Replace("</Solution>", "<Project Path=\"src/B/B.csproj\" /></Solution>", StringComparison.Ordinal)), ("src/B/B.csproj", "<Project />"), ("Other.slnx", "<Solution><Project Path=\"src/C/C.csproj\" /></Solution>"), ("src/C/C.csproj", "<Project />")]))
        .ShouldBe(["Covered: the top folder, web/.", "Not covered: src/C/ (.NET), not among this thread's projects."]);

    /// <summary>With no solution in the line dotnet looks for what to build itself, and another file there changes what it finds.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Where_the_line_names_no_solution_and_would_be_another_now_its_members_are_not_known_to_be_covered(bool isAlone) =>
        (await CoverageAfterAsync([("App.Tests.csproj", "<Project />"), .. isAlone ? [] : new[] { ("web/package.json", Node) }], DotnetSolution)).ShouldBe(
            [isAlone ? "Covered: the top folder." : "Covered: the top folder, web/.", "Not known to be covered: src/A/, src/A.Tests/, members of the top folder's workspace."]);

    /// <summary>Another package manager would be named now; the tests are the same kind's.</summary>
    [Fact]
    public async Task A_lockfile_of_another_package_manager_leaves_no_tests_out() =>
        (await CoverageAfterAsync([("package.json", Node), ("web/package.json", Node)], [("pnpm-lock.yaml", "")])).ShouldBe(["Covered: the top folder, web/."]);

    /// <summary>What a Makefile's own target runs can't be told.</summary>
    [Fact]
    public async Task Beside_a_check_by_make_the_tests_of_a_kind_that_was_added_are_not_known_to_be_covered() =>
        (await CoverageAfterAsync([("Makefile", "test:\n\tx\n"), ("web/package.json", Node)], [("package.json", Node)])).ShouldBe(
            ["Covered: the top folder, web/.", "Not known to be covered: the Node tests in the top folder."]);

    /// <summary>A folder whose own check ran is no member of what was made above it, and one that has no check is run by nobody.</summary>
    [Fact]
    public async Task A_project_with_a_check_of_its_own_stays_one_whatever_is_added_above_it() =>
        (await CoverageAfterAsync(
            [("svc/package.json", """{ "scripts": { "lint": "x" } }"""), ("svc/x/pytest.ini", ""), ("svc/x/tests/test_a.py", "x")], [("svc/pytest.ini", ""), ("svc/y/tests/test_b.py", "x")]))
        .ShouldBe(["Covered: svc/x/.", "Not covered: svc/ (Node), which has no check.", "Not covered: svc/y/ (Python), not among this thread's projects."]);

    /// <summary>Code review of 83f4f37f: neither does what names a project from above make it a member. Each way in: named by all its files, by one of two, and with nothing but tests.</summary>
    [Theory]
    [InlineData("web/package.json", null, "package.json", "Node")]
    [InlineData("web/package.json", "web/Makefile", "package.json", "Node")]
    [InlineData("web/web.Tests.csproj", null, "App.slnx", ".NET")]
    [InlineData("web/tests/test_a.py", null, "pytest.ini", "Python")]
    public async Task A_project_with_a_check_of_its_own_is_no_member_of_what_names_it_from_above(string marker, string? other, string added, string kind)
    {
        string text = added switch
        {
            "package.json" => """{ "scripts": { "test": "x" }, "workspaces": ["web"] }""",
            "App.slnx" => "<Solution><Project Path=\"web/web.Tests.csproj\" /></Solution>",
            _ => string.Empty,
        };

        (await CoverageAfterAsync([(marker, marker.EndsWith("json", StringComparison.Ordinal) ? Node : "<Project />"), .. other is null ? [] : new[] { (other, "all:\n\tx\n") }], [(added, text)]))
            .ShouldBe(["Covered: web/.", $"Not covered: the top folder ({kind}), not among this thread's projects."]);
    }

    /// <summary>Code review of 83f4f37f: Saffron knows which folders go with a project whose check is the user's or an agent's, and can't tell whether that line covers them.</summary>
    [Theory]
    [InlineData(ProjectCommandSource.User)]
    [InlineData(ProjectCommandSource.Agent)]
    public async Task The_members_of_a_project_with_a_check_that_isnt_Saffrons_are_named(ProjectCommandSource source) =>
        (await CoverageAfterAsync(
            [("web/package.json", """{ "scripts": { "test": "npm test --workspaces" }, "workspaces": ["lib"] }"""), ("web/lib/package.json", Node), ("api/go.mod", "module x")], [], source))
        .ShouldBe(["Covered: api/, web/.", "Not known to be covered: web/lib/, a member of web's workspace."]);

    /// <summary>Code review of 83f4f37f: pytest from further up still goes there, whatever was put between.</summary>
    [Fact]
    public async Task Tests_below_a_pytest_that_ran_are_not_known_to_be_covered_with_another_pytest_ini_put_between() =>
        (await CoverageAfterAsync([("pytest.ini", ""), ("a/b/tests/test_a.py", "x"), ("web/package.json", Node)], [("a/pytest.ini", "")])).ShouldBe(
            ["Covered: the top folder, web/.", "Not covered: a/ (Python), not among this thread's projects.", "Not known to be covered: a/b/, below a folder that runs pytest."]);

    /// <summary>Folders made to fill the cap can't push the thread's own out of the look.</summary>
    [Fact]
    public async Task A_threads_own_projects_are_looked_at_past_the_cap() =>
        (await CoverageAfterAsync(
            [("web/package.json", Node), ("zoo/package.json", Node)],
            [.. Enumerable.Range(0, ProjectPartFinder.MostParts + 2).Select(number => ($"a{number:00}/package.json", Node)), ("zoo/pytest.ini", "")]))
        .ShouldContain("Not covered: the Python tests in zoo/.");

    /// <summary>What a check says once <paramref name="added"/> is on the disk, of the lines detected before that, each of which passed.</summary>
    private async Task<string[]> CoverageAfterAsync((string Path, string Text)[] start, (string Path, string Text)[] added, ProjectCommandSource ofWeb = ProjectCommandSource.Detected)
    {
        string repository = Repository(start);
        ProjectCommandDetector detector = await DetectorAsync();
        ProjectCommandDetection detected = await detector.DetectAsync(repository, Token);
        ProjectCommandSet kept = new(
            [.. detected.Commands.Select(command => new ProjectCommand(command.Name, command.Line, command.Folder == "web" ? ofWeb : ProjectCommandSource.Detected, Accepted: true) { Folder = command.Folder })],
            repositoryFile: null, new ThreadProjectParts(detected.Parts, detected.Look));
        foreach ((string path, string text) in added)
        {
            Write(repository, path, text);
        }

        ProjectLook look = await detector.LookAsync(repository, kept, Token);
        return [.. CheckCoverage.Of(kept, [.. kept.Checks.Select(check => new CheckPart(check.Folder, "", CheckPartEnd.Exited, 0))], look)?.Sentences ?? []];
    }

    /// <summary>AC-16: a part is usable while its folder is a real one and has the files its detected line is from.</summary>
    [Fact]
    public async Task A_part_is_there_while_its_folder_and_the_files_that_gave_its_line_are()
    {
        string repository = Repository(("web/package.json", Node), ("api/go.mod", "module x"), ("py/pytest.ini", ""));
        IProjectCommandDetector detector = await DetectorAsync();
        ProjectCommand web = Check("web", NodeCheck);
        ProjectCommand python = Check("py", "python -m pytest");

        (await detector.IsThereAsync(repository, web, Token)).ShouldBeTrue();
        (await detector.IsThereAsync(repository, python, Token)).ShouldBeTrue();
        (await detector.IsThereAsync(repository, Check("api", "go build ./... && go vet ./... && go test ./..."), Token)).ShouldBeTrue();
        (await detector.IsThereAsync(repository, Check("gone", NodeCheck), Token)).ShouldBeFalse();
        (await detector.IsThereAsync(repository, Check("api", NodeCheck), Token)).ShouldBeFalse("another kind's files are there");

        File.Delete(Path.Combine(repository, "web/package.json"));
        (await detector.IsThereAsync(repository, web, Token)).ShouldBeFalse();
        (await detector.IsThereAsync(repository, web with { Source = ProjectCommandSource.User }, Token)).ShouldBeTrue("the user's line is from no file");

        Directory.Delete(Path.Combine(repository, "py"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(repository, "py"), Path.Combine(repository, "api"));
        (await detector.IsThereAsync(repository, python with { Source = ProjectCommandSource.User }, Token)).ShouldBeFalse("a link stands in for it");
        (await detector.IsThereAsync(repository, Check("", "npm test") with { Source = ProjectCommandSource.User }, Token)).ShouldBeTrue();
        (await detector.IsThereAsync(repository, Check("", "npm test"), Token)).ShouldBeFalse();
    }

    private static ProjectCommand Check(string folder, string line) => new("check", line, ProjectCommandSource.Detected, true) { Folder = folder };

    [Fact]
    public async Task With_no_git_the_files_on_the_disk_are_walked()
    {
        string folder = _sandbox.Combine("plain");
        Write(folder, "web/package.json", Node);
        Write(folder, "node_modules/x/package.json", Node);
        Write(folder, "examples/x/package.json", Node);
        string elsewhere = _sandbox.Combine("elsewhere");
        Write(elsewhere, "package.json", Node);
        Directory.CreateSymbolicLink(Path.Combine(folder, "linked"), elsewhere);

        ProjectCommandDetection found = await (await DetectorAsync()).DetectAsync(folder, Token);

        found.Parts.Select(part => part.Folder).ShouldBe(["web"]);
        found.Look.State.ShouldBe(PartsLookState.Whole);
    }

    [Fact]
    public async Task A_walk_over_its_cap_is_not_used_in_part()
    {
        string folder = _sandbox.Combine("plain");
        Write(folder, "a/package.json", Node);
        Write(folder, "b/package.json", Node);
        ProjectPartFinder finder = new(new StatxFileIdentityReader(), await _sandbox.ToolAsync()) { EntriesWalked = 3 };

        FoundParts found = await finder.FindAsync(folder, Token);

        (found.Parts.Count, found.Look.State).ShouldBe((0, PartsLookState.Cut));
    }

    [Fact]
    public async Task The_fingerprint_of_a_project_of_one_part_is_the_one_it_always_had()
    {
        string repository = Repository(("package.json", Node), ("examples/x/package.json", Node));
        ProjectCommandDetector detector = await DetectorAsync();

        ProjectFingerprint found = await detector.FingerprintAsync(repository, Token);

        found.Value.ShouldBe(CommandDetection.Fingerprint(await new MarkerFileReader(new StatxFileIdentityReader()).ReadAsync(repository, Token)));
        found.Look.Skipped.ShouldBe(1);
    }

    [Fact]
    public async Task The_commands_with_a_fingerprint_are_of_the_same_look()
    {
        string repository = Repository(("package.json", Node), ("web/package.json", Node));
        ProjectFingerprint found = await (await DetectorAsync()).FingerprintAsync(repository, Token);
        Directory.Delete(Path.Combine(repository, "web"), recursive: true);

        ProjectCommandDetection detection = await found.DetectAsync(Token);

        (detection.Fingerprint, detection.Parts.Count).ShouldBe((found.Value, 2));
    }

    [Fact]
    public async Task The_fingerprint_changes_when_a_part_is_added_changed_or_removed()
    {
        string repository = Repository(("package.json", Node));
        ProjectCommandDetector detector = await DetectorAsync();
        List<string> seen = [(await detector.FingerprintAsync(repository, Token)).Value];
        Write(repository, "web/package.json", Node);
        _sandbox.Commit(repository, "added");
        seen.Add((await detector.FingerprintAsync(repository, Token)).Value);
        Write(repository, "web/package.json", """{ "scripts": { "build": "x" } }""");
        seen.Add((await detector.FingerprintAsync(repository, Token)).Value);
        (await detector.DetectAsync(repository, Token)).Fingerprint.ShouldBe(seen[^1]);
        Directory.Delete(Path.Combine(repository, "web"), recursive: true);

        (await detector.FingerprintAsync(repository, Token)).Value.ShouldBe(seen[0]);
        seen.Distinct().Count().ShouldBe(3);
    }

    /// <summary>AC-5: measured, and said in the brief. Not held to a time: a shared machine is not a clock.</summary>
    [Fact]
    public async Task Parts_are_found_among_fifty_thousand_files()
    {
        string repository = _sandbox.Repository();
        string blob = _sandbox.Git(repository, "rev-parse", "HEAD:README.md").Trim();
        string node = _sandbox.Combine("package.json");
        File.WriteAllText(node, Node);
        string package = _sandbox.Git(repository, "hash-object", "-w", node).Trim();
        string list = _sandbox.Combine("import");
        using (StreamWriter into = new(list))
        {
            for (int number = 0; number < 50_000; number++)
            {
                into.Write($"100644 {blob} 0\tsrc/d{number / 100}/s{number % 10}/file{number}.cs\n");
            }

            foreach (int number in Enumerable.Range(10, 12))
            {
                into.Write($"100644 {package} 0\tapp{number}/package.json\n");
                Write(repository, $"app{number}/package.json", Node);
            }
        }

        // So many trees start git's own housekeeping in the background, which would still be at work as the folder is removed.
        Shell("git -C \"$0\" update-index --add --index-info < \"$1\" && git -C \"$0\" -c gc.auto=0 -c maintenance.auto=false -c user.name=x -c user.email=x@example.invalid commit -q -m many", repository, list);
        ProjectCommandDetector detector = await DetectorAsync();
        await detector.DetectAsync(repository, Token);

        Stopwatch watch = Stopwatch.StartNew();
        ProjectCommandDetection found = await detector.DetectAsync(repository, Token);
        watch.Stop();

        found.Parts.Count.ShouldBe(12);
        TestContext.Current.TestOutputHelper?.WriteLine($"Parts among 50,000 files: {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>The real reader, with something done to the disk just before each open.</summary>
    private sealed class SwappingReader(IFileIdentityReader real, Action<string> before) : IFileIdentityReader
    {
        public bool IsSupported => real.IsSupported;

        public uint CurrentUserId => real.CurrentUserId;

        public FileIdentity? Read(string path) => real.Read(path);

        public FileLookup Lookup(string path) => real.Lookup(path);

        public bool IsPrivateGroup(uint groupId) => real.IsPrivateGroup(groupId);

        public FileOpening OpenRegularFile(string root, string relative)
        {
            before(Path.GetFileName(root) + "/" + relative);
            return real.OpenRegularFile(root, relative);
        }

        public FileOpening OpenWithoutLinks(string root, string relative)
        {
            before(relative);
            return real.OpenWithoutLinks(root, relative);
        }
    }

    private async Task<ProjectCommandDetector> DetectorAsync() => new(new StatxFileIdentityReader(), await _sandbox.ToolAsync());

    private string Repository(params (string Path, string Text)[] files)
    {
        string repository = _sandbox.Repository();
        foreach ((string path, string text) in files)
        {
            Write(repository, path, text);
        }

        _sandbox.Commit(repository, "files");
        return repository;
    }

    private static void Write(string root, string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private void Shell(string script, params string[] arguments)
    {
        ProcessStartInfo start = new("/bin/sh") { UseShellExecute = false };
        foreach (string argument in (string[])["-c", script, .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["HOME"] = _sandbox.Home;
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
    }
}
