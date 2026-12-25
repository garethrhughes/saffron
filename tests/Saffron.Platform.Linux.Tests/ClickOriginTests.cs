using Saffron.Platform.Linux.Corrections;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>
/// Feature 0027, round 3 (infosec L-4): whether a GTK button's clicked signal came from the keyboard. GTK emits activate
/// (Space, Enter, the accessible activate action) and then clicked; a pointer emits clicked only, after a press.
/// </summary>
public sealed class ClickOriginTests
{
    private readonly ClickOrigin _origin = new();

    [Fact]
    public void A_click_after_activate_came_from_the_keyboard()
    {
        _origin.Activated();

        _origin.Clicked().ShouldBeTrue();
    }

    [Fact]
    public void A_click_with_no_activate_came_from_the_pointer() =>
        _origin.Clicked().ShouldBeFalse();

    [Fact]
    public void Activate_counts_for_one_click_only()
    {
        _origin.Activated();
        _origin.Clicked();

        _origin.Clicked().ShouldBeFalse();
    }

    [Fact]
    public void A_pointer_press_clears_an_activate_that_brought_no_click()
    {
        _origin.Activated();

        _origin.PointerPressed();

        _origin.Clicked().ShouldBeFalse();
    }

    /// <summary>Feature 0041: a held key activates again before the click; the press began with the first.</summary>
    [Fact]
    public void Only_the_first_activate_before_a_click_begins_a_press()
    {
        _origin.Activated().ShouldBeTrue();
        _origin.Activated().ShouldBeFalse();
        _origin.Clicked();
        _origin.Activated().ShouldBeTrue();
        _origin.Forget();
        _origin.Activated().ShouldBeTrue();
    }

    [Fact]
    public void Forgetting_clears_an_activate_that_brought_no_click()
    {
        _origin.Activated();

        _origin.Forget();

        _origin.Clicked().ShouldBeFalse();
    }
}
