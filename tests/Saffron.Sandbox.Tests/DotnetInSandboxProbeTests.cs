using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0023, AC-4 (ADR 0067): <c>dotnet build</c> and <c>dotnet test</c> of a small test project succeed inside the
/// sandbox with no special flags, the machine's SDK and package folder given through the toolchain binds. With no network,
/// the packages come from the machine's own package folder as a local feed and are restored into the project's folder.
/// Skipped where there is no SDK in <c>~/.dotnet</c> or no xunit.v3 there.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class DotnetInSandboxProbeTests : IDisposable
{
    private const string XunitVersion = "4.0.3";

    private readonly SandboxRig _rig = new();
    private readonly string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public void Dispose() => _rig.Dispose();

    [Fact]
    public async Task A_small_test_project_builds_and_its_tests_pass()
    {
        string sdk = Path.Combine(_home, ".dotnet");
        string packages = Path.Combine(_home, ".nuget", "packages");
        Assert.SkipUnless(File.Exists(Path.Combine(sdk, "dotnet")) && Directory.Exists(Path.Combine(packages, "xunit.v3", XunitVersion)), "No SDK in ~/.dotnet, or no xunit.v3 " + XunitVersion + " in ~/.nuget/packages.");
        string project = Path.Combine(_rig.Work, "probe");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "global.json"), File.ReadAllText(RepositoryRoot.Combine("global.json")));
        File.WriteAllText(Path.Combine(project, "nuget.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="machine" value="{packages}" />
              </packageSources>
            </configuration>
            """);
        File.WriteAllText(Path.Combine(project, "Probe.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net11.0</TargetFramework>
                <OutputType>Exe</OutputType>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <RestorePackagesPath>$(MSBuildProjectDirectory)/packages</RestorePackagesPath>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="xunit.v3" Version="{XunitVersion}" />
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(project, "ProbeTests.cs"), """
            using Xunit;

            public sealed class ProbeTests
            {
                [Fact]
                public void Adds() => Assert.Equal(4, 2 + 2);
            }
            """);

        SandboxPolicy policy = CommandPolicy.For(
            _rig.Work, [Path.Combine(_rig.Work, ".git")], _home, _rig.Data, Path.Combine(_rig.Work, ".git"), _rig.Work, [sdk, packages]);
        CommandResult result = await _rig.Runner.RunAsync(
            policy, "cd probe && dotnet build && dotnet test --no-build", _rig.Work, TimeSpan.FromMinutes(5), live: null, TestContext.Current.CancellationToken);

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("succeeded: 1");
    }
}
