using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-2: the environment of <c>git credential fill</c>, as <see cref="GitEnvironment.Build"/> makes it. Only the empty
/// <c>credential.helper</c> pair goes; every protocol wall and <c>GIT_NO_LAZY_FETCH</c> stay; the session variables a helper needs pass,
/// the display ones only when the user pressed something, and the SSH agent never.
/// </summary>
public sealed class CredentialEnvironmentTests
{
    private static readonly Dictionary<string, string> Captured = new()
    {
        ["PATH"] = "/usr/bin:/bin",
        ["HOME"] = "/home/someone",
        ["SSH_AUTH_SOCK"] = "/run/user/1000/ssh-agent.sock",
        ["DISPLAY"] = ":0",
        ["WAYLAND_DISPLAY"] = "wayland-0",
        ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=/run/user/1000/bus",
        ["XDG_RUNTIME_DIR"] = "/run/user/1000",
    };

    private static List<KeyValuePair<string, string>> Pairs(IReadOnlyDictionary<string, string> environment) =>
        [.. Enumerable.Range(0, int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture))
            .Select(index => new KeyValuePair<string, string>(environment["GIT_CONFIG_KEY_" + index], environment["GIT_CONFIG_VALUE_" + index]))];

    [Fact]
    public void The_fill_drops_only_the_empty_credential_helper_pair()
    {
        List<KeyValuePair<string, string>> plain = Pairs(GitEnvironment.Build(Captured, readOnly: true, []));

        List<KeyValuePair<string, string>> fill = Pairs(GitEnvironment.Build(Captured, readOnly: true, [], credential: true));

        fill.ShouldBe([.. plain.Where(pair => pair.Key != "credential.helper")]);
        plain.ShouldContain(new KeyValuePair<string, string>("credential.helper", string.Empty));
    }

    [Fact]
    public void The_fill_keeps_no_lazy_fetch_and_no_terminal_prompt()
    {
        Dictionary<string, string> fill = GitEnvironment.Build(Captured, readOnly: true, [], credential: true);

        (fill["GIT_NO_LAZY_FETCH"], fill["GIT_TERMINAL_PROMPT"]).ShouldBe(("1", "0"));
    }

    [Fact]
    public void The_fill_passes_the_display_bus_and_runtime_folder_and_never_the_ssh_agent()
    {
        Dictionary<string, string> fill = GitEnvironment.Build(Captured, readOnly: true, [], credential: true);

        foreach (string name in (string[])["DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR"])
        {
            fill.ShouldContainKeyAndValue(name, Captured[name]);
        }

        fill.ShouldNotContainKey("SSH_AUTH_SOCK");
    }

    [Fact]
    public void A_quiet_fill_passes_nothing_that_reaches_the_users_session()
    {
        // Review of stream A1, Major 2: a keyring unlock over D-Bus draws a window, and libwayland finds $XDG_RUNTIME_DIR/wayland-0.
        Dictionary<string, string> fill = GitEnvironment.Build(Captured, readOnly: true, [], credential: true, quiet: true);

        fill.Keys.Intersect((string[])["DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR", "SSH_AUTH_SOCK"]).ShouldBeEmpty();
    }

    [Fact]
    public void A_quiet_fill_tells_git_credential_manager_never_to_ask()
    {
        GitEnvironment.Build(Captured, readOnly: true, [], credential: true, quiet: true).ShouldContainKeyAndValue("GCM_INTERACTIVE", "never");
        GitEnvironment.Build(Captured, readOnly: true, [], credential: true).ShouldNotContainKey("GCM_INTERACTIVE");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_fill_sets_askpass_empty_so_no_askpass_program_runs(bool quiet)
    {
        // Review of stream A1, Major 1: git reads GIT_ASKPASS before core.askPass and SSH_ASKPASS, and runs nothing for an empty one.
        GitEnvironment.Build(Captured, readOnly: true, [], credential: true, quiet: quiet).ShouldContainKeyAndValue("GIT_ASKPASS", string.Empty);
    }

    [Fact]
    public void The_push_and_every_other_call_are_as_they_were()
    {
        foreach (Dictionary<string, string> environment in (Dictionary<string, string>[])[GitEnvironment.Build(Captured, readOnly: false, [], network: true), GitEnvironment.Build(Captured, readOnly: true, [])])
        {
            environment.ShouldNotContainKey("GIT_ASKPASS");
            environment.ShouldNotContainKey("GCM_INTERACTIVE");
        }
    }

    [Fact]
    public void No_other_call_passes_a_session_variable()
    {
        Dictionary<string, string> plain = GitEnvironment.Build(Captured, readOnly: true, []);

        plain.Keys.Intersect(GitEnvironment.NetworkPassThroughNames).ShouldBeEmpty();
    }

    [Fact]
    public void The_fill_is_never_also_the_push_a_store_call_a_clone_or_the_users_hooks()
    {
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: true, [], credential: true, network: true));
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: true, [], store: new StoreCall(), credential: true));
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: true, [], isolatedHome: "/tmp/x", credential: true));
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: true, [], userHooks: true, credential: true));
    }

    [Fact]
    public void Quiet_is_only_the_fills()
    {
        Should.Throw<ArgumentException>(() => GitEnvironment.Build(Captured, readOnly: true, [], quiet: true));
    }
}
