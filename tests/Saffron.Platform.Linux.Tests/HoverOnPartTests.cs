using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0047, G-S10 to G-S12: which link the pointer is said to be over.</summary>
public sealed class HoverOnPartTests
{
    private readonly HoverOnPart _hover = new();

    [Fact]
    public void It_is_the_part_under_the_pointer_and_none_beside_one()
    {
        _hover.Move(2, isHeld: false).ShouldBe(2);
        _hover.Move(3, isHeld: false).ShouldBe(3);
        _hover.Move(-1, isHeld: false).ShouldBe(-1);
        _hover.Leave().ShouldBe(-1);
    }

    /// <summary>The user is selecting text.</summary>
    [Fact]
    public void While_the_button_is_down_it_is_over_none() => _hover.Move(2, isHeld: true).ShouldBe(-1);

    /// <summary>The press opened the dialog: the site isn't to come up over it.</summary>
    [Fact]
    public void A_part_that_was_pressed_is_one_again_once_the_pointer_has_left_it()
    {
        _hover.Press(2).ShouldBe(-1);
        _hover.Move(2, isHeld: false).ShouldBe(-1);
        _hover.Move(2, isHeld: false).ShouldBe(-1);

        _hover.Move(-1, isHeld: false).ShouldBe(-1);
        _hover.Move(2, isHeld: false).ShouldBe(2);

        _ = _hover.Press(2);
        _ = _hover.Leave();
        _hover.Move(2, isHeld: false).ShouldBe(2);

        _ = _hover.Press(-1);
        _hover.Move(2, isHeld: false).ShouldBe(2, "the press was beside it");
    }
}
