using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// X2c-I4 (feature 0004, section 5.1, Z-4; X2c-B8): in the 2c integrated run, <c>Glob **/*</c> in a worktree listed the
/// worktree's own <c>.git</c> link file and the listing check ended the turn. A Glob listing names only, so that one line is
/// not a breach; everything under a git folder, a Grep listing, and any other kind of folder stay breaches. On real folders.
/// </summary>
public sealed class WorktreeLinkListingTests : IDisposable
{
    private const string RecordedGlob = ".git\n.claude/settings.json\nCLAUDE.md\nREADME.md\nsrc/Alpha.cs\npackage.json";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-link-listing-").FullName;
    private readonly string _worktree;
    private readonly string _common;
    private readonly string _admin;

    public WorktreeLinkListingTests()
    {
        _common = Path.Combine(_root, "repo", ".git");
        _admin = Path.Combine(_common, "worktrees", "t1");
        _worktree = Path.Combine(_root, "data", "worktrees", "p1", "t1");
        Directory.CreateDirectory(_admin);
        Directory.CreateDirectory(Path.Combine(_worktree, "src"));
        File.WriteAllText(Path.Combine(_worktree, ".git"), "gitdir: " + _admin + "\n");
        File.WriteAllText(Path.Combine(_worktree, "src", "Alpha.cs"), "x\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FolderPolicy InWorktree => new(_worktree, FolderKind.Worktree, [_admin, _common]);

    [Theory]
    [InlineData(RecordedGlob)]
    [InlineData("./.git\nsrc/Alpha.cs")]
    public void A_glob_listing_that_names_the_worktrees_own_git_file_is_allowed(string listing)
    {
        FolderToolPolicy.ListingVerdict(listing, InWorktree, "Glob").ShouldBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void The_same_line_by_its_absolute_path_is_allowed()
    {
        FolderToolPolicy.ListingVerdict(Path.Combine(_worktree, ".git"), InWorktree, "Glob").ShouldBe(ToolVerdict.Allowed);
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData(".git\n.git/HEAD")]
    [InlineData("src/.git")]
    [InlineData(".git:1")]
    public void Anything_more_than_the_link_files_name_is_still_repository(string listing)
    {
        FolderToolPolicy.ListingVerdict(listing, InWorktree, "Glob").ShouldBe(ToolVerdict.Repository);
    }

    [Fact]
    public void A_grep_listing_that_names_the_link_file_is_still_repository()
    {
        // Grep matched inside it: that says something of its content.
        FolderToolPolicy.ListingVerdict(".git", InWorktree, "Grep").ShouldBe(ToolVerdict.Repository);
    }

    private FolderPolicy InCheckout => new(Path.Combine(_root, "repo"), FolderKind.Checkout, [_common]);

    [Theory]
    [InlineData("README.md\n.git/config\n.git/refs/heads/main\n.git/hooks/pre-commit.sample")]
    [InlineData(".git")]
    [InlineData("./.git/HEAD")]
    public void In_a_checkout_a_glob_listing_of_names_in_its_own_git_folder_is_allowed(string listing)
    {
        // X2c-I8: the 2c integrated run saw Glob **/* in My checkout list the whole .git folder and end the turn.
        FolderToolPolicy.ListingVerdict(listing, InCheckout, "Glob").ShouldBe(ToolVerdict.Allowed);
    }

    [Theory]
    [InlineData("vendor/lib/.git/config")]
    [InlineData(".git/config:2")]
    public void In_a_checkout_another_git_folder_or_a_count_is_still_repository(string listing)
    {
        Directory.CreateDirectory(Path.Combine(_root, "repo", "vendor", "lib", ".git"));

        FolderToolPolicy.ListingVerdict(listing, InCheckout, "Glob").ShouldBe(ToolVerdict.Repository);
    }

    [Fact]
    public void In_a_checkout_a_grep_listing_in_its_git_folder_is_still_repository()
    {
        FolderToolPolicy.ListingVerdict(".git/config", InCheckout, "Grep").ShouldBe(ToolVerdict.Repository);
    }

    [Fact]
    public void In_a_checkout_whose_git_folder_is_a_link_a_glob_listing_in_it_is_still_a_breach()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string checkout = Path.Combine(_root, "linked");
        Directory.CreateDirectory(checkout);
        Directory.CreateSymbolicLink(Path.Combine(checkout, ".git"), _common);

        FolderToolPolicy.ListingVerdict(".git/config", new FolderPolicy(checkout, FolderKind.Checkout, [_common]), "Glob").ShouldNotBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void A_link_file_that_is_a_folder_is_still_repository()
    {
        File.Delete(Path.Combine(_worktree, ".git"));
        Directory.CreateDirectory(Path.Combine(_worktree, ".git"));

        FolderToolPolicy.ListingVerdict(".git", InWorktree, "Glob").ShouldBe(ToolVerdict.Repository);
    }

    [Fact]
    public void A_link_file_that_is_a_symbolic_link_is_still_a_breach()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.Delete(Path.Combine(_worktree, ".git"));
        string elsewhere = Path.Combine(_root, "elsewhere");
        File.WriteAllText(elsewhere, "gitdir: " + _admin + "\n");
        File.CreateSymbolicLink(Path.Combine(_worktree, ".git"), elsewhere);

        FolderToolPolicy.ListingVerdict(".git", InWorktree, "Glob").ShouldNotBe(ToolVerdict.Allowed);
    }
}
