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
        write.Keys.ShouldNotContain("GIT_GRAFT_FILE");
        write["GIT_EDITOR"].ShouldBe("true");
        write.Keys.ShouldNotContain("GIT_OPTIONAL_LOCKS");
        read["GIT_OPTIONAL_LOCKS"].ShouldBe("0");
    }

    [Fact]
    public void Only_a_call_that_reads_commits_reads_no_grafts_no_shallow_file_and_no_commit_graph()
    {
        // Someone who really uses grafts pushes and commits with them.
        Dictionary<string, string> reads = GitEnvironment.Build(Captured, readOnly: true, [], wholeHistory: true);

        reads["GIT_GRAFT_FILE"].ShouldBe("/dev/null/none", "a file that can't be: git reads no grafts, and doesn't warn of any");
        reads["GIT_SHALLOW_FILE"].ShouldBeEmpty();
        Pairs(reads).ShouldContain(("core.commitGraph", "false"));
    }

    [Fact]
    public void Every_override_pair_of_section_3_2_is_carried_in_order()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: true, []);

        Pairs(environment).ShouldBe(
        [
            ("core.hooksPath", "/dev/null"), ("core.fsmonitor", "false"), ("submodule.recurse", "false"), ("diff.ignoreSubmodules", "all"), ("gc.auto", "0"),
            ("maintenance.auto", "false"), ("protocol.allow", "never"), .. ProtocolPairs, ("credential.helper", string.Empty),
            ("worktree.useRelativePaths", "false"),
        ]);
    }

    /// <summary>Infosec over feature 0035, R-087: a user's own <c>protocol.&lt;name&gt;.allow</c> beats <c>protocol.allow</c>, so each is named.</summary>
    private static readonly (string, string)[] ProtocolPairs =
    [
        ("protocol.file.allow", "never"), ("protocol.git.allow", "never"), ("protocol.ssh.allow", "never"), ("protocol.http.allow", "never"),
        ("protocol.https.allow", "never"), ("protocol.ext.allow", "never"),
    ];

    [Fact]
    public void Every_call_but_the_push_names_each_protocol_never_and_no_lazy_fetch()
    {
        Dictionary<string, string> plain = GitEnvironment.Build(Captured, readOnly: true, []);
        Dictionary<string, string> store = GitEnvironment.Build(Captured, readOnly: false, [], new StoreCall());
        Dictionary<string, string> commit = GitEnvironment.Build(Captured, readOnly: false, [], userHooks: true);
        Dictionary<string, string> push = GitEnvironment.Build(Captured, readOnly: false, [], userHooks: true, network: true);

        foreach (Dictionary<string, string> environment in (Dictionary<string, string>[])[plain, store, commit])
        {
            ProtocolPairs.ShouldBeSubsetOf(Pairs(environment));
            environment["GIT_NO_LAZY_FETCH"].ShouldBe("1");
        }

        Pairs(push).ShouldNotContain(pair => pair.Key.StartsWith("protocol.", StringComparison.Ordinal));
        push.ShouldNotContainKey("GIT_NO_LAZY_FETCH");
    }

    [Fact]
    public void A_skills_clone_keeps_https_its_one_protocol_and_names_every_other_never()
    {
        Dictionary<string, string> clone = GitEnvironment.Build(Captured, readOnly: false, [], isolatedHome: "/data/clone-home");

        ProtocolPairs.Where(pair => pair.Item1 != "protocol.https.allow").ShouldBeSubsetOf(Pairs(clone));
        Pairs(clone).ShouldNotContain(pair => pair.Key == "protocol.https.allow");
        clone["GIT_NO_LAZY_FETCH"].ShouldBe("1");
    }

    [Fact]
    public void The_users_own_commit_keeps_every_override_but_the_hooks_path_and_neutralises_no_filter()
    {
        // Feature 0020, AC-6: the user's hooks, signing and filters apply; nothing else of section 3.2 changes.
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: false, [], userHooks: true);

        Pairs(environment).ShouldBe(
        [
            ("core.fsmonitor", "false"), ("submodule.recurse", "false"), ("diff.ignoreSubmodules", "all"), ("gc.auto", "0"),
            ("maintenance.auto", "false"), ("protocol.allow", "never"), .. ProtocolPairs, ("credential.helper", string.Empty),
            ("worktree.useRelativePaths", "false"),
        ]);
        environment.Keys.ShouldNotContain("GIT_CONFIG_GLOBAL");
        environment.Keys.ShouldNotContain("GIT_CONFIG_NOSYSTEM");
    }

    [Fact]
    public void Only_the_users_own_commit_may_run_their_hooks() =>
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: false, [], new StoreCall(), userHooks: true));

    [Fact]
    public void A_store_call_adds_its_pairs_after_the_fixed_ones_and_no_system_attributes()
    {
        Dictionary<string, string> capture = GitEnvironment.Build(Captured, readOnly: false, ["lfs"], new StoreCall(IndexFile: "/data/snapshots/t1/index"));
        Dictionary<string, string> diff = GitEnvironment.Build(Captured, readOnly: true, [], new StoreCall(Diff: true));
        Dictionary<string, string> commit = GitEnvironment.Build(Captured, readOnly: false, [], new StoreCall(CommitDate: "@1700000000 +0000"));
        Dictionary<string, string> plain = GitEnvironment.Build(Captured, readOnly: false, []);
        (string, string)[] store =
        [
            ("core.splitIndex", "false"), ("core.untrackedCache", "false"), ("core.autocrlf", "false"), ("core.safecrlf", "false"), ("core.attributesFile", "/dev/null"),
            ("core.logAllRefUpdates", "false"), ("commit.gpgSign", "false"), ("i18n.commitEncoding", "UTF-8"),
        ];

        // Section 3.2's table, in order; the filter drivers of every scope after them.
        Pairs(capture).Take(GitEnvironment.FixedPairs.Count).ShouldBe(Pairs(plain));
        Pairs(capture).Skip(GitEnvironment.FixedPairs.Count).ShouldBe(
            [.. store, ("filter.lfs.smudge", string.Empty), ("filter.lfs.clean", string.Empty), ("filter.lfs.process", string.Empty), ("filter.lfs.required", "false")]);
        Pairs(diff).Skip(GitEnvironment.FixedPairs.Count).ShouldBe([.. store, ("core.bigFileThreshold", "1m")]);
        Pairs(commit).Skip(GitEnvironment.FixedPairs.Count).ShouldBe(store);

        capture["GIT_INDEX_FILE"].ShouldBe("/data/snapshots/t1/index");
        capture["GIT_ATTR_NOSYSTEM"].ShouldBe("1");
        diff["GIT_ATTR_NOSYSTEM"].ShouldBe("1");
        diff.Keys.ShouldNotContain("GIT_INDEX_FILE");
        commit["GIT_AUTHOR_DATE"].ShouldBe("@1700000000 +0000");
        commit["GIT_COMMITTER_DATE"].ShouldBe("@1700000000 +0000");
        capture.Keys.ShouldNotContain("GIT_AUTHOR_DATE");

        // A call that is not on a store carries none of it.
        foreach (string name in (string[])["GIT_INDEX_FILE", "GIT_ATTR_NOSYSTEM", "GIT_AUTHOR_DATE", "GIT_COMMITTER_DATE"])
        {
            plain.Keys.ShouldNotContain(name);
        }
    }

    [Fact]
    public void The_scan_lists_the_filter_drivers_of_every_scope_and_the_object_format()
    {
        ConfigFacts facts = GitConfigScan.Parse(Scan(
            ("system", "filter.sys.clean\n/s"), ("global", "filter.lfs.clean\ngit-lfs clean -- %f"), ("global", "filter.lfs.smudge\ngit-lfs smudge -- %f"),
            ("local", "filter.Evil.process\n/x"), ("local", "extensions.objectformat\nsha256"), ("global", "extensions.objectformat\nmd5")));

        facts.AllFilterDrivers.ShouldBe(["sys", "lfs", "Evil"]);
        facts.LocalFilterDrivers.ShouldBe(["Evil"]);
        facts.ObjectFormat.ShouldBe("sha256");
        GitConfigScan.Parse(Scan(("local", "core.bare\ntrue"))).ObjectFormat.ShouldBe("sha1");
        GitConfigScan.Parse(Scan(("local", "core.bare\ntrue"))).AllFilterDrivers.ShouldBeEmpty();
    }

    [Fact]
    public void The_scan_takes_the_users_ignore_file_from_their_own_or_the_systems_scope_and_never_from_a_repositorys()
    {
        // Infosec F-4: the later of the two wins, as git reads them; what a repository's own scope says is not the user's.
        GitConfigScan.Parse(Scan(("system", "core.excludesfile\n/etc/ignore"), ("global", "core.excludesFile\n~/mine"), ("local", "core.excludesfile\n/planted"), ("worktree", "core.excludesfile\n/planted")))
            .UserExcludesFile.ShouldBe("~/mine");
        GitConfigScan.Parse(Scan(("system", "core.excludesfile\n/etc/ignore"), ("local", "core.bare\ntrue"))).UserExcludesFile.ShouldBe("/etc/ignore");
        GitConfigScan.Parse(Scan(("local", "core.excludesfile\n/planted"), ("command", "core.excludesfile\n/pair"))).UserExcludesFile.ShouldBeNull();
    }

    [Fact]
    public void A_store_call_reads_no_configuration_file_but_the_stores_and_carries_the_users_ignore_file_as_a_pair()
    {
        Dictionary<string, string> withFile = GitEnvironment.Build(Captured, readOnly: true, [], new StoreCall(ExcludesFile: "~/mine"));
        Dictionary<string, string> without = GitEnvironment.Build(Captured, readOnly: true, [], new StoreCall());
        Dictionary<string, string> notAStore = GitEnvironment.Build(Captured, readOnly: true, []);

        (withFile["GIT_CONFIG_GLOBAL"], withFile["GIT_CONFIG_NOSYSTEM"]).ShouldBe(("/dev/null", "1"));
        Pairs(withFile).ShouldContain(("core.excludesFile", "~/mine"));
        Pairs(without).ShouldNotContain(pair => pair.Key == "core.excludesFile");
        notAStore.ShouldNotContainKey("GIT_CONFIG_GLOBAL");
        notAStore.ShouldNotContainKey("GIT_CONFIG_NOSYSTEM");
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
    [InlineData("~/hooks", null)]
    [InlineData(".", ".")]
    [InlineData("./", ".")]
    [InlineData("/top", ".")]
    [InlineData("/top/", ".")]
    [InlineData("x/..", ".")]
    // Git finds these elsewhere than below the top, so no folder there is said to be the hooks'.
    [InlineData("~ada/hooks", null)]
    [InlineData("%(prefix)/hooks", null)]
    [InlineData(":(optional).husky", null)]
    public void A_hooks_path_is_inside_the_tree_only_when_it_names_a_folder_under_the_top_level_and_the_root_is_the_whole_tree(string hooksPath, string? expected)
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
