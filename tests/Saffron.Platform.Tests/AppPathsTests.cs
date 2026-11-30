using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class AppPathsTests
{
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;

    [Fact]
    public void Uses_a_lower_case_folder_on_linux()
    {
        string share = Path.Combine(Root, "home", "someone", ".local", "share");

        AppPaths.Under(share, linuxNaming: true).DataDirectory.ShouldBe(Path.Combine(share, "saffron"));
    }

    [Fact]
    public void Uses_the_product_name_on_macos_and_windows()
    {
        string support = Path.Combine(Root, "Users", "someone", "Library", "Application Support");

        AppPaths.Under(support, linuxNaming: false).DataDirectory.ShouldBe(Path.Combine(support, "Saffron"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/folder")]
    public void Refuses_to_fall_back_to_the_working_directory_when_the_os_reports_no_folder(string reported)
    {
        Should.Throw<InvalidOperationException>(() => AppPaths.Under(reported, linuxNaming: true));
    }

    [Fact]
    public void Resolves_a_rooted_folder_on_this_machine()
    {
        Path.IsPathFullyQualified(AppPaths.ForThisMachine().DataDirectory).ShouldBeTrue();
    }
}
