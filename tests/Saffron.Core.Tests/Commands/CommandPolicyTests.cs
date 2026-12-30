using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// The parts of a command's policy that follow R-054 option (b) and issue #2: a worktree's main repository config shown
/// only as the settings git needs, and the runtime's empty stubs kept out of the agent's <c>git status</c>.
/// </summary>
public sealed class CommandPolicyTests : IDisposable
{
    /// <summary>Resolved: a Mac's temporary folder is reached through a link, and a stub reached through one is never named.</summary>
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-policy-").FullName)!;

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
    public void Which_submodules_are_active_is_kept_and_nothing_else_of_them()
    {
        // git submodule status reads it: without it an initialised submodule shows as not initialised.
        const string config =
            "[submodule]\n\tactive = .\n\trecurse = true\n[submodule \"libs/a.b-c\"]\n\tactive = true\n\turl = https://u:SECRET@h/r\n"
            + "[submodule \"off\"]\n\tupdate = none\n\tactive = false\n[submodule \"no\"]\n\turl = https://h/r\n"
            + "[submodule \"https://u:SECRET@h\"]\n\tactive = true\n[Submodule \"a\\\"b\"]\n\tactive = true\n";

        CommandPolicy.RepositoryConfigKept(config).ShouldBe(
            "[core]\n\trepositoryformatversion = 0\n[submodule]\n\tactive = .\n[submodule \"libs/a.b-c\"]\n\tactive = true\n[submodule \"off\"]\n\tactive = false\n");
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

    [Theory]
    [InlineData("[extensions]\n\trefStorage = files:///elsewhere\n", SandboxReasons.ReferencesElsewhere)]
    [InlineData("[extensions]\n\trefStorage = reftable\n", null)]
    public void A_config_that_puts_the_references_elsewhere_refuses_every_command(string config, string? refusal)
    {
        string common = Path.Combine(_root, "main", ".git");
        Directory.CreateDirectory(common);
        File.WriteAllText(Path.Combine(common, "config"), config);

        CommandPolicy.HidingRepositoryConfig(Policy(), common).Refusal.ShouldBe(refusal);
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

    [Theory]
    [InlineData("/home/u/.config", "/home/u/.config/app")]
    [InlineData("/home/u/.config/app", "/home/u/.config/app/sub")]
    [InlineData("/home/u", "/home/u/proj")]
    public void The_rest_of_a_work_tree_that_is_holds_or_sits_inside_a_folder_never_shown_is_not_shown(string root, string project)
    {
        SandboxPolicy policy = CommandPolicy.For(
            project, [], "/home/other", "/var/saffron", root + "/.git", root, [], runtimeFolders: null, writableFolders: null, neverAround: ["/home/u/.config"]);

        policy.ReadOnlyAround.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/home/u/.gradle/init.d", "/home/u/.gradle/init.d/proj", false)]
    [InlineData("/home/u/.gradle/init.d/x", "/home/u/.gradle/init.d/x/proj", false)]
    [InlineData("/home/u/.gradle", "/home/u/.gradle/proj", true)]
    public void The_rest_of_a_work_tree_that_is_or_sits_inside_a_masked_folder_is_not_shown_and_one_that_holds_it_is(string root, string project, bool shown)
    {
        SandboxPolicy policy = CommandPolicy.For(
            project, [], "/home/other", "/var/saffron", root + "/.git", root, [], notInsideAround: ["/home/u/.gradle/init.d"]);

        (policy.ReadOnlyAround.Count == 1).ShouldBe(shown);
    }

    [Fact]
    public void A_denied_folder_linked_into_the_work_tree_keeps_the_rest_of_it_from_being_shown()
    {
        string dotfiles = Path.Combine(_root, "dotfiles");
        Directory.CreateDirectory(Path.Combine(dotfiles, "config", "app"));
        string config = Path.Combine(_root, "home", ".config");
        Directory.CreateDirectory(Path.Combine(_root, "home"));
        Directory.CreateSymbolicLink(config, Path.Combine(dotfiles, "config"));

        SandboxPolicy policy = CommandPolicy.For(
            Path.Combine(dotfiles, "config", "app"), [], Path.Combine(_root, "home"), "/var/saffron", Path.Combine(dotfiles, ".git"), dotfiles, [], neverAround: [config]);

        policy.ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void A_work_tree_not_shown_is_no_repository_to_its_commands_and_its_git_folders_are_not_bound()
    {
        string project = Path.Combine(_root, "home", "proj");
        Directory.CreateDirectory(Path.Combine(project, "hooks"));
        string home = Path.Combine(_root, "home");

        SandboxPolicy policy = CommandPolicy.For(
            project, [Path.Combine(home, ".git"), Path.Combine(home, ".git", "worktrees", "x"), Path.Combine(project, "hooks")], home, "/var/saffron", Path.Combine(home, ".git"), home);

        policy.Environment["GIT_DIR"].ShouldBe(Path.Combine("/var/saffron", CommandPolicy.NoRepositoryFolder));
        policy.Environment["GIT_WORK_TREE"].ShouldBe(project);
        policy.ReadOnlyInside.ShouldBe([Path.Combine(project, "hooks")]);
    }

    [Fact]
    public void Every_command_is_told_it_is_in_the_sandbox_and_dotnets_servers_and_telemetry_are_off()
    {
        // ADR 0067, point 3 (AC-5): no build server or node reuse outlives a command, and SAFFRON_SANDBOX=1 says where it runs.
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", "/var/saffron", null, null);

        string?[] values = [.. ((string[])["DOTNET_CLI_USE_MSBUILD_SERVER", "MSBUILDDISABLENODEREUSE", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT", "SAFFRON_SANDBOX"])
            .Select(name => policy.Environment.GetValueOrDefault(name))];

        values.ShouldBe(["0", "1", "1", "1", "1"]);
    }

    [Fact]
    public void The_policy_always_names_the_runtimes_own_folders_and_the_data_folder()
    {
        SandboxPolicy policy = CommandPolicy.For(Work, [], "/home/u", "/var/saffron", null, null, [], runtimeFolders: ["/home/u/.runtime"]);

        (policy.Toolchains, policy.DataDirectory, policy.RuntimeFolders.Single()).ShouldBe((null, "/var/saffron", "/home/u/.runtime"));
    }

    // --- the runtime's stubs (issue #2)

    [Fact]
    public void Empty_stubs_are_ignored_by_the_agents_git_through_a_file_of_the_sandboxs()
    {
        File.WriteAllText(Path.Combine(Work, ".env"), string.Empty);
        File.WriteAllText(Path.Combine(Work, "package.json"), string.Empty);

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(Policy(), [Path.Combine(Work, ".env"), Path.Combine(Work, "package.json")]);

        (policy.GitExcludes, policy.Files.Count).ShouldBe(("/.env\n/package.json\n", 0));
        IReadOnlyDictionary<string, string> environment = CommandPolicy.ForRun(policy, Platform, "/run-1/tmp", "/run-1/excludes").Environment;
        int count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        count.ShouldBe(CommandPolicy.GitOverrides.Count + 1);
        environment["GIT_CONFIG_KEY_" + (count - 1)].ShouldBe("core.excludesFile");
        environment["GIT_CONFIG_VALUE_" + (count - 1)].ShouldBe("/run-1/excludes");
    }

    // --- what the sandbox adds as a run starts (feature 0054, D-2)

    private static readonly CommandPlatform Platform = new(["/own"], ["/sys"], [], "/sys/true");

    [Fact]
    public void A_policy_has_no_search_path_or_temporary_folder_until_its_sandbox_gives_them()
    {
        SandboxPolicy policy = Policy();

        SandboxPolicy run = CommandPolicy.ForRun(policy, Platform, "/run-1/tmp", "/run-1/excludes");

        policy.Environment.Keys.ShouldNotContain(name => name == "PATH" || name == "TMPDIR");
        run.Environment.Except(policy.Environment).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ShouldBe([new("PATH", "/own:/sys"), new("TMPDIR", "/run-1/tmp")]);
    }

    [Fact]
    public void A_search_path_the_policy_has_gives_way_to_the_platforms()
    {
        SandboxPolicy policy = new(Work, [], [], new Dictionary<string, string> { ["PATH"] = "/only" });

        CommandPolicy.ForRun(policy, Platform, "/t", "/e").Environment["PATH"].ShouldBe("/own:/sys");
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

        policy.GitExcludes.ShouldBe("/sub/.npmrc\n");
    }

    [Fact]
    public void A_name_with_a_pattern_character_is_escaped()
    {
        File.WriteAllText(Path.Combine(Work, "a*b[1]?"), string.Empty);

        SandboxPolicy policy = CommandPolicy.IgnoringRuntimeStubs(Policy(), [Path.Combine(Work, "a*b[1]?")]);

        policy.GitExcludes.ShouldBe("/a\\*b\\[1]\\?\n");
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
