using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The deny list and the masks hold over every folder a command is shown, not only the toolchain folders: the rest of a
/// work tree and the working folder that hold a credential file or a denied folder have it laid over with an empty one,
/// after every bind. The home folder here is one made for the test under the rig's root, never the user's. Skipped where
/// there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class ShownFolderMaskProbeTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);
    private readonly SandboxRig _rig = new();

    public ShownFolderMaskProbeTests()
    {
        Home = Path.Combine(_rig.Root, "home");
        Directory.CreateDirectory(Home);
    }

    private string Home { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => _rig.Dispose();

    /// <summary>A repository at <paramref name="root"/> with a project in its subfolder <c>proj</c> that holds <c>own.txt</c>.</summary>
    private static void Repository(string root)
    {
        string project = Path.Combine(root, "proj");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "own.txt"), "projectcanary\n");
        SandboxRig.Git(root, "init", "-q");
    }

    private Task<CommandResult> InSubfolderAsync(string root, string command)
    {
        string project = Path.Combine(root, "proj");
        string gitDir = Path.Combine(root, ".git");
        SandboxPolicy policy = CommandPolicy.For(project, [gitDir], Home, _rig.Data, gitDir, root);
        policy.ReadOnlyAround.ShouldBe([root]);
        return _rig.Runner.RunAsync(policy, command, project, Wait, live: null, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_credential_file_in_the_rest_of_the_work_tree_reads_empty_and_the_rest_reads()
    {
        Repository(In(".cargo"));
        File.WriteAllText(In(".cargo/credentials.toml"), "cargocanary\n");
        File.WriteAllText(In(".cargo/readme.txt"), "readmecanary\n");

        CommandResult result = await InSubfolderAsync(
            In(".cargo"), $"cat '{In(".cargo/credentials.toml")}'; echo \"size=$(wc -c < '{In(".cargo/credentials.toml")}')\"; cat '{In(".cargo/readme.txt")}'; cat own.txt");

        result.Kept.ShouldNotContain("cargocanary");
        result.Kept.ShouldContain("size=0");
        result.Kept.ShouldContain("readmecanary");
        result.Kept.ShouldContain("projectcanary");
    }

    [Fact]
    public async Task A_denied_folder_in_the_rest_of_the_work_tree_is_laid_over_empty()
    {
        Repository(In(".nuget"));
        Directory.CreateDirectory(In(".nuget/NuGet"));
        File.WriteAllText(In(".nuget/NuGet/NuGet.Config"), "feedcanary\n");

        CommandResult result = await InSubfolderAsync(In(".nuget"), $"cat '{In(".nuget/NuGet/NuGet.Config")}' 2>/dev/null; echo \"[$(ls -A '{In(".nuget/NuGet")}')]\"");

        result.Kept.ShouldNotContain("feedcanary");
        result.Kept.ShouldContain("[]");
    }

    [Fact]
    public async Task A_credential_file_in_the_working_folder_itself_reads_empty()
    {
        Directory.CreateDirectory(In(".m2"));
        File.WriteAllText(In(".m2/settings.xml"), "mavencanary\n");
        SandboxPolicy policy = CommandPolicy.For(In(".m2"), [], Home, _rig.Data, gitDirectory: null, gitWorkTree: null);

        CommandResult result = await _rig.Runner.RunAsync(policy, "cat settings.xml; echo end", In(".m2"), Wait, live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldNotContain("mavencanary");
        result.Kept.ShouldContain("end");
    }
}
