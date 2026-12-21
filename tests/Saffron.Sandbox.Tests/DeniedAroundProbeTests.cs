using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The rest of a work tree is never shown when it is, holds or sits inside a folder on the deny list or a provider runtime's
/// own folder, by its path or the path it resolves to; nor is a repository whose root is or holds the home folder shown
/// through its git folder. The home folder here is one made for the test under the rig's root, never the user's. Skipped
/// where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class DeniedAroundProbeTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);
    private readonly SandboxRig _rig = new();

    public DeniedAroundProbeTests()
    {
        Home = Path.Combine(_rig.Root, "home");
        Directory.CreateDirectory(Home);
    }

    private string Home { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => _rig.Dispose();

    /// <summary>A repository at <paramref name="root"/>, its project <paramref name="project"/> holding <c>own.txt</c>.</summary>
    private static void Repository(string root, string project)
    {
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "own.txt"), "projectcanary\n");
        SandboxRig.Git(root, "init", "-q");
    }

    private Task<CommandResult> RunAsync(SandboxPolicy policy, string command) =>
        _rig.Runner.RunAsync(policy, command, policy.WorkingDirectory, Wait, live: null, TestContext.Current.CancellationToken);

    /// <summary>The policy a My checkout thread of <paramref name="project"/> gets, its repository's root <paramref name="root"/>, as Core built it before it knew the deny list.</summary>
    private SandboxPolicy Checkout(string project, string root, IReadOnlyList<string>? runtimeFolders = null)
    {
        string gitDir = Path.Combine(root, ".git");
        return CommandPolicy.For(project, [gitDir], Home, _rig.Data, gitDir, root, [], runtimeFolders);
    }

    [Fact]
    public async Task A_repository_root_that_is_a_denied_folder_is_not_shown_around_its_project()
    {
        Repository(In(".config"), In(".config/app"));
        File.WriteAllText(In(".config/secret.txt"), "configcanary\n");

        CommandResult result = await RunAsync(Checkout(In(".config/app"), In(".config")), $"cat '{In(".config/secret.txt")}' 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("configcanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task A_denied_folder_linked_between_the_repository_root_and_the_project_is_not_shown()
    {
        // ~/.config -> ~/dotfiles/config; the repository is ~/dotfiles; the project ~/.config/app. (Outside home the read-only
        // root shows any folder anyway: R-054.)
        string dotfiles = In("dotfiles");
        Repository(dotfiles, Path.Combine(dotfiles, "config", "app"));
        File.WriteAllText(Path.Combine(dotfiles, "config", "secret.txt"), "configcanary\n");
        Directory.CreateSymbolicLink(In(".config"), Path.Combine(dotfiles, "config"));

        CommandResult result = await RunAsync(
            Checkout(Path.Combine(dotfiles, "config", "app"), dotfiles), $"cat '{Path.Combine(dotfiles, "config", "secret.txt")}' 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("configcanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task A_runtimes_own_folder_linked_into_the_repository_root_is_not_shown_with_no_toolchains_listed()
    {
        string repo = In("repo");
        Repository(repo, Path.Combine(repo, "sub"));
        Directory.CreateDirectory(Path.Combine(repo, "login"));
        File.WriteAllText(Path.Combine(repo, "login", "token"), "logincanary\n");
        Directory.CreateSymbolicLink(In(".runtime-login"), Path.Combine(repo, "login"));

        CommandResult result = await RunAsync(
            Checkout(Path.Combine(repo, "sub"), repo, [In(".runtime-login")]), $"cat '{Path.Combine(repo, "login", "token")}' 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("logincanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task A_runtimes_own_folder_inside_the_working_folder_is_laid_over_with_no_toolchains_listed()
    {
        string project = Path.Combine(_rig.Root, "project");
        Directory.CreateDirectory(Path.Combine(project, "login"));
        File.WriteAllText(Path.Combine(project, "login", "token"), "logincanary\n");
        File.WriteAllText(Path.Combine(project, "own.txt"), "projectcanary\n");
        Directory.CreateSymbolicLink(In(".runtime-login"), Path.Combine(project, "login"));
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null, [], [In(".runtime-login")]);

        CommandResult result = await RunAsync(policy, "cat login/token 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("logincanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task A_home_folder_repositorys_git_folder_is_not_shown_to_its_projects_commands()
    {
        Repository(Home, In("proj"));
        File.WriteAllText(In(".bashrc"), "rccanary\n");
        SandboxRig.Git(Home, "add", ".bashrc");
        SandboxRig.Git(Home, "-c", "user.name=probe", "-c", "user.email=probe@invalid", "commit", "-qm", "dotfiles");
        SandboxRig.Git(Home, "remote", "add", "origin", "https://user:tokencanary@example.invalid/dotfiles.git");

        CommandResult result = await RunAsync(
            Checkout(In("proj"), Home), $"git show HEAD:.bashrc 2>/dev/null; cat '{In(".git/config")}' 2>/dev/null; git log --oneline 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("rccanary");
        result.Kept.ShouldNotContain("tokencanary");
        result.Kept.ShouldNotContain("dotfiles\n");
        result.Kept.ShouldContain("projectcanary");
    }

    /// <summary>A project at <c>~/.local</c> holding a keyring under <c>share/keyrings</c>, a denied folder laid over in it.</summary>
    private SandboxPolicy KeyringProject()
    {
        string project = In(".local");
        Directory.CreateDirectory(Path.Combine(project, "share", "keyrings"));
        File.WriteAllText(Path.Combine(project, "share", "keyrings", "login.keyring"), "keyringcanary\n");
        return CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);
    }

    /// <summary>A renamed parent can't uncover a mask in the working folder for a later command.</summary>
    [Fact]
    public async Task A_folder_above_a_mask_in_the_working_folder_cannot_be_renamed_to_uncover_it()
    {
        SandboxPolicy policy = KeyringProject();

        CommandResult first = await RunAsync(policy, "cat share/keyrings/login.keyring 2>/dev/null; mv share moved 2>/dev/null && echo renamed; echo end");
        CommandResult second = await RunAsync(policy, "cat share/keyrings/login.keyring moved/keyrings/login.keyring 2>/dev/null; echo end");

        first.Kept.ShouldNotContain("keyringcanary");
        first.Kept.ShouldNotContain("renamed");
        second.Kept.ShouldNotContain("keyringcanary");
        File.Exists(In(".local/share/keyrings/login.keyring")).ShouldBeTrue();
    }

    /// <summary>
    /// A removed parent can't uncover a mask in the working folder, nor take what it covers with it. The mask alone stops
    /// <c>rm -rf share</c> (its mount point stays); moving the parent aside first is what only the parent's own bind stops.
    /// </summary>
    [Fact]
    public async Task A_folder_above_a_mask_in_the_working_folder_cannot_be_removed()
    {
        SandboxPolicy policy = KeyringProject();

        CommandResult first = await RunAsync(policy, "mv share old 2>/dev/null; rm -rf old share 2>/dev/null; test -d share && echo still-there");
        CommandResult second = await RunAsync(policy, "cat share/keyrings/login.keyring old/keyrings/login.keyring 2>/dev/null; echo end");

        first.Kept.ShouldContain("still-there");
        second.Kept.ShouldNotContain("keyringcanary");
        File.Exists(In(".local/share/keyrings/login.keyring")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_folder_above_a_mask_in_the_working_folder_can_still_be_written()
    {
        SandboxPolicy policy = KeyringProject();

        CommandResult result = await RunAsync(policy, "echo written > share/new.txt && mkdir share/sub && rm share/new.txt && touch share/sub/x && echo writes-ok");

        result.Kept.ShouldContain("writes-ok");
        File.Exists(In(".local/share/sub/x")).ShouldBeTrue();
    }

    /// <summary>A denied entry in home that links to a folder outside it: its target is laid over, not shown by the read-only root.</summary>
    [Fact]
    public async Task A_denied_folder_that_links_outside_the_home_folder_is_laid_over_at_its_target()
    {
        string persisted = Path.Combine(_rig.Root, "persist", "ssh");
        Directory.CreateDirectory(persisted);
        File.WriteAllText(Path.Combine(persisted, "id_probe"), "sshcanary\n");
        Directory.CreateSymbolicLink(In(".ssh"), persisted);
        string project = In("proj");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "own.txt"), "projectcanary\n");
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);

        CommandResult result = await RunAsync(policy, $"cat '{Path.Combine(persisted, "id_probe")}' 2>/dev/null; cat own.txt");

        result.Kept.ShouldNotContain("sshcanary");
        result.Kept.ShouldContain("projectcanary");
    }

    /// <summary>What was laid over outside every hidden folder is logged as a count, never a path, so a command it breaks can be traced.</summary>
    [Fact]
    public async Task Targets_laid_over_outside_the_hidden_folders_are_logged_as_a_count()
    {
        string persisted = Path.Combine(_rig.Root, "persist", "pki");
        Directory.CreateDirectory(persisted);
        Directory.CreateSymbolicLink(In(".pki"), persisted);
        string project = In("proj");
        Directory.CreateDirectory(project);
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);
        CapturingLogger<LinuxCommandSandbox> logger = new();
        CommandRunner runner = new(new LinuxCommandSandbox(logger, TestRunner.Sources(HostSocketSources.System)), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        await runner.RunAsync(policy, "echo end", project, Wait, live: null, TestContext.Current.CancellationToken);

        logger.Entries.Where(entry => entry.Id.Id == 7002).Select(entry => entry.Message)
            .ShouldBe(["Denied or masked targets laid over outside the hidden folders: 1"]);
    }

    /// <summary>A masked file in home that links to one outside it: its target reads empty.</summary>
    [Fact]
    public async Task A_masked_file_that_links_outside_the_home_folder_reads_empty_at_its_target()
    {
        string persisted = Path.Combine(_rig.Root, "persist", "cargo-credentials.toml");
        Directory.CreateDirectory(Path.GetDirectoryName(persisted)!);
        File.WriteAllText(persisted, "cargocanary\n");
        Directory.CreateDirectory(In(".cargo"));
        File.CreateSymbolicLink(In(".cargo/credentials.toml"), persisted);
        string project = In("proj");
        Directory.CreateDirectory(project);
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);

        CommandResult result = await RunAsync(policy, $"cat '{persisted}'; echo end");

        result.Kept.ShouldNotContain("cargocanary");
        result.Kept.ShouldContain("end");
    }

    /// <summary>A denied folder whose path in the working folder passes through a link there: the command is refused, not run.</summary>
    [Fact]
    public async Task A_denied_folder_reached_through_a_link_in_the_working_folder_refuses_the_command()
    {
        string project = In(".local");
        Directory.CreateDirectory(Path.Combine(project, "a", "b", "keyrings"));
        File.WriteAllText(Path.Combine(project, "a", "b", "keyrings", "login.keyring"), "keyringcanary\n");
        Directory.CreateSymbolicLink(Path.Combine(project, "share"), Path.Combine(project, "a", "b"));
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);

        CommandResult result = await RunAsync(policy, "cat a/b/keyrings/login.keyring share/keyrings/login.keyring 2>/dev/null; echo ran");

        result.SandboxFailure.ShouldBe(SandboxReasons.ProtectedPathUnsafe);
        result.Kept.ShouldNotContain("keyringcanary");
    }

    /// <summary>A masked file whose own path in the working folder is a link there: the command is refused.</summary>
    [Fact]
    public async Task A_masked_file_that_is_a_link_in_the_working_folder_refuses_the_command()
    {
        string project = In(".cargo");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "kept.toml"), "cargocanary\n");
        File.CreateSymbolicLink(Path.Combine(project, "credentials.toml"), Path.Combine(project, "kept.toml"));
        SandboxPolicy policy = CommandPolicy.For(project, [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);

        CommandResult result = await RunAsync(policy, "echo ran");

        result.SandboxFailure.ShouldBe(SandboxReasons.ProtectedPathUnsafe);
    }
}
