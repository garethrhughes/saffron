using System.Text;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0004, section 3.2: the environment from nothing, the override pairs, and the configuration scan.</summary>
public sealed class GitEnvironmentAndScanTests
{
    private static readonly Dictionary<string, string> Captured = new()
    {
        ["PATH"] = "/usr/bin",
        ["HOME"] = "/home/someone",
        ["XDG_CONFIG_HOME"] = "/home/someone/.config",
        ["GIT_DIR"] = "/elsewhere/.git",
        ["GIT_WORK_TREE"] = "/elsewhere",
    };

    [Fact]
    public void Only_path_home_and_the_config_home_pass_through()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: false, []);

        environment["PATH"].ShouldBe("/usr/bin");
        environment["HOME"].ShouldBe("/home/someone");
        environment["XDG_CONFIG_HOME"].ShouldBe("/home/someone/.config");
        environment.Keys.ShouldNotContain("GIT_DIR");
        environment.Keys.ShouldNotContain("GIT_WORK_TREE");
    }

    [Fact]
    public void The_fixed_variables_are_set_and_optional_locks_only_for_reads()
    {
        Dictionary<string, string> write = GitEnvironment.Build(Captured, readOnly: false, []);
        Dictionary<string, string> read = GitEnvironment.Build(Captured, readOnly: true, []);

        write["LC_ALL"].ShouldBe("C");
        write["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        write["GIT_NO_REPLACE_OBJECTS"].ShouldBe("1");
        write["GIT_EDITOR"].ShouldBe("true");
        write.Keys.ShouldNotContain("GIT_OPTIONAL_LOCKS");
        read["GIT_OPTIONAL_LOCKS"].ShouldBe("0");
    }

    [Fact]
    public void Every_override_pair_of_section_3_2_is_carried_in_order()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: true, []);

        Pairs(environment).ShouldBe(
        [
            ("core.hooksPath", "/dev/null"), ("core.fsmonitor", "false"), ("submodule.recurse", "false"), ("diff.ignoreSubmodules", "all"), ("gc.auto", "0"),
            ("maintenance.auto", "false"), ("protocol.allow", "never"), ("credential.helper", string.Empty),
        ]);
    }

    [Fact]
    public void A_local_filter_driver_is_emptied_and_not_required_even_with_odd_characters_in_its_name()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: false, ["e v=il"]);

        Pairs(environment).Skip(GitEnvironment.FixedPairs.Count).ShouldBe(
            [("filter.e v=il.smudge", string.Empty), ("filter.e v=il.clean", string.Empty), ("filter.e v=il.process", string.Empty), ("filter.e v=il.required", "false")]);
    }

    [Fact]
    public void The_scan_finds_local_and_worktree_drivers_and_leaves_global_ones()
    {
        ConfigFacts facts = GitConfigScan.Parse(Scan(
            ("global", "filter.lfs.clean\ngit-lfs clean -- %f"), ("local", "filter.Evil.smudge\n/x"), ("local", "filter.Evil.clean\n/x"),
            ("worktree", "filter.wt.process\n/y"), ("local", "core.bare\nfalse")));

        facts.LocalFilterDrivers.ShouldBe(["Evil", "wt"]);
        facts.CoreWorktreeSet.ShouldBeFalse();
        facts.HooksPath.ShouldBeNull();
    }

    [Fact]
    public void The_scan_sees_core_worktree_and_the_last_hooks_path()
    {
        ConfigFacts facts = GitConfigScan.Parse(Scan(("global", "core.hookspath\n~/hooks"), ("local", "core.worktree\n/w"), ("local", "core.hookspath\n.husky"), ("command", "core.hookspath\n/dev/null")));

        facts.CoreWorktreeSet.ShouldBeTrue();
        facts.HooksPath.ShouldBe(".husky");
    }

    [Theory]
    [InlineData(".husky", ".husky")]
    [InlineData("tools/hooks/", "tools/hooks")]
    [InlineData("/top/x/hooks", "x/hooks")]
    [InlineData("/elsewhere/hooks", null)]
    [InlineData("../hooks", null)]
    [InlineData(".", null)]
    [InlineData("~/hooks", null)]
    public void A_hooks_path_is_inside_the_tree_only_when_it_names_a_folder_under_the_top_level(string hooksPath, string? expected)
    {
        GitConfigScan.HooksInsideTree(hooksPath, "/top").ShouldBe(expected);
    }

    [Theory]
    [InlineData("git version 2.53.0", "2.53.0")]
    [InlineData("git version 2.35.2", "2.35.2")]
    [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
    [InlineData("git version 2.45.1.windows.1", "2.45.1")]
    [InlineData("git version 3.0", "3.0.0")]
    [InlineData("hub version 2.14.2", null)]
    [InlineData("", null)]
    public void The_version_is_read_from_what_git_prints(string line, string? expected)
    {
        GitRuntime.ParseVersion(line)?.ToString(3).ShouldBe(expected);
        (GitRuntime.ParseVersion(line) is null).ShouldBe(expected is null);
    }

    [Fact]
    public void The_floor_is_2_35_2()
    {
        GitRuntime.Floor.ShouldBe(new Version(2, 35, 2));
    }

    private static byte[] Scan(params (string Scope, string Entry)[] entries)
    {
        StringBuilder text = new();
        foreach ((string scope, string entry) in entries)
        {
            text.Append(scope).Append('\0').Append(entry).Append('\0');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static List<(string Key, string Value)> Pairs(Dictionary<string, string> environment)
    {
        int count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        return [.. Enumerable.Range(0, count).Select(index => (environment["GIT_CONFIG_KEY_" + index], environment["GIT_CONFIG_VALUE_" + index]))];
    }
}
