using Saffron.Contracts.Windowing;
using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0041, D-32 and infosec L-2: what is a press of a link, from what GTK tells of the pointer.</summary>
public sealed class PressOnPartTests
{
    private static readonly IPressableParts Reply = new Parts();

    private readonly PressOnPart _press = new();

    [Fact]
    public void It_begins_and_ends_on_the_same_link()
    {
        _press.Begin(Reply, 2, (10, 10));
        _press.Move((14, 6), isHeld: true);

        _press.End(Reply, 2).ShouldBeTrue();
        _press.End(Reply, 2).ShouldBeFalse("once");
    }

    [Fact]
    public void One_that_went_elsewhere_or_further_is_none()
    {
        Ends(Reply, 3, (10, 10)).ShouldBeFalse("another link");
        Ends(new Parts(), 2, (10, 10)).ShouldBeFalse("the label shows another text now");
        Ends(null, -1, (10, 10)).ShouldBeFalse("beside a link");
        Ends(Reply, 2, (19, 10)).ShouldBeFalse("a drag selects");
        Ends(Reply, 2, (18, 2)).ShouldBeTrue();

        bool Ends(IPressableParts? parts, int part, (double, double) at)
        {
            _press.Begin(Reply, 2, (10, 10));
            _press.Move(at, isHeld: true);
            return _press.End(parts, part);
        }
    }

    /// <summary>A release that never came by (another window took the pointer) is known by the button being up as the pointer moves next.</summary>
    [Fact]
    public void A_press_that_was_lost_is_over()
    {
        _press.Begin(Reply, 2, (10, 10));
        _press.Move((10, 10), isHeld: false);
        _press.End(Reply, 2).ShouldBeFalse();

        _press.Begin(Reply, 2, (10, 10));
        _press.Lose();
        _press.End(Reply, 2).ShouldBeFalse();
    }

    [Fact]
    public void A_press_beside_a_link_ends_the_one_before()
    {
        _press.Begin(Reply, 2, (10, 10));
        _press.Begin(null, -1, (10, 10));

        _press.End(Reply, 2).ShouldBeFalse();
    }

    private sealed class Parts : IPressableParts
    {
        public int PartAt(int index) => index;

        public void Press(int part)
        {
        }

        public void Over(int part)
        {
        }
    }
}
