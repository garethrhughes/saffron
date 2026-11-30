using CommunityToolkit.Mvvm.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class ContentButtonTests
{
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
    public void Every_variant_has_one_placeholder_shape_with_a_distinct_name()
    {
        ButtonVariant[] variants = Enum.GetValues<ButtonVariant>();

        PlaceholderButtonStates.Shapes.Select(shape => shape.Variant).ShouldBe(variants);
        PlaceholderButtonStates.Shapes.Select(shape => shape.Name).Distinct().Count().ShouldBe(variants.Length);
        PlaceholderButtonStates.ShapeOf(ButtonVariant.Rail).CornerRadius.ShouldBe(Metrics.Rail.ButtonRadius);
    }
}
