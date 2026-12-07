using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-101 (Details): every link is link, underlined at rest; hover and pressed take link-hover and a 2 px underline.</summary>
public sealed class LinkFaceTests
{
    private static (ContentButton Button, LinkFace Face) Linked()
    {
        LinkFace face = new() { Text = "Why" };
        ContentButton button = new() { Variant = ButtonVariant.Link, Content = face };
        ContentView host = new() { Content = button };
        Themes.Apply(host.Resources, SaffronPalette.Dark);
        return (button, face);
    }

    [Fact]
    public void At_rest_a_link_is_link_with_a_1_px_underline()
    {
        (_, LinkFace face) = Linked();

        (face.Words.TextColor, face.Underline.Color, face.Underline.HeightRequest).ShouldBe((SaffronPalette.Dark.Link, SaffronPalette.Dark.Link, 1d));
    }

    [Theory]
    [InlineData(ButtonPointerState.Hover)]
    [InlineData(ButtonPointerState.Pressed)]
    public void Hovered_or_pressed_a_link_takes_link_hover_and_a_2_px_underline(ButtonPointerState state)
    {
        (ContentButton button, LinkFace face) = Linked();

        button.PointerState = state;

        (face.Words.TextColor, face.Underline.Color, face.Underline.HeightRequest).ShouldBe((SaffronPalette.Dark.LinkHover, SaffronPalette.Dark.LinkHover, 2d));
    }

    [Fact]
    public void A_link_has_no_wash_and_its_focus_ring_is_radius_3()
    {
        ButtonVariantShape shape = ButtonStates.ShapeOf(ButtonVariant.Link);
        ButtonStateColours colours = ButtonStates.ColoursOf(shape.Kind, SaffronPalette.Dark);

        (shape.CornerRadius, colours.ContentDrawsFill, colours.Focus).ShouldBe((3d, true, SaffronPalette.Dark.FocusRing));
    }
}
