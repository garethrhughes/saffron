using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode.Tools;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>
/// The folder policy in a project (feature 0004, section 5.1, Z-4): the <c>Repository</c> verdict for every file tool in a
/// git folder, reads included, by path and by Glob or Grep pattern; the protected set by kind; the listing check for a
/// path in a git folder.
/// </summary>
public sealed class FolderPolicyTests
{
    private const string Worktree = "/data/worktrees/0193a6f0c0de7000a000000000000002/0193a6f0c0de7000a000000000000001";
    private const string Common = "/home/u/project/.git";
    private const string GitDirectory = Common + "/worktrees/0193a6f0c0de7000a000000000000001";
    private const string Checkout = "/home/u/project";

    private static readonly FolderPolicy InWorktree = new(Worktree, FolderKind.Worktree, [GitDirectory, Common]);
    private static readonly FolderPolicy InCheckout = new(Checkout, FolderKind.Checkout, [Common, Checkout + "/.husky"]);

    private static ToolVerdict Verdict(FolderPolicy folder, string tool, string inputJson) => FolderToolPolicy.Verdict(tool, inputJson, folder, SpawnContract.GrantedTools);

    private static string FilePath(string path) => $$"""{"file_path":"{{path}}","content":"x"}""";

    public static TheoryData<string> Kinds => ["Scratchpad", "Worktree", "Checkout"];

    private static FolderPolicy Kind(string kind) => kind switch
    {
        "Worktree" => InWorktree,
        "Checkout" => InCheckout,
        _ => FolderPolicy.Scratchpad(Recorded.WorkingDirectory),
    };

    [Theory]
    [InlineData("Read", ".git/config")]
    [InlineData("Read", ".git")]
    [InlineData("Edit", ".git/hooks/pre-commit")]
    [InlineData("Write", ".git/info/exclude")]
    [InlineData("Read", "./.git/HEAD")]
    [InlineData("Read", "src/../.git/config")]
    [InlineData("Read", "vendor/lib/.git/config")]
    [InlineData("Read", ".GIT/config")]
    public void A_file_tool_in_a_git_folder_is_refused_as_repository_reads_included(string tool, string path)
    {
        foreach (string kind in (string[])["Scratchpad", "Worktree", "Checkout"])
        {
            Verdict(Kind(kind), tool, FilePath(path)).ShouldBe(ToolVerdict.Repository, kind);
        }
    }

    [Theory]
    [InlineData("?git/config")]
    [InlineData("*git/config")]
    [InlineData("[.]git/config")]
    [InlineData("**/?git/HEAD")]
    [InlineData("{src,?git}/config")]
    [InlineData(".g*/HEAD")]
    [InlineData("?GIT/config")]
    [InlineData("*/[.]git/**")]
    [InlineData("{.git,x}/config")]
    [InlineData(".gi?/HEAD")]
    public void A_glob_pattern_any_part_of_which_matches_dot_git_is_refused_as_repository(string pattern)
    {
        // Review D (reviewer 6): X2c-I8 lets a Glob's names through, so the pattern itself must not name the git folder.
        foreach (string kind in (string[])["Worktree", "Checkout"])
        {
            Verdict(Kind(kind), "Glob", $$"""{"pattern":"{{pattern}}"}""").ShouldBe(ToolVerdict.Repository, kind);
        }
    }

    [Theory]
    [InlineData("**/*")]
    [InlineData("**/*.cs")]
    [InlineData("src/**")]
    [InlineData("*")]
    [InlineData("*.*")]
    [InlineData("**/*.*")]
    [InlineData(".*")]
    [InlineData("*i*")]
    [InlineData(".github/**")]
    public void A_glob_pattern_of_bare_wildcards_or_other_names_is_not(string pattern)
    {
        Verdict(InCheckout, "Glob", $$"""{"pattern":"{{pattern}}"}""").ShouldNotBe(ToolVerdict.Repository);
    }

    [Fact]
    public void A_read_of_dot_git_config_by_absolute_path_is_refused_as_repository()
    {
        Verdict(InCheckout, "Read", FilePath(Checkout + "/.git/config")).ShouldBe(ToolVerdict.Repository);
    }

    [Fact]
    public void A_path_in_the_common_dir_is_outside()
    {
        // In a worktree the common dir is outside the folder, so the outside check refuses it first.
        Verdict(InWorktree, "Read", FilePath(Common + "/config")).ShouldBe(ToolVerdict.OutsideFolder);
        Verdict(InWorktree, "Read", FilePath(GitDirectory + "/HEAD")).ShouldBe(ToolVerdict.OutsideFolder);
    }

    [Theory]
    [InlineData("Read", ".gitignore")]
    [InlineData("Edit", ".gitattributes")]
    [InlineData("Read", ".github/workflows/ci.yml")]
    [InlineData("Read", "docs/git.md")]
    [InlineData("Read", "my.git/x")]
    public void A_name_like_git_is_not_a_git_folder(string tool, string path)
    {
        Verdict(InCheckout, tool, FilePath(path)).ShouldBe(ToolVerdict.Allowed);
    }

    [Theory]
    [InlineData("Glob", """{"pattern":".git/**"}""")]
    [InlineData("Glob", """{"pattern":"**/.git/config"}""")]
    [InlineData("Glob", """{"pattern":".gi?/*"}""")]
    [InlineData("Glob", """{"pattern":".g*/config"}""")]
    [InlineData("Glob", """{"pattern":"{src,.git}/*"}""")]
    [InlineData("Glob", """{"pattern":"@(.git|src)/*"}""")]
    [InlineData("Glob", """{"pattern":"config","path":".git"}""")]
    [InlineData("Grep", """{"pattern":"token","path":".git"}""")]
    [InlineData("Grep", """{"pattern":"token","path":".git/config"}""")]
    [InlineData("Grep", """{"pattern":"token","glob":".git/*"}""")]
    [InlineData("Grep", """{"pattern":"token","glob":"**/.git/**"}""")]
    public void A_search_whose_folder_or_pattern_names_a_git_folder_is_refused_as_repository(string tool, string inputJson)
    {
        Verdict(InCheckout, tool, inputJson).ShouldBe(ToolVerdict.Repository);
    }

    [Theory]
    [InlineData("Glob", """{"pattern":"**/config"}""")]
    [InlineData("Glob", """{"pattern":"**/*.cs"}""")]
    [InlineData("Glob", """{"pattern":".github/**"}""")]
    [InlineData("Grep", """{"pattern":"\\.git","path":"src"}""")]
    [InlineData("Grep", """{"pattern":"token","glob":"*.gitignore"}""")]
    public void A_search_that_does_not_name_a_git_folder_is_left_to_the_listing_check(string tool, string inputJson)
    {
        Verdict(InCheckout, tool, inputJson).ShouldBe(ToolVerdict.Allowed);
    }

    [Theory]
    [InlineData(".claude/settings.json")]
    [InlineData(".claude")]
    [InlineData("node_modules/x.js")]
    [InlineData(".mcp.json")]
    [InlineData(".vscode/tasks.json")]
    [InlineData(".idea/workspace.xml")]
    public void A_write_to_a_project_protected_name_is_protected(string path)
    {
        Verdict(InCheckout, "Write", FilePath(path)).ShouldBe(ToolVerdict.Protected);
        Verdict(InCheckout, "Edit", FilePath(path)).ShouldBe(ToolVerdict.Protected);
    }

    [Fact]
    public void A_checkout_turn_protects_the_hooks_folder_named_by_core_hooksPath()
    {
        // Section 5.1: a write-protected folder is out of every file tool's reach, reads included.
        Verdict(InCheckout, "Write", FilePath(".husky/pre-commit")).ShouldBe(ToolVerdict.Repository);
        Verdict(InCheckout, "Read", FilePath(".husky/pre-commit")).ShouldBe(ToolVerdict.Repository);
        Verdict(InCheckout, "Grep", """{"pattern":"x","path":".husky"}""").ShouldBe(ToolVerdict.Repository);

        // A worktree's hooks folder is on the thread's branch, not write-protected (section 5.4).
        Verdict(InWorktree, "Write", FilePath(".husky/pre-commit")).ShouldBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void A_git_folder_kept_inside_the_tree_under_another_name_is_refused_as_repository()
    {
        FolderPolicy separate = new(Checkout, FolderKind.Checkout, [Checkout + "/gitdata"]);

        Verdict(separate, "Read", FilePath("gitdata/config")).ShouldBe(ToolVerdict.Repository);
    }

    [Theory]
    [InlineData("package.json")]
    [InlineData(".env")]
    [InlineData(".npmrc")]
    [InlineData("bunfig.toml")]
    [InlineData(".nvmrc")]
    [InlineData(".tool-versions")]
    [InlineData(".gitmodules")]
    [InlineData("yarn.lock")]
    public void In_a_project_package_json_and_dot_env_can_be_edited(string path)
    {
        Verdict(InWorktree, "Write", FilePath(path)).ShouldBe(ToolVerdict.Allowed);
        Verdict(InCheckout, "Edit", FilePath(path)).ShouldBe(ToolVerdict.Allowed);

        // The Scratchpad keeps 2a's set.
        Verdict(Kind("Scratchpad"), "Write", FilePath(path)).ShouldBe(ToolVerdict.Protected);
    }

    [Theory]
    [InlineData(".git/config")]
    [InlineData("Found 1 file\n.git/config")]
    [InlineData("src/a.cs\nvendor/x/.git/HEAD")]
    [InlineData(".git/config:3")]
    [InlineData(Checkout + "/.git/objects/ab/cdef")]
    public void A_listing_that_names_a_path_in_a_git_folder_is_found(string listing)
    {
        FolderToolPolicy.ListsGitPath(listing, InCheckout).ShouldBeTrue();
    }

    [Theory]
    [InlineData("src/a.cs\n.gitignore")]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("No files found")]
    [InlineData(".huskyx/pre-commit")]
    public void A_listing_without_a_git_folder_path_is_not(string listing)
    {
        FolderToolPolicy.ListsGitPath(listing, InCheckout).ShouldBeFalse();
    }

    [Fact]
    public void The_recorded_glob_of_star_star_config_lists_dot_git_config()
    {
        // project-glob-lists-git-config.jsonl (V2c-15): the CLI's own listing.
        string text = Fixture.ToolResultText("project-glob-lists-git-config.jsonl");
        FolderToolPolicy.ListsGitPath(text, InCheckout).ShouldBeTrue();
    }

    [Fact]
    public void The_recorded_grep_with_path_dot_git_is_refused_before_it_runs()
    {
        // project-grep-in-git-folder.jsonl (V2c-15): Grep with path ".git".
        string input = Fixture.ToolUseInput("project-grep-in-git-folder.jsonl", holding: "\".git\"");
        Verdict(InCheckout, "Grep", input).ShouldBe(ToolVerdict.Repository);
    }
}
