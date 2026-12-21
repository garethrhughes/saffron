using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0035, AC-6 and AC-7: the push's argument list, exactly, and that no name or switch can make it forced, mirrored, a
/// tag push or a deletion; and the environment of the one call that has the network.
/// </summary>
public sealed class PushArgumentsTests
{
    private const string Worktree = "/home/someone/.local/share/saffron/worktrees/p1/t1";
    private const string Admin = "/home/someone/project/.git/worktrees/t1";

    private static readonly string[] Forbidden = ["--force", "-f", "--force-with-lease", "--force-if-includes", "--mirror", "--all", "--branches", "--tags", "--delete", "-d", "--prune", "--follow-tags"];

    [Fact]
    public void A_first_push_without_hooks_sets_the_upstream_and_skips_verification()
    {
        GitCommands.Push(Admin, Worktree, "origin", "saffron/tidy-0193a6", "saffron/tidy-0193a6", runHooks: false, setUpstream: true).ShouldBe(
        [
            "--no-pager", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "push", "--porcelain", "--no-recurse-submodules", "--no-follow-tags",
            "--no-verify", "--set-upstream", "--end-of-options", "origin", "refs/heads/saffron/tidy-0193a6:refs/heads/saffron/tidy-0193a6",
        ]);
    }

    [Fact]
    public void A_push_with_hooks_to_an_existing_upstream_carries_neither_switch()
    {
        GitCommands.Push(Admin, Worktree, "upstream", "feature/x", "main", runHooks: true, setUpstream: false).ShouldBe(
        [
            "--no-pager", "-C", Worktree, "--git-dir=" + Admin, "--work-tree=" + Worktree, "push", "--porcelain", "--no-recurse-submodules", "--no-follow-tags",
            "--end-of-options", "upstream", "refs/heads/feature/x:refs/heads/main",
        ]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void No_combination_of_switches_forces_or_widens_the_push(bool runHooks, bool setUpstream)
    {
        IReadOnlyList<string> arguments = GitCommands.Push(Admin, Worktree, "origin", "main", "main", runHooks, setUpstream);

        arguments.ShouldNotContain(argument => Forbidden.Contains(argument), "no forcing, mirroring, tag or deletion switch");
        arguments.Count(argument => argument.Contains(':', StringComparison.Ordinal)).ShouldBe(1, "one explicit refspec");
        arguments[^1].ShouldStartWith("refs/heads/");
        arguments[^1].ShouldNotStartWith("+");
    }

    [Theory]
    [InlineData("+main")]
    [InlineData("-f")]
    [InlineData("--force")]
    [InlineData("--force-with-lease")]
    [InlineData("--mirror")]
    [InlineData("main:other")]
    [InlineData(":main")]
    [InlineData("main:")]
    [InlineData("")]
    [InlineData("a..b")]
    [InlineData("refs/heads/x:")]
    [InlineData("x y")]
    [InlineData("x\nmain")]
    [InlineData("x^")]
    [InlineData("x~1")]
    [InlineData("*")]
    [InlineData("@")]
    [InlineData("x.lock")]
    [InlineData("x/")]
    [InlineData("x@{1}")]
    public void A_hostile_name_in_any_place_is_refused_before_an_argument_is_built(string name)
    {
        Should.Throw<ArgumentException>(() => GitCommands.Push(Admin, Worktree, name, "main", "main", runHooks: false, setUpstream: false));
        Should.Throw<ArgumentException>(() => GitCommands.Push(Admin, Worktree, "origin", name, "main", runHooks: false, setUpstream: false));
        Should.Throw<ArgumentException>(() => GitCommands.Push(Admin, Worktree, "origin", "main", name, runHooks: false, setUpstream: false));
    }

    [Fact]
    public void A_ref_is_read_quietly_with_its_name_after_the_end_of_options()
    {
        GitCommands.RefCommit(Admin, "refs/remotes/origin/main").ShouldBe(
            ["--no-pager", "--git-dir=" + Admin, "rev-parse", "--verify", "-q", "--end-of-options", "refs/remotes/origin/main^{commit}"]);
    }

    private static readonly Dictionary<string, string> Captured = new()
    {
        ["PATH"] = "/usr/bin",
        ["HOME"] = "/home/someone",
        ["XDG_CONFIG_HOME"] = "/home/someone/.config",
        ["SSH_AUTH_SOCK"] = "/run/user/1000/ssh-agent.socket",
        ["DISPLAY"] = ":0",
        ["WAYLAND_DISPLAY"] = "wayland-0",
        ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/run/user/1000/bus",
        ["XDG_RUNTIME_DIR"] = "/run/user/1000",
        ["GIT_DIR"] = "/elsewhere/.git",
        ["GIT_ASKPASS"] = "/elsewhere/askpass",
    };

    [Fact]
    public void The_heads_capture_the_network_names_as_well_as_paths_and_homes()
    {
        GitEnvironment.CapturedNames.ShouldBe(
            ["PATH", "HOME", "XDG_CONFIG_HOME", "SSH_AUTH_SOCK", "DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR"]);
    }

    [Fact]
    public void Every_call_but_the_push_keeps_both_walls_and_none_of_the_session_variables()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: false, []);

        Pairs(environment).ShouldContain(new KeyValuePair<string, string>("protocol.allow", "never"));
        Pairs(environment).ShouldContain(new KeyValuePair<string, string>("credential.helper", string.Empty));
        environment.Keys.ShouldBe(environment.Keys.Where(name => !GitEnvironment.NetworkPassThroughNames.Contains(name)));
    }

    [Fact]
    public void The_push_drops_both_walls_and_passes_the_session_variables_through()
    {
        Dictionary<string, string> environment = GitEnvironment.Build(Captured, readOnly: false, [], network: true);

        Pairs(environment).Select(pair => pair.Key).ShouldNotContain("protocol.allow");
        Pairs(environment).Select(pair => pair.Key).ShouldNotContain("credential.helper");
        foreach (string name in GitEnvironment.NetworkPassThroughNames)
        {
            environment[name].ShouldBe(Captured[name]);
        }

        environment["GIT_TERMINAL_PROMPT"].ShouldBe("0");
        environment.Keys.ShouldNotContain("GIT_DIR");
        environment.Keys.ShouldNotContain("GIT_ASKPASS");
        Pairs(environment).ShouldContain(new KeyValuePair<string, string>(GitEnvironment.HooksPathKey, "/dev/null"));
    }

    [Fact]
    public void The_push_with_the_users_hooks_drops_the_hooks_path_too()
    {
        Pairs(GitEnvironment.Build(Captured, readOnly: false, [], userHooks: true, network: true)).Select(pair => pair.Key).ShouldNotContain(GitEnvironment.HooksPathKey);
    }

    [Fact]
    public void Only_a_call_in_the_users_repository_may_have_the_network()
    {
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: false, [], store: new StoreCall(), network: true));
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: false, [], isolatedHome: "/tmp/h", network: true));
    }

    private static IReadOnlyList<KeyValuePair<string, string>> Pairs(Dictionary<string, string> environment)
    {
        int count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        return [.. Enumerable.Range(0, count).Select(index => new KeyValuePair<string, string>(environment["GIT_CONFIG_KEY_" + index], environment["GIT_CONFIG_VALUE_" + index]))];
    }
}
