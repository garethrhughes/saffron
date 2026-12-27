using Saffron.Contracts.Input;
using Saffron.Platform.Linux.Input;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Feature 0048: how presses in a row are counted, whose a key is first, and when Shift is up.</summary>
public sealed class TextPressTests
{
    private const uint DoublePress = 400;

    [Fact]
    public void Presses_soon_after_each_other_at_one_place_are_in_a_row()
    {
        APressOnTextIsTheWidgets.PressesInARow presses = new();

        presses.Next(1_000, 50, 50, DoublePress).ShouldBe(1);
        presses.Next(1_300, 52, 49, DoublePress).ShouldBe(2);
        presses.Next(1_650, 50, 50, DoublePress).ShouldBe(3);
        presses.Next(2_100, 50, 50, DoublePress).ShouldBe(1, "too late");
        presses.Next(2_200, 80, 50, DoublePress).ShouldBe(1, "somewhere else");
        presses.Next(2_300, 80, 50, DoublePress).ShouldBe(2);
    }

    [Fact]
    public void A_handler_registered_to_be_first_is_asked_before_a_newer_one()
    {
        Gtk4KeyboardService keyboard = new();
        KeyChord escape = new(KeyModifiers.None, KeyNames.Escape);
        List<string> asked = [];
        bool takes = true;
        IDisposable first = keyboard.RegisterFirst(escape, () =>
        {
            asked.Add("first");
            return takes;
        });
        using IDisposable newer = keyboard.Register(escape, () =>
        {
            asked.Add("newer");
            return true;
        });

        keyboard.Dispatch(escape).ShouldBeTrue();
        asked.ShouldBe(["first"]);
        takes = false;
        keyboard.Dispatch(escape).ShouldBeTrue();
        asked.ShouldBe(["first", "first", "newer"]);
        first.Dispose();
        keyboard.Dispatch(escape).ShouldBeTrue();
        asked.Count.ShouldBe(4);
    }

    [Fact]
    public void What_waits_for_Shift_is_told_once_also_when_the_window_loses_the_keys()
    {
        Gtk4KeyboardService keyboard = new();
        int told = 0;

        keyboard.WhenShiftIsUp(() => told++);
        told.ShouldBe(0);
        keyboard.ShiftIsUp();
        keyboard.ShiftIsUp();
        told.ShouldBe(1);

        keyboard.WhenShiftIsUp(() => told++);
        keyboard.ReleasedAll();
        told.ShouldBe(2);
    }
}
