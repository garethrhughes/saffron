using Saffron.Contracts.Hosting;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// The sandbox's own check on the rest of a work tree, whatever policy it is given: a folder shown around the working
/// folder is never one that is, or holds, a folder the policy hides, the account's home folder or Saffron's own folder in
/// a home folder. Real folders made for the test, never the user's.
/// </summary>
public sealed class SandboxResolveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-resolve-").FullName;

    public SandboxResolveTests()
    {
        Directory.CreateDirectory(Path.Combine(Home, "proj"));
        Directory.CreateDirectory(Path.Combine(Home, "code", "repo", "sub"));
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Path.Combine(Account, "proj"));
        Directory.CreateDirectory(Path.Combine(Own, "proj"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Home => Path.Combine(_root, "home");

    private string Data => Path.Combine(_root, "data");

    private string Account => Path.Combine(_root, "account");

    private string Own => Path.Combine(Home, "." + AppIdentity.KnownChannels[0]);

    private SandboxPolicy Showing(string work, string around) =>
        new(work, [], [Home, Data], new Dictionary<string, string>(StringComparer.Ordinal) { ["HOME"] = Home }) { ReadOnlyAround = [around] };

    [Fact]
    public void A_folder_around_that_is_the_hidden_home_folder_is_not_shown()
    {
        LinuxCommandSandbox.Resolve(Showing(Path.Combine(Home, "proj"), Home), accountHome: null).ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_around_that_holds_the_hidden_home_and_data_folders_is_not_shown()
    {
        LinuxCommandSandbox.Resolve(Showing(Path.Combine(Home, "proj"), _root), accountHome: null).ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_around_that_is_the_accounts_own_home_folder_is_not_shown()
    {
        LinuxCommandSandbox.Resolve(Showing(Path.Combine(Account, "proj"), Account), Account).ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_around_that_is_saffrons_own_folder_in_home_is_not_shown()
    {
        LinuxCommandSandbox.Resolve(Showing(Path.Combine(Own, "proj"), Own), accountHome: null).ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_around_reached_through_a_link_to_the_home_folder_is_not_shown()
    {
        string link = Path.Combine(_root, "link-to-home");
        Directory.CreateSymbolicLink(link, Home);

        LinuxCommandSandbox.Resolve(Showing(Path.Combine(Home, "proj"), link), accountHome: null).ReadOnlyAround.ShouldBeEmpty();
    }

    [Fact]
    public void The_rest_of_an_ordinary_work_tree_is_still_shown()
    {
        string repo = Path.Combine(Home, "code", "repo");

        LinuxCommandSandbox.Resolve(Showing(Path.Combine(repo, "sub"), repo), accountHome: null).ReadOnlyAround.ShouldBe([repo]);
    }
}
