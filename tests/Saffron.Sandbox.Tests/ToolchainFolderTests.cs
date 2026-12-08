using Saffron.Contracts.Hosting;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0059, point 3: the deny list and the checks on a listed toolchain folder, against real folders and links in a home
/// folder made for the test (never the user's). A refused folder is never bound; the check is made on the path resolved
/// through its links.
/// </summary>
public sealed class ToolchainFolderTests : IDisposable
{
    private readonly string _root;

    public ToolchainFolderTests()
    {
        _root = Directory.CreateTempSubdirectory("saffron-toolchains-").FullName;
        Home = Path.Combine(_root, "home");
        Data = Path.Combine(Home, ".local", "share", "saffron-test");
        foreach (string folder in (string[])[".ssh", ".config", ".dotnet", ".nuget/packages", ".nuget/NuGet", ".asdf/shims", ".asdf/bin", ".local/share/keyrings", "code"])
        {
            Directory.CreateDirectory(Path.Combine(Home, folder));
        }

        Directory.CreateDirectory(Data);
    }

    private string Home { get; }

    private string Data { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ToolchainRefusal? Check(string folder) => ToolchainFolders.Check(folder, Home, Data);

    [Fact]
    public void A_toolchain_folder_in_the_home_folder_may_be_bound()
    {
        Check(In(".dotnet")).ShouldBeNull();
    }

    [Theory]
    [InlineData(".ssh")]
    [InlineData(".config")]
    [InlineData(".nuget/NuGet")]
    [InlineData(".local/share/keyrings")]
    public void A_folder_on_the_deny_list_is_refused(string denied)
    {
        Check(In(denied)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(denied)));
    }

    [Fact]
    public void A_folder_inside_one_on_the_deny_list_is_refused()
    {
        Directory.CreateDirectory(In(".config/sometool"));

        Check(In(".config/sometool")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".config")));
    }

    [Fact]
    public void A_folder_holding_one_on_the_deny_list_is_refused()
    {
        Check(In(".nuget")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, In(".nuget/NuGet")));
    }

    [Fact]
    public void A_folder_that_would_hold_a_denied_one_is_refused_even_when_that_one_is_not_there_yet()
    {
        Directory.Delete(In(".local/share/keyrings"));

        Check(In(".local/share")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, In(".local/share/keyrings")));
    }

    [Fact]
    public void A_link_into_a_denied_folder_is_refused()
    {
        File.CreateSymbolicLink(In("tools"), In(".ssh"));

        Check(In("tools")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".ssh")));
    }

    [Fact]
    public void A_path_through_a_link_into_a_denied_folder_is_refused()
    {
        Directory.CreateDirectory(In(".config/sdk"));
        File.CreateSymbolicLink(In("linked"), In(".config"));

        Check(In("linked/sdk")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(".config")));
    }

    [Fact]
    public void The_home_folder_itself_is_refused()
    {
        Check(Home).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Home));
    }

    [Fact]
    public void A_link_to_the_home_folder_is_refused()
    {
        File.CreateSymbolicLink(In("code/home"), Home);

        Check(In("code/home")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Home));
    }

    [Fact]
    public void Saffrons_data_folder_and_its_own_folder_in_home_are_refused()
    {
        Directory.CreateDirectory(In(AppIdentity.GlobalFolderName));

        Check(Data).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, Data));
        Check(In(AppIdentity.GlobalFolderName)).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, In(AppIdentity.GlobalFolderName)));
    }

    [Fact]
    public void A_provider_runtimes_own_folder_and_a_folder_holding_it_are_refused()
    {
        string runtime = In("code/runtime-login");
        Directory.CreateDirectory(runtime);

        ToolchainFolders.Check(runtime, Home, Data, runtimeFolders: [runtime]).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.Denied, runtime));
        ToolchainFolders.Check(In("code"), Home, Data, runtimeFolders: [runtime]).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.HoldsDenied, runtime));
    }

    [Fact]
    public void A_folder_outside_the_home_folder_is_refused()
    {
        Check(_root).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
    }

    [Fact]
    public void A_link_in_home_to_a_folder_outside_it_is_refused()
    {
        Directory.CreateDirectory(Path.Combine(_root, "elsewhere"));
        File.CreateSymbolicLink(In("out"), Path.Combine(_root, "elsewhere"));

        Check(In("out")).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.OutsideHome));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("relative/path")]
    public void A_folder_that_is_not_there_or_not_a_full_path_is_refused(string folder)
    {
        Check(folder == "missing" ? In(folder) : folder).ShouldBe(new ToolchainRefusal(ToolchainRefusalKind.NotFound));
    }

    [Fact]
    public void The_plan_binds_each_allowed_folder_read_only_at_its_listed_path_from_its_resolved_one_and_leaves_out_each_refused()
    {
        File.CreateSymbolicLink(In(".dotnet-link"), In(".dotnet"));

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet-link"), In(".ssh"), Home, In(".asdf")]), accountHome: null);

        plan.Binds.ShouldBe([new ToolchainBind(In(".dotnet"), In(".dotnet-link")), new ToolchainBind(In(".asdf"), In(".asdf"))]);
        plan.Refused.ShouldBe(2);
    }

    [Fact]
    public void The_search_path_gains_each_folders_shims_and_bin_and_a_folder_that_holds_a_program()
    {
        string dotnet = In(".dotnet/dotnet");
        File.WriteAllText(dotnet, "#!/bin/sh\n");
        File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet"), In(".nuget/packages"), In(".asdf")]), accountHome: null);

        plan.SearchPath.ShouldBe([In(".dotnet"), In(".asdf/shims"), In(".asdf/bin")]);
    }

    [Fact]
    public void Tool_homes_point_at_the_sandboxes_scratch_and_the_package_cache_is_named()
    {
        File.WriteAllText(In(".dotnet/dotnet"), "#!/bin/sh\n");
        File.SetUnixFileMode(In(".dotnet/dotnet"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        ToolchainPlan plan = ToolchainFolders.Plan(new ToolchainRequest(Home, Data, [In(".dotnet"), In(".nuget/packages")]), accountHome: null);

        plan.Environment["DOTNET_CLI_HOME"].ShouldStartWith("/tmp/");

        // The .NET runtime keeps its named mutexes' files in $XDG_RUNTIME_DIR, which must exist, else in $HOME/.dotnet, bound read-only.
        plan.Environment["XDG_RUNTIME_DIR"].ShouldBe("/tmp");
        plan.Environment["NUGET_PACKAGES"].ShouldBe(In(".nuget/packages"));
        plan.Environment["DOTNET_ROOT"].ShouldBe(In(".dotnet"));
    }

    [Fact]
    public void No_listed_folder_adds_nothing()
    {
        ToolchainFolders.Plan(null, accountHome: null).ShouldBeSameAs(ToolchainPlan.None);
    }

    [Fact]
    public void The_deny_list_names_every_folder_ADR_0059_names()
    {
        ToolchainFolders.DeniedInHome.ShouldBe(
        [
            ".ssh", ".gnupg", ".aws", ".config", ".docker", ".kube", ".netrc", ".git-credentials", ".local/share/keyrings",
            ".nuget/NuGet", ".npmrc", AppIdentity.GlobalFolderName,
        ]);
    }
}
