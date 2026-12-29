using Microsoft.Maui;
using Saffron.Platform.Linux.Corrections;
using Saffron.Platform.Linux.Tests.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0050, AC-1 and AC-3: a scroll view that shows no bar still scrolls.</summary>
[Collection(nameof(GLibMainContext))]
public sealed class HiddenBarTests
{
    [Theory]
    [InlineData(Gtk.PolicyType.Never, ScrollBarVisibility.Never, true, Gtk.PolicyType.External)]
    [InlineData(Gtk.PolicyType.Never, ScrollBarVisibility.Never, false, Gtk.PolicyType.Never)]
    [InlineData(Gtk.PolicyType.Automatic, ScrollBarVisibility.Default, true, Gtk.PolicyType.Automatic)]
    [InlineData(Gtk.PolicyType.Always, ScrollBarVisibility.Always, true, Gtk.PolicyType.Always)]
    [InlineData(Gtk.PolicyType.Never, ScrollBarVisibility.Default, false, Gtk.PolicyType.Never)]
    public void Only_a_way_that_scrolls_with_no_bar_is_told_otherwise(Gtk.PolicyType backend, ScrollBarVisibility bar, bool scrolls, Gtk.PolicyType expected) =>
        AHiddenBarStopsTheScrolling.PolicyFor(backend, bar, scrolls).ShouldBe(expected);

    [Fact]
    public void With_no_bar_the_content_does_not_decide_how_high_the_scroller_is()
    {
        Assert.SkipUnless(GtkLibrary.HasDisplay, "GTK has no display here.");
        const int content = 1000;

        HeightAskedFor(Gtk.PolicyType.Never).ShouldBe(content, "the cause: GTK's own Never has nothing to scroll");
        HeightAskedFor(AHiddenBarStopsTheScrolling.PolicyFor(Gtk.PolicyType.Never, ScrollBarVisibility.Never, scrolls: true)).ShouldBe(0);

        static int HeightAskedFor(Gtk.PolicyType policy)
        {
            Gtk.Box box = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            box.SetSizeRequest(100, content);
            Gtk.ScrolledWindow scroller = Gtk.ScrolledWindow.New();
            scroller.SetPolicy(Gtk.PolicyType.Never, policy);
            scroller.SetChild(box);
            scroller.Measure(Gtk.Orientation.Vertical, -1, out int minimum, out _, out _, out _);
            return minimum;
        }
    }
}
