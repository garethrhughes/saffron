using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// A repository root that is, or holds, the home folder is never shown to a command as "the rest of the work tree": a home
/// folder kept as a git work tree (a dotfiles repository) with a project inside it that has no repository of its own. The
/// home folder here is one made for the test under the rig's root, never the user's. Skipped where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class HomeRepositoryProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();

    public HomeRepositoryProbeTests()
    {
        Home = Path.Combine(_rig.Root, "home");
        Project = Path.Combine(Home, "proj");
        Directory.CreateDirectory(Path.Combine(Home, ".ssh"));
        Directory.CreateDirectory(Project);
        File.WriteAllText(Path.Combine(Home, ".ssh", "id_probe"), "sshcanary\n");
        File.WriteAllText(Path.Combine(Home, ".bashrc"), "rccanary\n");
        File.WriteAllText(Path.Combine(Project, "own.txt"), "projectcanary\n");
        SandboxRig.Git(Home, "init", "-q");
        SandboxRig.Git(Home, "add", ".bashrc", "proj/own.txt");
        SandboxRig.Git(Home, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "dotfiles");
    }

    private string Home { get; }

    private string Project { get; }

    public void Dispose() => _rig.Dispose();

    /// <summary>A My checkout thread of the project: its repository is the home folder's, so the work tree's root is home.</summary>
    private Task<CommandResult> ShAsync(string command)
    {
        string gitDir = Path.Combine(Home, ".git");
        SandboxPolicy policy = CommandPolicy.For(Project, [gitDir], Home, _rig.Data, gitDir, Home);
        return _rig.Runner.RunAsync(policy, command, Project, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_file_elsewhere_in_a_home_folder_that_is_the_repository_root_cannot_be_read()
    {
        CommandResult result = await ShAsync($"cat '{Path.Combine(Home, ".ssh", "id_probe")}' 2>/dev/null; cat '{Path.Combine(Home, ".bashrc")}' 2>/dev/null; echo end");

        result.Kept.ShouldNotContain("sshcanary");
        result.Kept.ShouldNotContain("rccanary");
        result.Kept.ShouldContain("end");
    }

    [Fact]
    public async Task The_sandbox_narrows_a_policy_that_shows_the_home_folder_around_on_its_own()
    {
        // A policy Core no longer builds: the sandbox does not rely on Core to leave the home folder out.
        string gitDir = Path.Combine(Home, ".git");
        SandboxPolicy policy = CommandPolicy.For(Project, [gitDir], Home, _rig.Data, gitDir, Home) with { ReadOnlyAround = [Home] };

        CommandResult result = await _rig.Runner.RunAsync(
            policy,
            $"cat '{Path.Combine(Home, ".ssh", "id_probe")}' 2>/dev/null; cat '{Path.Combine(Home, ".bashrc")}' 2>/dev/null; cat own.txt",
            Project,
            TimeSpan.FromSeconds(60),
            live: null,
            TestContext.Current.CancellationToken);

        // ~/.ssh is laid over by the deny list anyway; ~/.bashrc is not on it, so only leaving the home folder out hides it.
        result.Kept.ShouldNotContain("sshcanary");
        result.Kept.ShouldNotContain("rccanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task The_settings_of_a_repository_that_is_not_shown_are_not_laid_where_it_would_be()
    {
        // ADR 0081: laying them would make the repository's path in the empty folder that stands for home.
        string gitDir = Path.Combine(Home, ".git");
        SandboxPolicy policy = CommandPolicy.HidingRepositoryConfig(CommandPolicy.For(Project, [gitDir], Home, _rig.Data, gitDir, Home), gitDir);

        CommandResult result = await _rig.Runner.RunAsync(
            policy, $"ls -A '{Home}'", Project, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldBe("proj\n");
    }

    [Fact]
    public async Task A_project_in_a_home_folder_kept_as_a_repository_has_no_repository_in_its_commands()
    {
        CommandResult result = await ShAsync("git status --short 2>&1; echo end");

        result.Kept.ShouldNotContain(".bashrc");
        result.Kept.ShouldNotContain("own.txt");
        result.Kept.ShouldContain("end");
    }

    [Fact]
    public async Task The_projects_own_files_still_read_in_a_home_folder_that_is_the_repository_root()
    {
        CommandResult result = await ShAsync("cat own.txt");

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("projectcanary");
    }
}
