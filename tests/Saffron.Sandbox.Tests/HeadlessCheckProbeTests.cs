using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0026, AC-7: the headless geometry check runs inside Saffron's real sandbox, the repository as the working folder,
/// with the machine's SDK as the one toolchain bind (the app is framework-dependent), as a user who lists <c>~/.dotnet</c>
/// in Saffron's settings has it. Skipped where a tool the check needs is not installed, or the Debug app is not built.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class HeadlessCheckProbeTests : IDisposable
{
    private static readonly string[] Tools = ["Xvfb", "xvfb-run", "dbus-run-session", "xwd", "ffmpeg", "python3"];

    private readonly string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly string _data = Path.Combine("/var/tmp", "saffron-headless-" + Guid.NewGuid().ToString("N"));

    public HeadlessCheckProbeTests()
    {
        InSandbox.Refuse(InSandbox.Now);
    }

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task The_geometry_check_passes_inside_the_sandbox()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists(LinuxCommandSandbox.BwrapPath), "bwrap is not installed at " + LinuxCommandSandbox.BwrapPath + ".");
        string? missing = Tools.FirstOrDefault(tool => !CommandPlatforms.Linux.SearchPath.Split(':').Any(folder => File.Exists(Path.Combine(folder, tool))));
        Assert.SkipWhen(missing is not null, missing + " is not installed.");
        string app = RepositoryRoot.Combine("src", "Saffron.App.Linux", "bin", "Debug", "net11.0", "Saffron");
        string compare = RepositoryRoot.Combine("tools", "Saffron.Fidelity.Compare", "bin", "Debug", "net11.0", "Saffron.Fidelity.Compare.dll");
        Assert.SkipUnless(File.Exists(app) && File.Exists(compare), "The Debug app is not built: dotnet build Saffron.slnx.");
        string sdk = Path.Combine(_home, ".dotnet");
        Assert.SkipUnless(File.Exists(Path.Combine(sdk, "dotnet")), "No SDK in ~/.dotnet.");
        Directory.CreateDirectory(_data);
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, TestRunner.Sources(HostSocketSources.System));
        CommandRunner runner = new(sandbox, NullLogger.Instance);
        SandboxPolicy policy = CommandPolicy.For(RepositoryRoot.Path, [], _home, _data, gitDirectory: null, gitWorkTree: null, [sdk]);

        CommandResult result = await runner.RunAsync(
            policy, "d=$(mktemp -d) && FRAMES=Main THEMES=dark scripts/fidelity/check-geometry.sh \"$d\"", RepositoryRoot.Path, TimeSpan.FromMinutes(5), live: null,
            TestContext.Current.CancellationToken);

        // The frame was drawn and compared, not passed over: its geometry and colour lines are there.
        (result.ExitCode, result.Kept.Contains("Main dark geometry: ", StringComparison.Ordinal), result.Kept.Contains("Main dark colours: ", StringComparison.Ordinal))
            .ShouldBe((0, true, true), result.ForModel);
    }
}
