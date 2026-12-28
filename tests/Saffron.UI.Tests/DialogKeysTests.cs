using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0048: Enter answers with the button that has the keyboard, which is the one that shows the ring and the one Space presses. GTK moves the keyboard by itself, with an
/// arrow or a press, and tells nobody: the dialog used to answer with the button it had last given it to.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class DialogKeysTests : IDisposable
{
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);
    private static readonly KeyChord ShiftTab = new(KeyModifiers.Shift, KeyNames.Tab);
    private static readonly KeyChord Space = new(KeyModifiers.None, KeyNames.Space);

    private static readonly DialogRequest Push = new(
        "Push to origin?",
        [new DialogRun("The branch goes to GitHub.")],
        [],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Without hooks", DialogButtonKind.Raised), new DialogButton("Push", DialogButtonKind.Filled)],
        FocusedButton: 0,
        CancelButton: 0);

    private readonly TestKeyboard _keyboard = new();
    private readonly ManualTimeProvider _time = new();
    private readonly DialogPresenter _dialogs;
    private readonly DialogHost _host;

    // What the platform says has the keyboard.
    private VisualElement? _has;

    public DialogKeysTests()
    {
        ManualDispatch.Begin();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _has);
        KeyboardFocus.GiveToFieldInPlatform = view => ReferenceEquals(_has = view, view);
        _dialogs = new DialogPresenter(_keyboard, _time);
        _host = new DialogHost { Presenter = _dialogs };
    }

    public void Dispose()
    {
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.GiveToFieldInPlatform = null;
    }

    private Task<DialogAnswer> Ask(DialogRequest request)
    {
        Task<DialogAnswer> asked = _dialogs.AskAsync(request);
        ManualDispatch.Pump();
        _time.Advance(CardPointerGuard.Length);
        return asked;
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    public async Task Enter_answers_with_the_button_that_has_the_keyboard(int givenTo, int movedTo)
    {
        Task<DialogAnswer> asked = Ask(Push with { FocusedButton = givenTo });

        _has = (VisualElement)_host.Buttons[movedTo];
        _keyboard.Press(Enter);

        (await asked).Button.ShouldBe(movedTo);
    }

    [Fact]
    public async Task Tab_goes_on_from_the_button_that_has_the_keyboard()
    {
        Task<DialogAnswer> asked = Ask(Push);

        _has = (VisualElement)_host.Buttons[1];
        _keyboard.Press(Tab);
        _dialogs.FocusIndex.ShouldBe(2);

        _has = (VisualElement)_host.Buttons[1];
        _keyboard.Press(ShiftTab);
        _dialogs.FocusIndex.ShouldBe(0);
        asked.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task Enter_in_the_field_after_a_click_in_it_is_the_fields()
    {
        Task<DialogAnswer> asked = Ask(Push with { Field = new DialogField("Token", IsPassword: true, SubmitButton: 2) });
        _keyboard.Press(Tab);
        _dialogs.FocusIndex.ShouldBe(0);

        _has = _host.Field;
        _keyboard.Press(Enter);

        (await asked).Button.ShouldBe(2);
    }

    [Fact]
    public async Task Enter_and_Space_on_a_button_are_not_the_checkboxs()
    {
        Task<DialogAnswer> asked = Ask(Push with { Check = new DialogCheck("Remember this", "For this project.", IsChecked: false) });
        _dialogs.CheckFocusMoved();

        _has = (VisualElement)_host.Buttons[0];
        _keyboard.Press(Space).ShouldBeFalse("it is the button's, which the platform presses");
        _dialogs.IsChecked.ShouldBeFalse();
        _keyboard.Press(Enter);

        (await asked).Button.ShouldBe(0);
    }

    /// <summary>A press let go of beside its button answers nothing, and must not leave the keyboard on a yes: the next Enter or Space would give it.</summary>
    [Fact]
    public async Task A_press_that_is_dragged_off_gives_the_keyboard_back()
    {
        Task<DialogAnswer> asked = Ask(Push);
        Button push = (Button)_host.Buttons[2];

        PressStart.GetBegan(push)!.Invoke(true);
        _has = push;
        bool isBack = false;
        _host.Buttons[0].FocusRequested(() => isBack = true);
        ManualDispatch.Pump();
        isBack.ShouldBeTrue();

        _has = (VisualElement)_host.Buttons[0];
        _keyboard.Press(Enter);
        (await asked).Button.ShouldBe(0);
    }

    /// <summary>The keyboard goes back only on the next turn: a key that comes before it is not that button's.</summary>
    [Fact]
    public async Task Enter_before_the_keyboard_is_back_is_not_the_pressed_buttons()
    {
        Task<DialogAnswer> asked = Ask(Push);
        Button push = (Button)_host.Buttons[2];

        PressStart.GetBegan(push)!.Invoke(true);
        _has = push;
        _keyboard.Press(Enter);

        (await asked).Button.ShouldBe(0);
    }

    [Fact]
    public async Task It_goes_back_to_where_the_platform_had_it_before_the_press()
    {
        Task<DialogAnswer> asked = Ask(Push with { FocusedButton = 2 });

        // Left, or a press on Cancel that was dragged off.
        _has = (VisualElement)_host.Buttons[0];
        PressStart.GetBegan((Button)_host.Buttons[2])!.Invoke(true);
        _has = (VisualElement)_host.Buttons[2];
        ManualDispatch.Pump();

        _dialogs.FocusIndex.ShouldBe(0);
        asked.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_press_that_ends_on_its_button_still_answers()
    {
        Task<DialogAnswer> asked = Ask(Push);
        Button push = (Button)_host.Buttons[2];

        PressStart.GetBegan(push)!.Invoke(true);
        ManualDispatch.Pump();
        ((IButtonController)push).SendClicked();

        (await asked).Button.ShouldBe(2);
    }
}

file static class FocusAsked
{
    // What a view asks its handler for, as Focus() does.
    public static void FocusRequested(this View view, Action asked) =>
#pragma warning disable CS0618 // The one event that tells a test of Focus(): there is no handler here.
        view.FocusChangeRequested += (_, request) =>
        {
            if (request.Focus)
            {
                asked();
            }
        };
#pragma warning restore CS0618
}
