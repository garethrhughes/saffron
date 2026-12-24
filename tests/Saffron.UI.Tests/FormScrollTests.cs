using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>How far a page is scrolled for a form that opened in it (feature 0040). That it does is checked in the drive, check-connections.sh.</summary>
public sealed class FormScrollTests
{
    private const double Window = 500;

    [Theory]
    [InlineData(100, 400, 0, 0)] // in view: left alone
    [InlineData(400, 700, 0, 200)] // its end is under the edge: as far as that needs, no further
    [InlineData(100, 400, 250, 100)] // its start is over the edge
    [InlineData(300, 900, 0, 300)] // higher than the window: from its start, where what is said over the field is
    [InlineData(-10, 200, 0, 0)]
    public void It_scrolls_no_more_than_shows_the_form_from_its_start(double top, double bottom, double scrolled, double expected) =>
        FormScroll.ScrollFor(top, bottom, scrolled, Window).ShouldBe(expected);

    [Fact]
    public void The_head_finishes_its_scrolls() => VirtualList.FinishesShortScrolls(new FormScroll()).ShouldBeTrue();
}
