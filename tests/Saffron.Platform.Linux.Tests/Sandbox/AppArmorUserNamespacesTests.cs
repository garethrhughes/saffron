using Saffron.Platform.Linux.Sandbox;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Sandbox;

/// <summary>R-056: whether AppArmor keeps bwrap out of user namespaces here, and where this build's profile for it is.</summary>
public sealed class AppArmorUserNamespacesTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("saffron-apparmor-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Theory]
    [InlineData("1\n", true)]
    [InlineData("0\n", false)]
    [InlineData("", false)]
    public void The_restriction_is_on_only_when_the_kernel_setting_says_1(string content, bool restricted)
    {
        string file = Path.Combine(_folder.FullName, "apparmor_restrict_unprivileged_userns");
        File.WriteAllText(file, content);

        AppArmorUserNamespaces.Restricted(file).ShouldBe(restricted);
    }

    [Fact]
    public void A_kernel_without_the_setting_does_not_restrict()
    {
        AppArmorUserNamespaces.Restricted(Path.Combine(_folder.FullName, "absent")).ShouldBeFalse();
    }

    [Fact]
    public void The_profile_is_found_beside_the_app_where_the_build_copies_it()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_folder.FullName, "apparmor")).FullName;
        File.WriteAllText(Path.Combine(folder, "saffron-bwrap"), "profile\n");

        AppArmorUserNamespaces.ShippedProfile(_folder.FullName).ShouldBe(Path.Combine(folder, "saffron-bwrap"));
    }

    [Fact]
    public void A_build_without_the_profile_has_none_to_offer()
    {
        AppArmorUserNamespaces.ShippedProfile(_folder.FullName).ShouldBeNull();
    }

    [Fact]
    public void The_head_copies_the_profile_beside_the_app()
    {
        AppArmorUserNamespaces.ShippedProfile(AppContext.BaseDirectory).ShouldNotBeNull();
    }
}
