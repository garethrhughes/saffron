using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// The parts of a command's policy that follow R-054 option (b) and issue #2: a worktree's main repository config shown
/// only as the settings git needs, and the runtime's empty stubs kept out of the agent's <c>git status</c>.
/// </summary>
public sealed class CommandPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "saffron-policy-" + Guid.NewGuid().ToString("N"));

    public CommandPolicyTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "work", "sub"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Work => Path.Combine(_root, "work");

    private SandboxPolicy Policy(string? workingDirectory = null) =>
        CommandPolicy.For(workingDirectory ?? Work, [], "/home/u", "/home/u/.local/share/saffron", Path.Combine(Work, ".git"), Work);

    // --- the main repository's config (R-054 b)

    [Fact]
    public void A_config_keeps_the_format_and_the_extensions_and_drops_a_remote_url_with_a_token()
    {
        const string config =
            "[core]\n\trepositoryformatversion = 1\n\tfilemode = false\n\tbare = false\n\tworktree = /elsewhere\n\tsshCommand = ssh -i key\n"
            + "[extensions]\n\tobjectFormat = sha256\n\trefStorage = reftable\n"
            + "[remote \"origin\"]\n\turl = https://user:ghp_SECRET@example.com/r.git\n\tfetch = +refs/heads/*:refs/remotes/origin/*\n"
            + "[http]\n\textraHeader = Authorization: Bearer SECRET\n[credential]\n\thelper = store\n[include]\n\tpath = ../secrets\n";

        CommandPolicy.RepositoryConfigKept(config).ShouldBe(
            "[core]\n\trepositoryformatversion = 1\n\tfilemode = false\n\tbare = false\n[extensions]\n\tobjectformat = sha256\n\trefstorage = reftable\n");
    }

    [Theory]
    [InlineData("[core \"x\"]\n\trepositoryformatversion = 1\n")]
    [InlineData("[core.x]\n\tfilemode = false\n")]
    [InlineData("[core]\n\tfilemode = \"false\"\n")]
    [InlineData("[core]\n\tfilemode = fa\\\nlse\n")]
    [InlineData("[remote \"o\"] url = https://t@x\n")]
    public void A_line_the_filter_cannot_read_plainly_is_dropped(string config)
    {
        CommandPolicy.RepositoryConfigKept(config).ShouldBe("[core]\n\trepositoryformatversion = 0\n");
    }

    [Fact]
    public void A_comment_after_a_value_is_dropped_and_a_bare_key_means_true()
    {
        CommandPolicy.RepositoryConfigKept("[CORE]\n  symlinks = false ; on a FAT drive\n  ignorecase\n").ShouldBe(
            "[core]\n\trepositoryformatversion = 0\n\tsymlinks = false\n\tignorecase = true\n");
    }

    [Fact]
    public void Hiding_the_config_lays_the_kept_settings_over_the_common_dirs_config()
    {
        string common = Path.Combine(_root, "main", ".git");
        Directory.CreateDirectory(common);
        File.WriteAllText(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n[remote \"origin\"]\n\turl = https://t:SECRET@x/r\n");

        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(Policy(), common);

        policy.Files.ShouldBe([new SandboxFile(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n")]);
    }

    [Fact]
    public void A_config_that_cannot_be_read_is_still_covered()
    {
        string common = Path.Combine(_root, "missing", ".git");

        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(Policy(), common);

        policy.Files.ShouldBe([new SandboxFile(Path.Combine(common, "config"), "[core]\n\trepositoryformatversion = 0\n")]);
    }

    // --- the rest of the work tree (review M4), never the home or data folder

    [Fact]
    public void A_project_in_a_subfolder_of_its_repository_is_shown_the_rest_of_the_work_tree()
    {
        SandboxPolicy policy = CommandPolicy.For("/home/u/code/repo/sub", [], "/home/u", "/home/u/.local/share/saffron", "/home/u/code/repo/.git", "/home/u/code/repo");

        policy.ReadOnlyAround.ShouldBe(["/home/u/code/repo"]);
    }

    [Theory]
    [InlineData("/home/u", "/home/u/proj")]
    [InlineData("/home/u/", "/home/u/proj")]
    [InlineData("/home", "/home/u/proj")]
    [InlineData("/", "/home/u/proj")]
    public void The_rest_of_a_work_tree_whose_root_is_or_holds_the_home_folder_is_not_shown(string root, string project)
    {
        SandboxPolicy policy = CommandPolicy.For(project, [], "/home/u", "/var/saffron", Path.Combine(root, ".git"), root);

        policy.ReadOnlyAround.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/var/saffron", "/var/saffron/proj")]
    [InlineData("/var", "/var/saffron-work/proj")]
    public void The_rest_of_a_work_tree_whose_root_is_or_holds_the_data_folder_is_not_shown(string root, string project)
    {
        SandboxPolicy policy = CommandPolicy.For(project, [], "/home/u", "/var/saffron", Path.Combine(root, ".git"), root);

        policy.ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void The_rest_of_a_work_tree_whose_root_is_saffrons_own_folder_in_home_is_not_shown()
    {
        string own = "/home/u/." + Saffron.Contracts.Hosting.AppIdentity.KnownChannels[0];

        SandboxPolicy policy = CommandPolicy.For(own + "/proj", [], "/home/u", "/var/saffron", own + "/.git", own);

        policy.ReadOnlyAround.ShouldBeEmpty();
    }

    // --- the runtime's stubs (issue #2)

    [Fact]
    public void Empty_stubs_are_ignored_by_the_agents_git_through_a_file_in_the_sandboxs_run()
    {
        File.WriteAllText(Path.Combine(Work, ".env"), string.Empty);
        File.WriteAllText(Path.Combine(Work, "package.json"), string.Empty);

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(Policy(), [Path.Combine(Work, ".env"), Path.Combine(Work, "package.json")]);

        policy.Files.ShouldBe([new SandboxFile(CommandPolicy.RuntimeStubsExcludeFile, "/.env\n/package.json\n")]);
        int count = int.Parse(policy.Environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        count.ShouldBe(CommandPolicy.GitOverrides.Count + 1);
        policy.Environment["GIT_CONFIG_KEY_" + (count - 1)].ShouldBe("core.excludesFile");
        policy.Environment["GIT_CONFIG_VALUE_" + (count - 1)].ShouldBe(CommandPolicy.RuntimeStubsExcludeFile);
    }

    [Fact]
    public void A_stub_with_content_a_missing_one_and_a_link_are_never_ignored_and_with_none_left_nothing_changes()
    {
        File.WriteAllText(Path.Combine(Work, ".env"), "REAL=1\n");
        File.CreateSymbolicLink(Path.Combine(Work, "package.json"), Path.Combine(_root, "elsewhere"));
        File.WriteAllText(Path.Combine(_root, "elsewhere"), string.Empty);
        SandboxPolicy before = Policy();

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(before, [Path.Combine(Work, ".env"), Path.Combine(Work, "package.json"), Path.Combine(Work, "yarn.lock")]);

        policy.ShouldBeSameAs(before);
    }

    [Fact]
    public void In_a_project_in_a_subfolder_a_stub_is_named_from_the_work_trees_root()
    {
        string sub = Path.Combine(Work, "sub");
        File.WriteAllText(Path.Combine(sub, ".npmrc"), string.Empty);

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(Policy(sub), [Path.Combine(sub, ".npmrc")]);

        policy.Files.ShouldBe([new SandboxFile(CommandPolicy.RuntimeStubsExcludeFile, "/sub/.npmrc\n")]);
    }

    [Fact]
    public void A_name_with_a_pattern_character_is_escaped()
    {
        File.WriteAllText(Path.Combine(Work, "a*b[1]?"), string.Empty);

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(Policy(), [Path.Combine(Work, "a*b[1]?")]);

        policy.Files.ShouldBe([new SandboxFile(CommandPolicy.RuntimeStubsExcludeFile, "/a\\*b\\[1]\\?\n")]);
    }

    [Fact]
    public void A_stub_outside_the_work_tree_is_not_named()
    {
        string outside = Path.Combine(_root, ".env");
        File.WriteAllText(outside, string.Empty);

        SandboxPolicy before = Policy();
        CommandPolicy.IgnoringRuntimeStubs(before, [outside]).ShouldBeSameAs(before);
    }
}
