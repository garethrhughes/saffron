using Microsoft.Maui.Controls;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// DQ-91 (frame Details; review 0001, 3e gaps): the right panel over the thread has a shadow on its left edge only,
/// -12 0 32. Its colour (pop-shadow, a dynamic resource) and that there is no scrim (the shadow's layer takes no input and
/// has no fill) are in ThreadView.xaml and its constructor, which these tests cannot build without the app's resources:
/// the geometry check and the live check hold those.
/// </summary>
public sealed class OverlaidPanelTests
{
    [Fact]
    public void The_panel_over_the_thread_casts_its_shadow_to_the_left_only()
    {
        Shadow shadow = ThreadView.OverlayShadow();

        (shadow.Offset.X, shadow.Offset.Y, (double)shadow.Radius, (double)shadow.Opacity).ShouldBe((-12d, 0d, 32d, 1d));
    }
}
