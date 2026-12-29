using Saffron.Core.Projects;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Projects;

/// <summary>Feature 0051, AC-1 to AC-3: which folders may be parts, by their files' names alone.</summary>
public sealed class PartCandidatesTests
{
    [Fact]
    public void Folders_with_project_files_are_taken_in_the_order_of_their_paths()
    {
        PartCandidates found = Of("b/package.json", "a/x/go.mod", "a/App.csproj", "a-b/Cargo.toml", "a/README.md", "package.json", "a/package-lock.json", "c/global.json");

        found.Folders.Select(folder => folder.Folder).ShouldBe(["a", "a-b", "a/x", "b"]);
        found.Folders[0].Markers.ShouldBe(["App.csproj"]);
    }

    [Theory]
    [InlineData("node_modules/x/package.json", 0)]
    [InlineData("a/node_modules/x/package.json", 0)]
    [InlineData(".hidden/package.json", 0)]
    [InlineData("a/.cache/x/package.json", 0)]
    [InlineData("bin/package.json", 0)]
    [InlineData("obj/package.json", 0)]
    [InlineData("dist/package.json", 0)]
    [InlineData("venv/package.json", 0)]
    [InlineData("examples/node_modules/package.json", 0)]
    [InlineData("build/package.json", 1)]
    [InlineData("out/package.json", 1)]
    [InlineData("target/package.json", 1)]
    [InlineData("a/vendor/x/package.json", 1)]
    [InlineData("third-party/package.json", 1)]
    [InlineData("third_party/package.json", 1)]
    [InlineData("fixtures/package.json", 1)]
    [InlineData("testdata/package.json", 1)]
    [InlineData("examples/a/package.json", 1)]
    public void Skipped_folders_hold_no_part_and_those_that_may_be_somebodys_projects_are_counted(string path, int counted)
    {
        PartCandidates found = Of(path);

        (found.Folders.Count, found.Skipped).ShouldBe((0, counted));
    }

    [Fact]
    public void A_folder_more_than_four_deep_is_counted_and_not_taken()
    {
        PartCandidates found = Of("a/b/c/d/package.json", "a/b/c/d/e/package.json", "a/b/c/d/e/Cargo.toml", "a/b/c/d/e/f/package.json");

        (found.Folders.ShouldHaveSingleItem().Folder, found.TooDeep.Count).ShouldBe(("a/b/c/d", 2));
    }

    [Fact]
    public void A_tests_folder_with_python_tests_makes_the_folder_above_it_one()
    {
        PartCandidates found = Of("svc/tests/test_a.py", "tests/test_b.py", "svc/other/test_c.py", "svc/tests/helper.py");

        PartCandidate only = found.Folders.ShouldHaveSingleItem();
        (only.Folder, only.HasPythonTests, only.Markers.Count).ShouldBe(("svc", true, 0));
    }

    private static PartCandidates Of(params string[] paths) => PartCandidates.Of(paths, TestContext.Current.CancellationToken);
}
