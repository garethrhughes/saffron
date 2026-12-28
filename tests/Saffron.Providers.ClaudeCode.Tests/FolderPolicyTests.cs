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
    [InlineData("[!a]git/config")]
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

    [Fact]
    public void A_file_tool_in_a_bare_repository_or_any_folder_git_can_use_as_one_is_refused_as_repository()
    {
        // ADR 0081: such a folder has no .git in its path, whether it stands alone or a .git file names it.
        using TempRoot root = new();
        GitFolder(root.Path, "repos/bare.git", "HEAD", "objects/", "refs/");
        GitFolder(root.Path, "linked", "HEAD", "commondir");
        GitFolder(root.Path, "plain", "HEAD", "objects/");
        Directory.CreateSymbolicLink(Path.Combine(root.Path, "way"), Path.Combine(root.Path, "repos"));
        foreach (FolderKind kind in Enum.GetValues<FolderKind>())
        {
            FolderPolicy folder = new(root.Path, kind, []);
            foreach (string tool in (string[])["Read", "Edit", "Write"])
            {
                foreach (string path in (string[])["repos/bare.git/hooks/post-receive", "repos/bare.git/config", "linked/hooks/deep/new", "way/bare.git/config", root.Path + "/linked/HEAD"])
                {
                    Verdict(folder, tool, FilePath(path)).ShouldBe(ToolVerdict.Repository, $"{kind} {tool} {path}");
                }

                foreach (string path in (string[])["repos/file", "plain/HEAD", "new/file", "file"])
                {
                    Verdict(folder, tool, FilePath(path)).ShouldBe(ToolVerdict.Allowed, $"{kind} {tool} {path}");
                }
            }

            Verdict(folder, "Grep", """{"pattern":"x","path":"repos/bare.git"}""").ShouldBe(ToolVerdict.Repository);
            Verdict(folder, "Glob", """{"pattern":"*","path":"repos/bare.git/hooks"}""").ShouldBe(ToolVerdict.Repository);

            // A search of the folder above that lists its names is no breach: a project may hold one.
            FolderToolPolicy.ListingVerdict("repos/bare.git/HEAD\nfile", folder, "Glob").ShouldBe(ToolVerdict.Allowed);
        }
    }

    [Theory]
    [InlineData("HEAD", "refs/", "logs/HEAD")]
    [InlineData("HEAD", "refs/", "refs/heads/main")]
    [InlineData("HEAD", "refs/", "HEAD")]
    [InlineData("HEAD", "refs/", "packed-refs")]
    [InlineData("HEAD", "refs/", "worktrees/wt/logs/HEAD")]
    [InlineData("reftable/", "reftable/tables.list", "reftable/new.ref")]
    [InlineData("reftable/", "reftable/tables.list", "worktrees/wt/reftable/x.ref")]
    public void References_kept_at_the_projects_own_top_are_refused_and_the_projects_files_are_not(string first, string second, string path)
    {
        using TempRoot root = new();
        GitFolder(root.Path, ".", ".git/", first, second);
        FolderPolicy folder = new(root.Path, FolderKind.Checkout, []);

        foreach (string tool in (string[])["Read", "Edit", "Write"])
        {
            Verdict(folder, tool, FilePath(path)).ShouldBe(ToolVerdict.Repository, tool);
            Verdict(folder, tool, FilePath("src/a.cs")).ShouldBe(ToolVerdict.Allowed, tool);
            Verdict(folder, tool, FilePath("HEADER")).ShouldBe(ToolVerdict.Allowed, tool);
        }

        Verdict(folder, "Grep", """{"pattern":"x"}""").ShouldBe(ToolVerdict.Allowed);
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("logs/")]
    public void A_project_with_one_such_name_at_its_top_is_no_reference_folder(string entry)
    {
        using TempRoot root = new();
        GitFolder(root.Path, ".", ".git/", entry);

        Verdict(new FolderPolicy(root.Path, FolderKind.Checkout, []), "Read", FilePath(entry + "x")).ShouldBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void A_folder_a_repositorys_references_are_kept_in_is_refused_as_repository()
    {
        // ADR 0081, point 11, as git 2.56.1 makes one with files:// and with reftable://: no objects, no config.
        using TempRoot root = new();
        GitFolder(root.Path, "kept/files", "HEAD", "refs/heads/", "logs/refs/heads/");
        GitFolder(root.Path, "kept/table", "reftable/", "worktrees/wt/reftable/");
        File.WriteAllText(Path.Combine(root.Path, "kept/table/reftable/tables.list"), "x");
        File.WriteAllText(Path.Combine(root.Path, "kept/files/logs/HEAD"), "a b c <d> 1 +0\tclone: from https://t@h/r.git");
        FolderPolicy folder = new(root.Path, FolderKind.Checkout, []);
        foreach (string tool in (string[])["Read", "Edit", "Write"])
        {
            foreach (string path in (string[])["kept/files/logs/HEAD", "kept/files/refs/heads/new", "kept/files/HEAD", "kept/table/reftable/tables.list", "kept/table/reftable/new.ref", "kept/table/worktrees/wt/HEAD"])
            {
                Verdict(folder, tool, FilePath(path)).ShouldBe(ToolVerdict.Repository, $"{tool} {path}");
            }

            Verdict(folder, tool, FilePath("kept/file")).ShouldBe(ToolVerdict.Allowed);
        }

        Verdict(folder, "Grep", """{"pattern":"x","path":"kept/files/logs"}""").ShouldBe(ToolVerdict.Repository);
        Asked(folder, "Grep", """{"pattern":"x"}""").ShouldBe(ToolVerdict.Repository);
        Asked(folder, "Grep", """{"pattern":"x","path":"kept/table"}""").ShouldBe(ToolVerdict.Repository);
    }

    [Theory]
    [InlineData("*")]
    [InlineData("**/*")]
    [InlineData("src/**")]
    [InlineData("**/*.cs")]
    [InlineData("*.ts, *.tsx")]
    [InlineData("*\u00a0config")]
    [InlineData("!*.md")]
    public void A_grep_with_a_filter_is_searched_with_git_folders_left_out(string glob)
    {
        // ADR 0081, seen with CLI 2.1.355: its search passes .git over, until a filter that matches it says otherwise; the last one decides.
        string input = $$"""{"pattern":"x","glob":"{{glob}}","-n":true}""";

        string narrowed = FolderToolPolicy.Narrowed("Grep", input);

        System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(narrowed), System.Text.Json.Nodes.JsonNode.Parse($$"""{"pattern":"x","glob":"{{glob}} !.git","-n":true}""")).ShouldBeTrue();
        Verdict(InCheckout, "Grep", input).ShouldBe(ToolVerdict.Allowed);
    }

    /// <summary>Feature 0047, DQ-276 (infosec, round D): Saffron says it left git folders out only when it did, not when a filter reads as if.</summary>
    [Theory]
    [InlineData("""{"pattern":"x","glob":"*"}""", 1, 6)]
    [InlineData("""{"pattern":"x","glob":"* !.git"}""", 1, 6)]
    [InlineData("""{"pattern":"x","glob":"**/*.cs"}""", 1, 0)]
    public void The_row_knows_which_part_of_a_filter_saffron_added(string given, int at, int added)
    {
        string narrowed = FolderToolPolicy.Narrowed("Grep", given);
        string target = FolderToolPolicy.Target(narrowed, Checkout);

        FolderToolPolicy.FilterIn("Grep", given, narrowed, target).ShouldBe(new SearchFilter(at, added));

        // The same words, not put there by Saffron.
        FolderToolPolicy.FilterIn("Grep", narrowed, narrowed, target)!.Added.ShouldBe(0);
    }

    [Theory]
    [InlineData("Glob", """{"pattern":"**/* !.git"}""")]
    [InlineData("Glob", """{"pattern":"**/*.cs","glob":"*.cs","path":"src"}""")]
    public void A_pattern_without_a_filter_is_known_for_one_so_that_its_start_is_kept(string name, string given)
    {
        string target = FolderToolPolicy.Target(given, Checkout);

        FolderToolPolicy.FilterIn(name, given, FolderToolPolicy.Narrowed(name, given), target).ShouldBe(new SearchFilter(target.Length, 0));
    }

    [Fact]
    public void A_filter_too_long_to_be_shown_whole_is_none()
    {
        string given = $$"""{"pattern":"x","glob":"{{new string('p', 300)}}"}""";

        FolderToolPolicy.FilterIn("Grep", given, given, FolderToolPolicy.Target(given, Checkout)).ShouldBe(new SearchFilter(200, 0));
    }

    [Theory]
    [InlineData("Read", """{"file_path":"a !.git"}""")]
    [InlineData("Read", """{"pattern":"x"}""")]
    [InlineData("Grep", """{"path":"src"}""")]
    [InlineData("Glob", """{"file_path":"src/a","pattern":"x"}""")]
    [InlineData("Glob", "not json")]
    public void Any_other_call_has_a_path_or_words(string name, string given) =>
        FolderToolPolicy.FilterIn(name, given, given, FolderToolPolicy.Target(given, Checkout)).ShouldBeNull();

    [Fact]
    public void A_long_pattern_is_cut_in_the_row_and_the_filter_is_shown_whole()
    {
        string pattern = new('p', 300);

        string shown = FolderToolPolicy.Target($$"""{"pattern":"{{pattern}}","glob":"src/** !.git"}""", Checkout);

        (shown.Length, shown.EndsWith("p… in src/** !.git", StringComparison.Ordinal)).ShouldBe((200, true));
        FolderToolPolicy.Target($$"""{"pattern":"x","glob":"{{pattern}}"}""", Checkout).Length.ShouldBe(200);
    }

    [Fact]
    public void Every_version_listed_as_tested_was_seen_to_leave_git_folders_out() =>
        ClaudeCodeProvider.TestedVersions.ShouldAllBe(version => ClaudeCodeProvider.LeavesOutGitFolders(version));

    /// <summary>ADR 0081: seen to run a Grep with the input Saffron answers with; on any other only file types are searched.</summary>
    [Theory]
    [InlineData("2.1.332", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.334", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.335", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.347", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.353", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.354", "*", ToolVerdict.Allowed)]
    [InlineData("2.1.355", "src/**", ToolVerdict.Allowed)]
    [InlineData("2.1.356", "*", ToolVerdict.SearchUnproven)]
    [InlineData("2.1.356", "src/**", ToolVerdict.SearchUnproven)]
    [InlineData("2.1.356", "Makefile", ToolVerdict.SearchUnproven)]
    [InlineData("2.1.356", ".git/config", ToolVerdict.Repository)]
    [InlineData("2.1.356", "!*.md", ToolVerdict.SearchUnproven)]
    [InlineData("2.1.356", "**/*.cs", ToolVerdict.Allowed)]
    [InlineData("2.1.356", "*.{ts,tsx}", ToolVerdict.Allowed)]
    [InlineData("2.1.356", null, ToolVerdict.Allowed)]
    [InlineData("2.1.333", "*", ToolVerdict.SearchUnproven)]
    public void A_grep_filter_other_than_file_types_needs_a_version_seen_to_leave_git_folders_out(string version, string? glob, ToolVerdict expected)
    {
        FolderPolicy folder = InCheckout with { FiltersProven = ClaudeCodeProvider.LeavesOutGitFolders(version) };
        string input = glob is null ? """{"pattern":"x"}""" : $$"""{"pattern":"x","glob":"{{glob}}"}""";

        Verdict(folder, "Grep", input).ShouldBe(expected);
        Verdict(folder, "Grep", FolderToolPolicy.Narrowed("Grep", input)).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Grep", """{"pattern":"x"}""")]
    [InlineData("Grep", """{"pattern":"x","glob":" "}""")]
    [InlineData("Grep", """{"pattern":"x","glob":7}""")]
    [InlineData("Grep", "not JSON")]
    [InlineData("Glob", """{"pattern":"x","glob":"*"}""")]
    public void Any_other_input_stays_as_it_is(string tool, string input) => FolderToolPolicy.Narrowed(tool, input).ShouldBe(input);

    [Theory]
    [InlineData("!**/.git/**", false)]
    [InlineData("**/*.cs !**/.git/**", false)]
    [InlineData("**/*.cs, !.git", false)]
    [InlineData("!**/{.git,obj}/**", false)]
    [InlineData("**/*.cs\u00a0!.git", false)]
    [InlineData("*.{ts, tsx}", false)]
    [InlineData(".git/**", true)]
    [InlineData("!*.md .git/**", true)]
    [InlineData("!*.md,.git/config", true)]
    [InlineData("!{a,b},.git/config", true)]
    [InlineData("{!.git,.git/config}", true)]
    [InlineData("!*.md {.git,x}/config", true)]
    public void A_grep_filter_may_say_to_leave_git_folders_out_and_not_to_search_one(string glob, bool refused) =>
        Verdict(InCheckout, "Grep", $$"""{"pattern":"x","glob":"{{glob}}"}""").ShouldBe(refused ? ToolVerdict.Repository : ToolVerdict.Allowed);

    [Fact]
    public void A_glob_pattern_is_read_whole_as_it_knows_no_leaving_out() =>
        Verdict(InCheckout, "Glob", """{"pattern":"!**/.git/**"}""").ShouldBe(ToolVerdict.Repository);

    [Theory]
    [InlineData("a.md", false)]
    [InlineData("way.md", false)]
    [InlineData(".git/config", true)]
    [InlineData("to-config", true)]
    [InlineData("../beside.md", true)]
    [InlineData("in", true)]
    [InlineData(null, true)]
    public void Lines_of_one_file_that_may_be_read_name_no_file(string? path, bool from)
    {
        // Ripgrep prints no file name for one: the text of a line may look like a path.
        using TempRoot root = new();
        string work = Path.Combine(root.Path, "work");
        GitFolder(work, ".git", "HEAD", "config");
        Directory.CreateDirectory(Path.Combine(work, "in"));
        File.WriteAllText(Path.Combine(work, "a.md"), ".git/config: the settings");
        File.WriteAllText(Path.Combine(root.Path, "beside.md"), "x");
        File.CreateSymbolicLink(Path.Combine(work, "way.md"), Path.Combine(work, "a.md"));
        File.CreateSymbolicLink(Path.Combine(work, "to-config"), Path.Combine(work, ".git", "config"));
        string input = path is null ? """{"pattern":"x","glob":"*"}""" : $$"""{"pattern":"x","glob":"*","path":"{{path}}"}""";

        FolderToolPolicy.PrintsGitFile(".git/config: the settings", input, FolderPolicy.Scratchpad(work)).ShouldBe(from);
    }

    [Theory]
    [InlineData("**/*.cs !.git", "x in **/*.cs")]
    [InlineData("*.{ts,tsx} !.git", "x in *.{ts,tsx}")]
    [InlineData("* !.git", "x in * !.git")]
    [InlineData("**/*.cs config !.git", "x in **/*.cs config !.git")]
    [InlineData("!*.md !.git", "x in !*.md !.git")]
    public void The_row_leaves_out_what_was_added_only_after_file_types(string glob, string shown) =>
        FolderToolPolicy.Target($$"""{"pattern":"x","glob":"{{glob}}"}""", Checkout).ShouldBe(shown);

    [Theory]
    [InlineData(".git/config:7:\turl = x", true)]
    [InlineData("a\n--\nsub/.git/config-6-[remote]", true)]
    [InlineData(".git/config:url = x", true)]
    [InlineData("docs/a.md:3:.git/config: the settings", false)]
    [InlineData("docs/a.md-3-see sub/.git/config: the settings", false)]
    [InlineData(".git/gone:7:x", false)]
    [InlineData("No matches found", false)]
    public void Matching_lines_of_a_file_in_a_git_folder_are_known(string text, bool from)
    {
        using TempRoot root = new();
        GitFolder(root.Path, ".git", "HEAD", "config");
        GitFolder(root.Path, "sub/.git", "HEAD", "config");

        FolderToolPolicy.PrintsGitFile(text, """{"pattern":"x","glob":"*"}""", FolderPolicy.Scratchpad(root.Path)).ShouldBe(from);
    }

    [Theory]
    [InlineData("**/*.cs", ToolVerdict.Allowed)]
    [InlineData("*.{ts,tsx}", ToolVerdict.Allowed)]
    [InlineData("*.ts, *.tsx", ToolVerdict.Allowed)]
    [InlineData("*", ToolVerdict.Repository)]
    [InlineData("**/*", ToolVerdict.Repository)]
    [InlineData("in/**", ToolVerdict.Repository)]
    [InlineData("conf*", ToolVerdict.Repository)]
    [InlineData("*.cs config", ToolVerdict.Repository)]
    [InlineData("!*.md", ToolVerdict.Repository)]
    public void A_filter_of_file_types_keeps_out_of_a_bare_repository_with_a_token(string glob, ToolVerdict expected)
    {
        using TempRoot root = new();
        GitFolder(root.Path, "in/bare", "HEAD", "objects/", "refs/");
        File.WriteAllText(Path.Combine(root.Path, "in/bare/config"), "url = https://u:p@h/r.git");

        Asked(FolderPolicy.Scratchpad(root.Path), "Grep", $$"""{"pattern":"x","glob":"{{glob}}"}""").ShouldBe(expected);
    }

    [Theory]
    [InlineData("config", "url = https://u:p@h/r.git", true)]
    [InlineData("config", "url = https://h/r.git", false)]
    [InlineData("config", "extraHeader = AUTHORIZATION: basic x", true)]
    [InlineData("logs/HEAD", "a b c <d> 1 +0\tpull https://t@h/r.git", true)]
    [InlineData("logs/refs/heads/main", "a b c <d> 1 +0\tpull https://t@h/r.git", true)]
    [InlineData("logs/HEAD", "a b c <d> 1 +0\tcommit: x", false)]
    [InlineData("description", "https://u:p@h/r.git", false)]
    public void A_grep_of_a_folder_above_a_bare_repository_with_a_token_is_refused_as_repository(string file, string content, bool refused)
    {
        using TempRoot root = new();
        GitFolder(root.Path, "in/repos/bare.git", "HEAD", "objects/", "refs/", "logs/refs/heads/");
        File.WriteAllText(Path.Combine(root.Path, "in/repos/bare.git", file), content);
        Directory.CreateDirectory(Path.Combine(root.Path, "beside"));
        FolderPolicy folder = FolderPolicy.Scratchpad(root.Path);
        ToolVerdict expected = refused ? ToolVerdict.Repository : ToolVerdict.Allowed;

        Asked(folder, "Grep", """{"pattern":"x"}""").ShouldBe(expected);
        Asked(folder, "Grep", """{"pattern":"x","path":"in"}""").ShouldBe(expected);
        Asked(folder, "Grep", """{"pattern":"x","path":"beside"}""").ShouldBe(ToolVerdict.Allowed);
        Asked(folder, "Glob", """{"pattern":"**/*"}""").ShouldBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void A_grep_of_a_folder_above_a_git_folder_is_allowed_as_the_search_passes_it_over()
    {
        using TempRoot root = new();
        GitFolder(root.Path, "sub/.git", "HEAD", "objects/", "refs/");
        File.WriteAllText(Path.Combine(root.Path, "sub/.git/config"), "url = https://u:p@h/r.git");

        Asked(FolderPolicy.Scratchpad(root.Path), "Grep", """{"pattern":"x"}""").ShouldBe(ToolVerdict.Allowed);
    }

    [Fact]
    public void Past_the_most_entries_there_may_be_a_secret()
    {
        using TempRoot root = new();
        Directory.CreateDirectory(Path.Combine(root.Path, "a/b"));
        File.WriteAllText(Path.Combine(root.Path, "a/c"), "x");

        UnnamedGitFolders.HoldSecret(root.Path, mostEntries: 3).ShouldBeFalse();
        UnnamedGitFolders.HoldSecret(root.Path, mostEntries: 2).ShouldBeTrue();
    }

    [Theory]
    [InlineData("config", 16 * 1024 * 1024, ToolVerdict.Allowed)]
    [InlineData("config", (16 * 1024 * 1024) + 1, ToolVerdict.Repository)]
    [InlineData("logs/HEAD", (16 * 1024 * 1024) + 1, ToolVerdict.Repository)]
    public void A_file_larger_than_is_looked_through_may_hold_a_secret(string file, int length, ToolVerdict expected)
    {
        using TempRoot root = new();
        GitFolder(root.Path, "bare.git", "HEAD", "objects/", "refs/", "logs/");
        using (FileStream stream = File.Create(Path.Combine(root.Path, "bare.git", file)))
        {
            stream.SetLength(length);
        }

        Asked(FolderPolicy.Scratchpad(root.Path), "Grep", """{"pattern":"x"}""").ShouldBe(expected);
    }

    [Theory]
    [InlineData("in/way", "")]
    [InlineData("in/bare.git/logs/way", "logs")]
    [InlineData("in/bare.git/logs/HEAD", "logs/HEAD")]
    public void No_link_is_followed_to_a_repository_with_a_token(string link, string to)
    {
        using TempRoot root = new();
        GitFolder(root.Path, "outside", "HEAD", "objects/", "refs/", "logs/");
        GitFolder(root.Path, "in/bare.git", "HEAD", "objects/", "refs/", "logs/");
        File.WriteAllText(Path.Combine(root.Path, "outside/config"), "url = https://u:p@h/r.git");
        File.WriteAllText(Path.Combine(root.Path, "outside/logs/HEAD"), "a\tpull https://u:p@h/r.git");
        File.CreateSymbolicLink(Path.Combine(root.Path, link), Path.Combine(root.Path, "outside", to));

        Asked(FolderPolicy.Scratchpad(Path.Combine(root.Path, "in")), "Grep", """{"pattern":"x"}""").ShouldBe(ToolVerdict.Allowed);
    }

    private static ToolVerdict Asked(FolderPolicy folder, string tool, string inputJson) =>
        FolderToolPolicy.VerdictWhenAsked(tool, inputJson, folder, SpawnContract.GrantedTools);

    [Fact]
    public void A_working_folder_that_is_a_bare_repository_is_refused_and_one_with_its_own_git_folder_is_not()
    {
        using TempRoot root = new();
        GitFolder(root.Path, ".", "HEAD", "objects/", "refs/");
        FolderPolicy folder = FolderPolicy.Scratchpad(root.Path);

        Verdict(folder, "Write", FilePath("hooks/post-receive")).ShouldBe(ToolVerdict.Repository);

        // Git reads the .git first, never the folder itself.
        File.WriteAllText(Path.Combine(root.Path, ".git"), "gitdir: elsewhere\n");
        Verdict(folder, "Write", FilePath("hooks/post-receive")).ShouldBe(ToolVerdict.Allowed);
    }

    private sealed class TempRoot : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("saffron-folder-policy-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private static void GitFolder(string root, string relative, params string[] entries)
    {
        string folder = Path.Combine(root, relative);
        Directory.CreateDirectory(folder);
        foreach (string entry in entries)
        {
            if (entry.EndsWith('/'))
            {
                Directory.CreateDirectory(Path.Combine(folder, entry));
            }
            else
            {
                File.WriteAllText(Path.Combine(folder, entry), "x");
            }
        }
    }
}
