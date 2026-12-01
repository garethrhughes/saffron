using System.Text;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0005, section 3.4, step 6, on real files: what Saffron's own look at a path decides before git is given it.
/// The paths here are ones git itself would never list (a <c>.git</c> entry, a way out of the work tree), so only a
/// direct test can show they are refused.
/// </summary>
public sealed class PathVettingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-vetting-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Tree()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Paths are looked at through statx.");
        string tree = Path.Combine(_root, "tree");
        Directory.CreateDirectory(Path.Combine(tree, "src", ".git"));
        Directory.CreateDirectory(Path.Combine(tree, "real"));
        File.WriteAllText(Path.Combine(tree, "file.txt"), "12345");
        File.WriteAllText(Path.Combine(tree, "src", "a.txt"), "1");
        File.WriteAllText(Path.Combine(tree, "src", ".git", "config"), "x");
        File.WriteAllText(Path.Combine(tree, "real", "inner.txt"), "123");
        File.WriteAllText(Path.Combine(_root, "outside.txt"), "outside");
        File.CreateSymbolicLink(Path.Combine(tree, "link-to-file"), Path.Combine(_root, "outside.txt"));
        File.CreateSymbolicLink(Path.Combine(tree, "link-to-folder"), "real");
        return tree;
    }

    private static VettedPaths Vet(string tree, IEnumerable<string> tracked, IEnumerable<string> untracked, long mostFileBytes = 1000)
    {
        PathVetting vetting = new(new StatxFileIdentityReader(), tree, mostFileBytes);
        foreach (string path in tracked)
        {
            vetting.Tracked(Encoding.Latin1.GetBytes(path));
        }

        foreach (string path in untracked)
        {
            vetting.Untracked(Encoding.Latin1.GetBytes(path));
        }

        return vetting.Result;
    }

    [Fact]
    public void A_path_that_could_leave_the_work_tree_or_enter_a_git_folder_is_never_given_to_git()
    {
        string tree = Tree();
        string[] refused = ["../outside.txt", "src/../../outside.txt", Path.Combine(_root, "outside.txt"), "src/.git/config", ".git", "src/.GIT/config", "src//a.txt", "./file.txt", "src/", string.Empty];

        VettedPaths tracked = Vet(tree, refused, []);
        VettedPaths untracked = Vet(tree, [], refused.Where(path => !path.EndsWith('/')));

        tracked.ShouldBe(new VettedPaths([], [], TooLarge: 0, Nested: 0, Other: refused.Length, AddBytes: 0), Same);
        untracked.ShouldBe(new VettedPaths([], [], TooLarge: 0, Nested: 0, Other: refused.Length - 1, AddBytes: 0), Same);
    }

    [Theory]
    [InlineData("GIT~1/a", true)]
    [InlineData("git~1", true)]
    [InlineData(".git./a", true)]
    [InlineData(".git /a", true)]
    [InlineData(".GIT. ./a", true)]
    [InlineData("sub/.git.../a", true)]
    [InlineData(".git:stream", true)]
    [InlineData("x\\.git", true)]
    [InlineData("x\\.git\\y", true)]
    [InlineData("sub\\git~1", true)]
    [InlineData("sub/deep\\GiT~1 .", true)]
    [InlineData("git~2", false)]
    [InlineData(".gitx", false)]
    [InlineData("x\\y", false)]
    [InlineData(".gitmodules ", false)]
    [InlineData("a.git", false)]
    [InlineData("git~10", false)]
    [InlineData(".git.x/a", false)]
    [InlineData("x\\.gitignore", false)]
    public void A_name_git_reads_as_a_git_folder_on_another_file_system_is_never_given_to_git(string name, bool refused)
    {
        // Infosec F-1: git's own rule (verify_path under core.protectNTFS; V2d-17 ran each of these against git 2.53.0).
        // The file is really there, so only the name decides.
        string tree = Tree();
        string file = Path.Combine(tree, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "1");

        VettedPaths untracked = Vet(tree, [], [name]);
        VettedPaths tracked = Vet(tree, [name], []);

        untracked.ShouldBe(refused ? new VettedPaths([], [], 0, 0, Other: 1, AddBytes: 0) : new VettedPaths([name], [], 0, 0, 0, AddBytes: 1), Same);
        tracked.ShouldBe(untracked, Same);
    }

    [Fact]
    public void Each_kind_of_path_goes_to_the_list_the_design_gives_it()
    {
        string tree = Tree();

        VettedPaths tracked = Vet(tree, ["file.txt", "src/a.txt", "link-to-file", "link-to-folder", "link-to-folder/inner.txt", "real", "missing.txt", "missing/deeper.txt", "file.txt/under-a-file"], []);
        VettedPaths untracked = Vet(tree, [], ["file.txt", "link-to-file", "link-to-folder/inner.txt", "real", "nested/", "missing.txt", "bad\xFFname", "file.txt"]);

        // A link is added as a link; what is behind one, a folder, and what is not there are removed (Z2d-1).
        tracked.ShouldBe(
            new VettedPaths(["file.txt", "src/a.txt", "link-to-file", "link-to-folder"], ["link-to-folder/inner.txt", "real", "missing.txt", "missing/deeper.txt", "file.txt/under-a-file"], 0, 0, 0, AddBytes: 6),
            Same);

        // Untracked: a folder and a path ending in a slash are nested; a path behind a link or gone is left alone; a name
        // that is not UTF-8 is counted; a path listed twice is taken once.
        untracked.ShouldBe(new VettedPaths(["file.txt", "link-to-file"], [], TooLarge: 0, Nested: 2, Other: 1, AddBytes: 5), Same);
    }

    [Fact]
    public void A_file_on_the_size_bound_is_added_and_one_over_it_is_counted()
    {
        string tree = Tree();

        Vet(tree, ["file.txt"], ["real/inner.txt"], mostFileBytes: 5).ShouldBe(new VettedPaths(["file.txt", "real/inner.txt"], [], 0, 0, 0, AddBytes: 8), Same);
        Vet(tree, ["file.txt"], ["real/inner.txt"], mostFileBytes: 4).ShouldBe(new VettedPaths(["real/inner.txt"], [], TooLarge: 1, 0, 0, AddBytes: 3), Same);
        Vet(tree, ["real/inner.txt"], ["file.txt"], mostFileBytes: 2).ShouldBe(new VettedPaths([], [], TooLarge: 2, 0, 0, AddBytes: 0), Same);
    }

    private static readonly IEqualityComparer<VettedPaths> Same = EqualityComparer<VettedPaths>.Create((left, right) =>
        left!.Add.SequenceEqual(right!.Add) && left.Remove.SequenceEqual(right.Remove)
        && (left.TooLarge, left.Nested, left.Other, left.AddBytes) == (right.TooLarge, right.Nested, right.Other, right.AddBytes));
}
