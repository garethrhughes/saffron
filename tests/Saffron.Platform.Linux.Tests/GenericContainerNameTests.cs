using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// The decisions of the correction for containers GTK 4 cannot name (AC-24). What it does to a live widget is
/// checked in the headless session (<c>scripts/fidelity/check-slice2a.sh</c>), on real AT-SPI.
/// </summary>
public sealed class GenericContainerNameTests
{
    [Fact]
    public void A_container_put_in_the_accessible_tree_becomes_a_group_when_it_is_generic()
    {
        GenericContainersHaveNoAccessibleName.RoleFor(inAccessibleTree: true, GenericContainersHaveNoAccessibleName.GenericRole)
            .ShouldBe(GenericContainersHaveNoAccessibleName.GroupRole);
    }

    [Fact]
    public void A_container_left_out_of_the_tree_keeps_its_role()
    {
        GenericContainersHaveNoAccessibleName.RoleFor(inAccessibleTree: false, GenericContainersHaveNoAccessibleName.GenericRole).ShouldBeNull();
    }

    [Fact]
    public void A_widget_that_already_has_a_role_that_can_be_named_keeps_it()
    {
        const int Button = 3;
        GenericContainersHaveNoAccessibleName.RoleFor(inAccessibleTree: true, Button).ShouldBeNull();
    }

    /// <summary>The numbers are GTK's own (gtkenums.h); a GTK that renumbered them would break the correction silently.</summary>
    [Fact]
    public void The_roles_are_the_ones_this_gtk_gives_them()
    {
        GenericContainersHaveNoAccessibleName.NativeRole("generic").ShouldBe(GenericContainersHaveNoAccessibleName.GenericRole);
        GenericContainersHaveNoAccessibleName.NativeRole("group").ShouldBe(GenericContainersHaveNoAccessibleName.GroupRole);
    }
}
