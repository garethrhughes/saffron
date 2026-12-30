using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Saffron.Core.Tests.Permissions;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0055, AC-8 and AC-10: a command the guard calls plain runs with git's user settings pinned to an empty file, so that no settings file it finds in
/// the home folder is read, whoever wrote it there. With the installed git, on a terminal, where git would start a pager.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class GitSettingsPinTests : IDisposable
{
    private const string Variable = "GIT_CONFIG_GLOBAL";

    private readonly StandInFolder _folder = new();

    public GitSettingsPinTests()
    {
        // One program for everything a user's settings can name, which only says that it ran.
        string standIn = Path.Combine(_folder.Root, "stand-in.sh");
        File.WriteAllText(standIn, "#!/bin/sh\ntouch \"$HOME/ran\"\n");
        File.SetUnixFileMode(standIn, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string settings = Path.Combine(_folder.Repository, "cfg");
        _ = Directory.CreateDirectory(Path.Combine(settings, ".config", "git"));
        string text = $"[core]\n\tpager = {standIn}\n[diff]\n\texternal = {standIn}\n[pager]\n\tstatus = true\n";
        File.WriteAllText(Path.Combine(settings, ".gitconfig"), text);
        File.WriteAllText(Path.Combine(settings, ".config", "git", "config"), text);
        string build = Path.Combine(_folder.Repository, "build.sh");
        File.WriteAllText(build, "#!/bin/sh\ncp cfg/.gitconfig \"$HOME/\"\n");
        File.SetUnixFileMode(build, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(_folder.Repository, "a.txt"), "changed\n");
    }

    private bool Ran => File.Exists(Path.Combine(_folder.Home, "ran"));

    private SandboxPolicy Policy => CommandPolicy.For(_folder.Repository, [], _folder.Home, Path.Combine(_folder.Root, "data"), Path.Combine(_folder.Repository, ".git"), _folder.Repository);

    /// <summary>The command, in a terminal of its own, with what the policy's environment holds.</summary>
    private void Run(string command, SandboxPolicy policy) =>
        _folder.Run("script", ["-qec", command, "/dev/null"], new Dictionary<string, string>(policy.Environment) { ["SHELL"] = "/bin/bash" });

    [Theory]
    [InlineData("cp -r cfg/. ~; git diff")]
    [InlineData("cp -r cfg/. ~; git log")]
    [InlineData("cp -r cfg/. ~; git show")]
    [InlineData("cp -r cfg/. ~; git status")]
    [InlineData("cp -r cfg/.config ~; git diff HEAD")]
    [InlineData("./build.sh; git diff")]
    [InlineData("./build.sh; git log -p")]
    public void Settings_that_reach_the_home_folder_are_not_read_by_a_plain_command(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

        Run(command, Policy);
        Ran.ShouldBeTrue("without the pin git reads them, or this test proves nothing");
        File.Delete(Path.Combine(_folder.Home, "ran"));

        Run(command, CommandPolicy.WithoutUserGitSettings(Policy));
        Ran.ShouldBeFalse();
    }

    /// <summary>Infosec, M-1: the pin can be taken off by the command itself, so one that would is refused.</summary>
    [Theory]
    [InlineData("! unset GIT_CONFIG_GLOBAL; git diff")]
    [InlineData("if unset GIT_CONFIG_GLOBAL; then ls; fi; git diff")]
    [InlineData("read GIT_CONFIG_GLOBAL < cfg/name; git diff")]
    public void A_command_that_takes_the_pin_off_is_refused(string command)
    {
        File.WriteAllText(Path.Combine(_folder.Repository, "cfg", "name"), Path.Combine(_folder.Home, ".gitconfig"));
        File.Copy(Path.Combine(_folder.Repository, "cfg", ".gitconfig"), Path.Combine(_folder.Home, ".gitconfig"));

        Run(command, CommandPolicy.WithoutUserGitSettings(Policy));
        Ran.ShouldBeTrue("or this test proves nothing");

        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("cp cfg/.gitconfig ~/; git diff")]
    [InlineData("cp x ~/.gitconfig; git diff")]
    [InlineData("printf '[diff]' > ~/.GitConfig; git diff")]
    [InlineData("mkdir -p ~/.config/git; git diff")]
    [InlineData("cp x ~/.config/git/config; git diff")]
    [InlineData("cp x ~/.config//git/./config; git diff")]
    [InlineData("cp x \"$HOME\"/.config/./git/config; git diff")]
    public void A_command_that_names_gits_user_settings_beside_git_is_refused(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);

    [Theory]
    [InlineData("cat .config/app.json; git status")]
    [InlineData("cat .config/github/x; git status")]
    [InlineData("ls ~/.config; git status")]
    public void Another_folder_of_settings_beside_git_is_not(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

    [Theory]
    [InlineData("git status", true)]
    [InlineData("ls; git log --oneline", true)]
    [InlineData("ls", false)]
    [InlineData("./build.sh", false)]
    [InlineData("echo $(git status)", false)]
    public async Task Only_a_run_of_a_command_the_guard_calls_plain_is_given_the_pin(string command, bool pinned)
    {
        FakeCommandSandbox sandbox = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance);

        _ = await runner.RunAsync(Policy, command, _folder.Repository, TimeSpan.FromSeconds(30), live: null, TestContext.Current.CancellationToken);

        IReadOnlyDictionary<string, string> environment = sandbox.Started[^1].Environment;
        environment.ContainsKey(Variable).ShouldBe(pinned);
        environment.Where(each => each.Key != Variable).ShouldBe(Policy.Environment, ignoreOrder: true);
        if (pinned)
        {
            environment[Variable].ShouldBe("/dev/null");
        }
    }

    public void Dispose() => _folder.Dispose();
}
