using Microsoft.Maui.Controls;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0027, round 2 (infosec L-2): the correction leaves every scroll view the head did not mark alone.</summary>
public sealed class ShortScrollGateTests
{
    private static readonly ScrollView Transcript = new();

    private static bool Marked(BindableObject view) => ReferenceEquals(view, Transcript);

    [Fact]
    public void A_scroll_view_the_head_did_not_mark_is_not_corrected() =>
        ScrollIsClampedBeforeTheExtentArrives.Corrects(new ScrollView(), Marked).ShouldBeFalse();

    [Fact]
    public void The_marked_scroll_view_is_corrected() =>
        ScrollIsClampedBeforeTheExtentArrives.Corrects(Transcript, Marked).ShouldBeTrue();
}
