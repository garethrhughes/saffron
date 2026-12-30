using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

[Collection(nameof(KeyboardStopTests))]
public sealed class ContentButtonTests : IDisposable
{
    public void Dispose() => KeyboardState.Reset();

    [Fact]
    public void Activating_raises_clicked_and_runs_the_command_with_its_parameter()
    {
        object? received = null;
        int clicks = 0;
        ContentButton button = new() { Command = new RelayCommand<object>(parameter => received = parameter), CommandParameter = "p" };
        button.Clicked += (_, _) => clicks++;

        button.Activate();

        clicks.ShouldBe(1);
        received.ShouldBe("p");
    }

    [Fact]
    public void The_delete_key_runs_the_delete_command_of_the_button_with_keyboard_focus_only()
    {
        int deletes = 0;
        ContentButton row = new() { DeleteCommand = new RelayCommand(() => deletes++) };

        ContentButton.OfferDelete().ShouldBeFalse();
        row.SetKeyboardFocus(true);
        ContentButton.OfferDelete().ShouldBeTrue();
        row.SetKeyboardFocus(false);
        ContentButton.OfferDelete().ShouldBeFalse();

        deletes.ShouldBe(1);
    }

    [Fact]
    public void A_focused_button_with_no_delete_command_leaves_the_key_alone()
    {
        ContentButton button = new();

        button.SetKeyboardFocus(true);

        ContentButton.OfferDelete().ShouldBeFalse();
        button.SetKeyboardFocus(false);
    }

    [Fact]
    public void A_disabled_button_does_nothing_when_activated()
    {
        int runs = 0;
        ContentButton button = new() { Command = new RelayCommand(() => runs++), IsEnabled = false };
        button.Clicked += (_, _) => runs++;

        button.Activate();

        runs.ShouldBe(0);
    }

    [Fact]
    public void A_command_that_cannot_execute_is_not_run()
    {
        int runs = 0;
        ContentButton button = new() { Command = new RelayCommand(() => runs++, () => false) };

        button.Activate();

        runs.ShouldBe(0);
    }

    [Fact]
    public void Every_variant_has_one_shape_with_a_distinct_name()
    {
        ButtonVariant[] variants = Enum.GetValues<ButtonVariant>();

        ButtonStates.Shapes.Select(shape => shape.Variant).ShouldBe(variants);
        ButtonStates.Shapes.Select(shape => shape.Name).Distinct().Count().ShouldBe(variants.Length);
        ButtonStates.ShapeOf(ButtonVariant.Rail).CornerRadius.ShouldBe(Metrics.Rail.ButtonRadius);
    }

    [Fact]
    public void A_popover_row_dims_its_own_words_so_only_it_keeps_full_opacity_when_disabled()
    {
        // WorkflowRows, DQ-124: the words at 55%, the check and icon as they are.
        ButtonStates.ShapeOf(ButtonVariant.PopoverRow).DisabledOpacity.ShouldBe(1);
        ButtonStates.ShapeOf(ButtonVariant.PopoverRow).CornerRadius.ShouldBe(Metrics.Popover.RowRadius);
        // A command row that cannot open (review of c90393f) looks as any tool row: it keeps full opacity too.
        ButtonStates.Shapes.Where(shape => shape.Variant is not (ButtonVariant.PopoverRow or ButtonVariant.CommandRow)).ShouldAllBe(shape => shape.DisabledOpacity == null);
    }

    [Theory]
    [InlineData(ButtonVariant.Primary, ButtonPointerState.Rest, "Primary")]
    [InlineData(ButtonVariant.Primary, ButtonPointerState.Hover, "PrimaryHover")]
    [InlineData(ButtonVariant.Primary, ButtonPointerState.Pressed, "PrimaryPress")]
    [InlineData(ButtonVariant.RailAction, ButtonPointerState.Hover, "RailActionHover")]
    [InlineData(ButtonVariant.RailAction, ButtonPointerState.Pressed, "RailActionPress")]
    [InlineData(ButtonVariant.Raised, ButtonPointerState.Hover, "RaisedHover")]
    [InlineData(ButtonVariant.Raised, ButtonPointerState.Rest, "SurfaceRaised")]
    public void A_button_whose_content_draws_its_fill_takes_the_states_fill_on_its_content(ButtonVariant variant, ButtonPointerState state, string expected)
    {
        Border face = new();
        ContentButton button = new() { Variant = variant, Content = face };
        ContentView host = new() { Content = button };
        Themes.Apply(host.Resources, Saffron.UI.Design.Generated.SaffronPalette.Dark);

        button.PointerState = state;

        face.BackgroundColor.ShouldBe(Role(Saffron.UI.Design.Generated.SaffronPalette.Dark, expected));
    }

    [Theory]
    [InlineData(ButtonVariant.Chip)]
    [InlineData(ButtonVariant.Rail)]
    [InlineData(ButtonVariant.SidePanelRow)]
    public void A_transparent_variant_leaves_its_content_alone_because_the_native_button_paints_its_states(ButtonVariant variant)
    {
        Border face = new();
        ContentButton button = new() { Variant = variant, Content = face };

        button.PointerState = ButtonPointerState.Hover;

        face.BackgroundColor.ShouldBeNull();
    }

    [Theory]
    [InlineData(ButtonKind.Transparent, "HoverWash", "PressWash", "FocusRing")]
    [InlineData(ButtonKind.Filled, "PrimaryHover", "PrimaryPress", "FocusRing")]
    [InlineData(ButtonKind.Raised, "RaisedHover", "RaisedPress", "FocusRing")]
    [InlineData(ButtonKind.Danger, "DangerHover", "DangerPress", "FocusRing")]
    [InlineData(ButtonKind.Bar, "BarHover", "BarPress", "BarFocus")]
    [InlineData(ButtonKind.RailAction, "RailActionHover", "RailActionPress", "BarFocus")]
    [InlineData(ButtonKind.WindowControl, "TopBarControlHover", "TopBarControlPress", "BarFocus")]
    public void Each_kind_takes_the_states_table_roles(ButtonKind kind, string hover, string pressed, string focus)
    {
        Saffron.UI.Design.Generated.SaffronPalette palette = Saffron.UI.Design.Generated.SaffronPalette.Dark;
        ButtonStateColours colours = ButtonStates.ColoursOf(kind, palette);

        colours.Hover.ShouldBe(Role(palette, hover));
        colours.Pressed.ShouldBe(Role(palette, pressed));
        colours.Focus.ShouldBe(Role(palette, focus));
    }

    private static Microsoft.Maui.Graphics.Color Role(Saffron.UI.Design.Generated.SaffronPalette palette, string name) =>
        (Microsoft.Maui.Graphics.Color)typeof(Saffron.UI.Design.Generated.SaffronPalette).GetProperty(name)!.GetValue(palette)!;
}
