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
    private static readonly KeyChord Up = new(KeyModifiers.None, KeyboardStop.Up);
    private static readonly KeyChord Down = new(KeyModifiers.None, KeyboardStop.Down);
    private static readonly KeyChord Left = new(KeyModifiers.None, KeyboardStop.Left);
    private static readonly KeyChord Right = new(KeyModifiers.None, KeyboardStop.Right);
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

    // What the platform says has the keyboard; null: something that isn't of the dialog.
    private VisualElement? _has;
    private readonly List<(VisualElement View, bool IsOut)> _keptOut = [];
    private readonly Grid _page = [];
    private bool _hasRing;
    private bool _isRingKept;

    public DialogKeysTests()
    {
        ManualDispatch.Begin();
        KeyboardFocus.IsInPlatform = view => ReferenceEquals(view, _has);
        KeyboardFocus.GiveToFieldInPlatform = view => ReferenceEquals(_has = view, view);
        _dialogs = new DialogPresenter(_keyboard, _time);
        _host = new DialogHost { Presenter = _dialogs };
        KeyboardFocus.IsShownInPlatform = () => _hasRing;
        KeyboardFocus.KeepShownInPlatform = isKept => (_hasRing, _isRingKept) = (_hasRing || isKept, isKept);
        KeyboardFocus.KeepOutInPlatform = (view, isOut) => _keptOut.Add((view, isOut));
        new Grid { _page, _host }.IsVisible = true;
    }

    public void Dispose()
    {
        KeyboardFocus.IsInPlatform = null;
        KeyboardFocus.GiveToFieldInPlatform = null;
        KeyboardFocus.KeepOutInPlatform = null;
        KeyboardFocus.IsShownInPlatform = null;
        KeyboardFocus.KeepShownInPlatform = null;
    }

    private Task<DialogAnswer> Ask(DialogRequest request)
    {
        Task<DialogAnswer> asked = _dialogs.AskAsync(request);
        ManualDispatch.Pump();

        // Focus() goes to a handler, which there is none of here.
        foreach (View button in _host.Buttons)
        {
            button.FocusRequested(() => _has = button);
        }

        _has = request.Field is null ? _host.Buttons[request.FocusedButton] : _host.Field;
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
        _dialogs.CheckFocused.ShouldBeTrue();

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
        ManualDispatch.Pump();
        _has.ShouldBe(_host.Buttons[0]);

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

    /// <summary>Infosec M-1: what had the keyboard last is no answer once nothing of the dialog has it. The key does nothing and the keyboard comes back, onto the no.</summary>
    [Theory]
    [InlineData("Return")]
    [InlineData("Space")]
    public void With_the_keyboard_outside_the_dialog_Enter_and_Space_answer_nothing(string key)
    {
        foreach (DialogRequest request in (DialogRequest[])[Push with { FocusedButton = 2 }, Push with { FocusedButton = 2, Check = new DialogCheck("Remember this", "For this project.", IsChecked: false) }])
        {
            Task<DialogAnswer> asked = Ask(request);
            _has = null;

            _keyboard.Press(key == "Space" ? Space : Enter).ShouldBeTrue("nothing behind the dialog gets it");

            (asked.IsCompleted, _dialogs.IsChecked, _dialogs.FocusIndex).ShouldBe((false, false, 0));
            (_has, _hasRing).ShouldBe((_host.Buttons[0], true));
            _dialogs.Cancel();
            _hasRing = false;
        }
    }

    /// <summary>As the platform says it, whatever the dialog was told before.</summary>
    [Fact]
    public void Enter_and_Space_with_the_keyboard_on_the_checkbox_are_the_checkboxs()
    {
        Task<DialogAnswer> asked = Ask(Push with { FocusedButton = 2, Check = new DialogCheck("Remember this", "For this project.", IsChecked: false) });
        _has = Stops().Last();

        _keyboard.Press(Space).ShouldBeTrue();
        _dialogs.IsChecked.ShouldBeTrue();
        _dialogs.FocusMoved(2);
        _has = Stops().Last();
        _keyboard.Press(Enter);

        (_dialogs.IsChecked, asked.IsCompleted).ShouldBe((false, false));
    }

    [Fact]
    public void Enter_with_the_keyboard_on_a_finding_opens_it_and_answers_nothing()
    {
        Task<DialogAnswer> asked = Ask(Push with
        {
            FocusedButton = 2,
            Findings = [new DialogFinding(DialogFindingMark.Warn, 1, "one", ["a"]), new DialogFinding(DialogFindingMark.Warn, 1, "two", ["b"])],
        });
        _has = Stops()[1];

        _keyboard.Press(Enter);

        (_dialogs.OpenFindings.Single(), asked.IsCompleted).ShouldBe((1, false));
    }

    // What isn't one of the buttons that answer, from top to bottom.
    private ContentButton[] Stops() => [.. _host.GetVisualTreeDescendants().OfType<ContentButton>()];

    /// <summary>A press takes the ring away: with the keyboard back on a button that Enter answers with, the user must see which.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_ring_comes_back_with_the_keyboard_after_a_press(bool hadRing)
    {
        _ = Ask(Push);
        _has = _host.Buttons[2];
        _hasRing = hadRing;

        PressStart.GetBegan((Button)_host.Buttons[1])!.Invoke(true);
        (_has, _hasRing) = (_host.Buttons[1], false);
        ManualDispatch.Pump();

        (_has, _hasRing).ShouldBe((_host.Buttons[2], hadRing));
    }

    /// <summary>Once it is back, where the keyboard goes is the user's choice again, also to the button that was pressed.</summary>
    [Fact]
    public async Task After_a_press_that_is_dragged_off_the_user_can_go_to_that_button()
    {
        Task<DialogAnswer> asked = Ask(Push);
        PressStart.GetBegan((Button)_host.Buttons[2])!.Invoke(true);
        ManualDispatch.Pump();

        _has = _host.Buttons[2];
        _keyboard.Press(Enter);

        (await asked).Button.ShouldBe(2);
    }

    /// <summary>A Space that is still held presses no button, also when the field had the keyboard last; in the field it types.</summary>
    [Fact]
    public void A_held_Space_is_the_fields_only_while_the_field_has_the_keyboard()
    {
        _ = Ask(Push with { Field = new DialogField("Token", IsPassword: true, SubmitButton: 2) });
        _keyboard.IsRepeat = true;

        _keyboard.Press(Space).ShouldBeFalse();
        _has = _host.Buttons[2];
        _keyboard.Press(Space).ShouldBeTrue();
    }

    [Fact]
    public void Tab_from_outside_the_dialog_comes_back_onto_the_no()
    {
        _ = Ask(Push);
        _has = null;

        _keyboard.Press(Tab).ShouldBeTrue();

        _has.ShouldBe(_host.Buttons[0]);
    }

    /// <summary>GTK takes the keyboard with an arrow to whatever is in that direction, also behind the dialog.</summary>
    [Theory]
    [InlineData("Down", 2, 2)]
    [InlineData("Up", 2, 2)]
    [InlineData("Right", 2, 2)]
    [InlineData("Left", 2, 1)]
    [InlineData("Left", 0, 0)]
    [InlineData("Right", 0, 1)]
    public void An_arrow_stays_among_the_buttons(string arrow, int from, int to)
    {
        _ = Ask(Push with { FocusedButton = from });

        _keyboard.Press(new KeyChord(KeyModifiers.None, arrow)).ShouldBeTrue();

        (_dialogs.FocusIndex, _has).ShouldBe((to, _host.Buttons[to]));
    }

    /// <summary>A platform draws the ring only where it moved the keyboard itself, and none after a press.</summary>
    [Theory]
    [InlineData("Tab")]
    [InlineData("Left")]
    [InlineData("Right")]
    public void A_key_that_moves_the_keyboard_draws_the_ring_for_as_long_as_the_dialog_shows(string key)
    {
        _ = Ask(Push with { FocusedButton = 1 });

        _keyboard.Press(new KeyChord(KeyModifiers.None, key));

        (_hasRing, _isRingKept).ShouldBe((true, true));
        _dialogs.Cancel();
        _isRingKept.ShouldBeFalse();
    }

    /// <summary>Also one that has nowhere to go: Enter comes next, and the user must see what it answers with.</summary>
    [Fact]
    public void An_arrow_that_stays_draws_the_ring()
    {
        _ = Ask(Push);

        _keyboard.Press(Left);

        _hasRing.ShouldBeTrue();
    }

    /// <summary>In a dialog with an address or a text Up and Down scroll it; Left and Right would still leave it.</summary>
    [Fact]
    public void Left_and_Right_go_between_the_buttons_also_where_Up_and_Down_scroll()
    {
        List<ListKey> scrolled = [];
        _dialogs.ScrollRequested += scrolled.Add;
        _ = Ask(Push with { Link = new DialogLink("https://docs.example.com/guide", "docs.example.com", Text: "the guide") });

        _keyboard.Press(Right).ShouldBeTrue();
        _dialogs.FocusIndex.ShouldBe(1);
        _keyboard.Press(Left).ShouldBeTrue();
        _keyboard.Press(Down).ShouldBeTrue();

        (_dialogs.FocusIndex, scrolled.Single()).ShouldBe((0, ListKey.LineDown));
    }

    [Fact]
    public void Up_and_Down_go_between_the_buttons_and_what_is_over_them()
    {
        _ = Ask(Push with { Check = new DialogCheck("Remember this", "For this project.") });

        _keyboard.Press(Up).ShouldBeTrue();
        (_dialogs.CheckFocused, _dialogs.FocusIndex).ShouldBe((true, -1));
        _has = Stops().Last();
        _keyboard.Press(Left).ShouldBeTrue();
        _dialogs.CheckFocused.ShouldBeTrue();
        _keyboard.Press(Down).ShouldBeTrue();
        (_dialogs.CheckFocused, _dialogs.FocusIndex).ShouldBe((false, 0));
    }

    /// <summary>Infosec L-4: a dialog that could not be drawn is closed all the same, and the page must have its keyboard back.</summary>
    [Fact]
    public void A_dialog_that_was_never_drawn_gives_the_page_its_keyboard_back()
    {
        _host.IsVisible = true;
        _ = Ask(Push);
        _host.IsVisible = false;

        _dialogs.Cancel();

        _keptOut[^1].ShouldBe((_page, false));
    }

    /// <summary>What is typed is the field's: Left and Right move in it. Up and Down do nothing there, and GTK would leave by them.</summary>
    [Fact]
    public void In_the_field_Left_and_Right_are_the_fields()
    {
        _ = Ask(Push with { Field = new DialogField("Token", IsPassword: true, SubmitButton: 2) });

        _keyboard.Press(Left).ShouldBeFalse();
        _keyboard.Press(Right).ShouldBeFalse();
        _keyboard.Press(Space).ShouldBeFalse();
        _keyboard.Press(Up).ShouldBeTrue();
        _dialogs.FieldFocused.ShouldBeTrue();
        _keyboard.Press(Down).ShouldBeTrue();
        _dialogs.FocusIndex.ShouldBe(0);
    }

    /// <summary>Whatever else moves the keyboard, and what is typed: nothing behind the scrim can have it while the dialog shows.</summary>
    [Fact]
    public void What_is_behind_a_dialog_cannot_have_the_keyboard_until_it_closes()
    {
        _ = Ask(Push);
        _keptOut.ShouldBe([(_page, true)]);

        _dialogs.Cancel();

        _keptOut.ShouldBe([(_page, true), (_page, false)]);
    }
}

internal static class FocusAsked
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
