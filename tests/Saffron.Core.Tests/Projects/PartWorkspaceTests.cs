using System.Text;
using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>
/// Feature 0051, AC-4 and AC-33 test 4: a folder is left to the part above it only when that part has a check and names it, and it reads as
/// tested by that check only when Saffron can tell.
/// </summary>
public sealed class PartWorkspaceTests
{
    private const string Testing = """{ "scripts": { "test": "x" }, "workspaces": ["packages/*", "!packages/old", "tools/**/lib"] }""";

    [Theory]
    [InlineData("packages/api", "NotKnown")]
    [InlineData("packages/old", "None")]
    [InlineData("packages/api/deep", "None")]
    [InlineData("tools/lib", "NotKnown")]
    [InlineData("tools/a/b/lib", "NotKnown")]
    [InlineData("other", "None")]
    public void A_node_member_is_left_to_the_workspace_and_is_not_known_to_be_covered(string folder, string expected) =>
        Workspace([("package.json", Testing)]).Names(new PartCandidate(folder, ["package.json"], false)).ToString().ShouldBe(expected);

    [Theory]
    [InlineData("""{ "scripts": { "test": "x" }, "workspaces": [] }""")]
    [InlineData("""{ "scripts": { "test": "x" } }""")]
    [InlineData("""{ "workspaces": ["packages/*"] }""")]
    [InlineData("""{ "scripts": { "test": "x" }, "workspaces": "packages/*" }""")]
    [InlineData("""{ "scripts": { "test": "x" }, "workspaces": ["{packages,apps}/*"] }""")]
    [InlineData("""{ "scripts": { "test": "x" }, "workspaces": ["../packages/*", "/packages/*"] }""")]
    [InlineData("not json")]
    public void A_folder_no_workspace_names_or_no_check_would_reach_is_a_part_of_its_own(string packageJson) =>
        Workspace([("package.json", packageJson)]).Names(new PartCandidate("packages/api", ["package.json"], false)).ShouldBe(Naming.None);

    [Fact]
    public void A_workspace_object_names_its_packages() =>
        Workspace([("package.json", """{ "scripts": { "test": "x" }, "workspaces": { "packages": ["packages/*"] } }""")])
            .Names(new PartCandidate("packages/api", ["package.json"], false)).ShouldBe(Naming.NotKnown);

    [Theory]
    [InlineData("packages:\n  - 'packages/*' # ours\n  - \"apps/web\"\n", true)]
    [InlineData("packages: ['apps/web', \"packages/*\"]\n", true)]
    [InlineData("catalog:\n  - packages/*\n", false)]
    [InlineData("packages:\nother:\n  - packages/*\n", false)]
    public void Pnpms_own_file_is_read_for_its_packages(string yaml, bool named) =>
        Workspace([("package.json", """{ "scripts": { "test": "x" }, "workspaces": ["packages/*"] }""")], new WorkspaceFiles(yaml, null, null))
            .Names(new PartCandidate("packages/api", ["package.json"], false)).ShouldBe(named ? Naming.NotKnown : Naming.None);

    [Fact]
    public void A_project_in_the_chosen_solution_is_tested_by_it_and_one_that_is_not_in_it_is_a_part()
    {
        PartWorkspace workspace = Workspace([("App.slnx", """
            <Solution>
              <Project Path="src/App/App.csproj" />
              <Project Path="tests\App.Tests\App.Tests.csproj" />
              <!-- <Project Path="src/Old/Old.csproj" /> -->
            </Solution>
            """)]);

        workspace.Names(new PartCandidate("src/App", ["App.csproj"], false)).ShouldBe(Naming.Known);
        workspace.Names(new PartCandidate("tests/App.Tests", ["App.Tests.csproj"], false)).ShouldBe(Naming.Known);
        workspace.Names(new PartCandidate("src/Old", ["Old.csproj"], false)).ShouldBe(Naming.None);
        workspace.Names(new PartCandidate("src/Other", ["Other.csproj"], false)).ShouldBe(Naming.None);
        workspace.Names(new PartCandidate("src/App", ["App.csproj", "Extra.csproj"], false)).ShouldBe(Naming.None);
        workspace.Names(new PartCandidate("src/App", ["App.csproj", "Makefile"], false)).ShouldBe(Naming.None);
        workspace.Names(new PartCandidate("src/App", ["A.csproj", "App.csproj"], false)).ShouldBe(Naming.None, "the least any marker is named, whichever comes first");
    }

    [Fact]
    public void A_solutions_project_that_no_configuration_builds_is_not_known_to_be_covered()
    {
        PartWorkspace workspace = Workspace([("App.sln", """
            Project("{X}") = "App.Tests", "App.Tests\App.Tests.csproj", "{1111}"
            Project("{X}") = "Off", "Off\Off.csproj", "{2222}"
            	{1111}.Debug|Any CPU.Build.0 = Debug|Any CPU
            	{2222}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
            """)]);

        workspace.Names(new PartCandidate("App.Tests", ["App.Tests.csproj"], false)).ShouldBe(Naming.Known);
        workspace.Names(new PartCandidate("Off", ["Off.csproj"], false)).ShouldBe(Naming.NotKnown);
    }

    [Fact]
    public void A_solutions_project_that_only_another_configuration_builds_is_not_known_to_be_covered()
    {
        // The check builds and tests Debug, as dotnet does when it isn't told.
        PartWorkspace workspace = Workspace([("App.sln", """
            Project("{X}") = "App.Tests", "App.Tests\App.Tests.csproj", "{1111}"
            Project("{X}") = "Late", "Late\Late.csproj", "{2222}"
            Project("{X}") = "Named", "Named\Named.csproj", "{3333}"
            	{1111}.Debug|Any CPU.Build.0 = Debug|Any CPU
            	{2222}.Debug|Any CPU.ActiveCfg = Debug|Any CPU
            	{2222}.Release|Any CPU.Build.0 = Release|Any CPU
            	{3333}.DebugLinux|Any CPU.Build.0 = Debug|Any CPU
            """)]);

        ((string, string)[] projects, Naming[] named) = ([("App.Tests", "App.Tests.csproj"), ("Late", "Late.csproj"), ("Named", "Named.csproj")], [Naming.Known, Naming.NotKnown, Naming.NotKnown]);
        projects.Select(project => workspace.Names(new PartCandidate(project.Item1, [project.Item2], false))).ShouldBe(named);
    }

    [Fact]
    public void With_two_solutions_and_none_chosen_their_projects_are_parts()
    {
        const string Solution = "<Solution><Project Path=\"src/App.Tests/App.Tests.csproj\" /></Solution>";

        Workspace([("A.slnx", Solution), ("B.slnx", Solution)]).Names(new PartCandidate("src/App.Tests", ["App.Tests.csproj"], false)).ShouldBe(Naming.None);
    }

    [Theory]
    [InlineData("[workspace]\nmembers = [\"crates/*\"]\n", "Known")]
    [InlineData("[workspace]\nmembers = [ # all\n  \"crates/a\",\n  'crates/b',\n]\nexclude = [\"crates/b\"]\n", "Known")]
    [InlineData("[package]\nname = \"x\"\n[workspace]\nmembers = [\"crates/*\"]\n", "NotKnown")]
    [InlineData("[workspace]\nmembers = [\"crates/*\"]\ndefault-members = [\"crates/z\"]\n", "NotKnown")]
    [InlineData("[workspace]\nmembers = [\"crates/*\"]\nexclude = [\"crates/a\"]\n", "None")]
    [InlineData("[package]\nname = \"x\"\n", "None")]
    [InlineData("[other]\nmembers = [\"crates/*\"]\n", "None")]
    public void A_cargo_member_is_tested_by_a_virtual_workspace_only(string manifest, string expected) =>
        Workspace([("Cargo.toml", null)], new WorkspaceFiles(null, manifest, null)).Names(new PartCandidate("crates/a", ["Cargo.toml"], false)).ToString().ShouldBe(expected);

    [Fact]
    public void A_go_works_module_is_not_known_to_be_covered_and_without_a_go_mod_it_is_a_part()
    {
        WorkspaceFiles files = new(null, null, "go 1.22\nuse ./one // first\nuse (\n\t.\n\t./two\n\t../out\n)\n");
        PartWorkspace workspace = Workspace([("go.mod", null)], files);

        foreach (string folder in (string[])["one", "two"])
        {
            workspace.Names(new PartCandidate(folder, ["go.mod"], false)).ShouldBe(Naming.NotKnown);
        }

        workspace.Names(new PartCandidate("three", ["go.mod"], false)).ShouldBe(Naming.None);
        Workspace([("README", null)], files).Names(new PartCandidate("one", ["go.mod"], false)).ShouldBe(Naming.None);
    }

    [Fact]
    public void A_toolchain_the_check_above_does_not_run_leaves_the_folder_a_part()
    {
        // The Node test wins the stage, so the check runs no cargo.
        PartWorkspace workspace = Workspace(
            [("package.json", """{ "scripts": { "test": "x", "build": "x" } }"""), ("Cargo.toml", null)], new WorkspaceFiles(null, "[workspace]\nmembers = [\"crates/*\"]\n", null));

        workspace.Names(new PartCandidate("crates/a", ["Cargo.toml"], false)).ShouldBe(Naming.None);
    }

    [Fact]
    public void A_toolchain_the_check_above_only_builds_with_is_not_known_to_cover_the_folder()
    {
        PartWorkspace workspace = Workspace([("package.json", """{ "scripts": { "test": "x" } }"""), ("Cargo.toml", null)], new WorkspaceFiles(null, "[workspace]\nmembers = [\"crates/*\"]\n", null));

        workspace.Names(new PartCandidate("crates/a", ["Cargo.toml"], false)).ShouldBe(Naming.NotKnown);
    }

    [Fact]
    public void A_makefiles_own_check_may_run_anything_so_nothing_below_is_known_to_be_covered()
    {
        PartWorkspace workspace = Workspace([("Makefile", "check:\n\tx\n"), ("Cargo.toml", null)], new WorkspaceFiles(null, "[workspace]\nmembers = [\"crates/*\"]\n", null));

        workspace.Names(new PartCandidate("crates/a", ["Cargo.toml"], false)).ShouldBe(Naming.NotKnown);
    }

    [Fact]
    public void A_workspace_with_too_many_patterns_names_nothing()
    {
        string patterns = string.Join(',', Enumerable.Repeat("\"packages/*\"", PartWorkspace.MostPatterns + 1));

        Workspace([("package.json", "{ \"scripts\": { \"test\": \"x\" }, \"workspaces\": [" + patterns + "] }")])
            .Names(new PartCandidate("packages/api", ["package.json"], false)).ShouldBe(Naming.None);
    }

    /// <summary>Text that is JSON, and that no .NET string can hold: half of a surrogate pair.</summary>
    [Theory]
    [InlineData("""{ "scripts": { "test": "x" }, "workspaces": ["packages/*", "\ud800"] }""")]
    [InlineData("""{ "scripts": { "test": "x" }, "\ud800": 1, "workspaces": ["\udc00"] }""")]
    public void A_text_that_cannot_be_read_names_nothing_and_throws_nothing(string package) =>
        Workspace([("package.json", package)]).Names(new PartCandidate("packages/api", ["package.json"], false)).ShouldBe(Naming.None);

    [Fact]
    public void A_folder_below_a_part_that_is_not_the_top_one_is_named_from_there()
    {
        MarkerFiles markers = Files([("package.json", Testing)]);
        PartWorkspace workspace = new("web", markers, CommandDetection.Detect(markers), new WorkspaceFiles(null, null, null));

        workspace.Names(new PartCandidate("web/packages/api", ["package.json"], false)).ShouldBe(Naming.NotKnown);
    }

    private static PartWorkspace Workspace((string Path, string? Text)[] files, WorkspaceFiles? workspace = null)
    {
        MarkerFiles markers = Files(files);
        return new PartWorkspace(string.Empty, markers, CommandDetection.Detect(markers), workspace ?? new WorkspaceFiles(null, null, null));
    }

    private static MarkerFiles Files((string Path, string? Text)[] files) =>
        new(files.Select(file => new MarkerFile(file.Path, file.Text?.Length ?? 0, file.Text is null ? null : Encoding.UTF8.GetBytes(file.Text))), hasPythonTests: false);
}
