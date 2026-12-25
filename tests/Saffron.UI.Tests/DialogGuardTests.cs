using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Infosec M-2 and M-1 over the links: a dialog can come after a wait on the engine, under a press meant for something else, so every answer but Cancel waits until a
/// moment after the dialog was painted. Cancel and Escape never wait.
/// </summary>
public sealed class DialogGuardTests
{
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);

    private static readonly DialogRequest Hooks = new(
        "Run them?",
        [new DialogRun("Hooks")],
        [],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Skip", DialogButtonKind.Raised), new DialogButton("Run", DialogButtonKind.Raised)],
        FocusedButton: 0,
        CancelButton: 0);

    private readonly TestKeyboard _keyboard = new() { HoldsFrames = true };
    private readonly ManualTimeProvider _time = new();
    private readonly DialogPresenter _dialogs;
    private readonly DialogHost _host;

    public DialogGuardTests()
    {
        ManualDispatch.Begin();
        _dialogs = new DialogPresenter(_keyboard, _time);
        _host = new DialogHost { Presenter = _dialogs };
    }

    private void Click(int index)
    {
        Button button = (Button)_host.Buttons[index];
        PressStart.GetBegan(button)?.Invoke(true);
        ((IButtonController)button).SendClicked();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task An_answer_waits_until_a_moment_after_the_dialog_was_painted(int answer)
    {
        Task<int> asked = _dialogs.ShowAsync(Hooks);
        _time.Advance(TimeSpan.FromSeconds(2));
        Click(answer);
        asked.IsCompleted.ShouldBeFalse("nobody has seen it");

        _keyboard.Paint();
        _keyboard.PressAge = TimeSpan.FromSeconds(1);
        Click(answer);
        asked.IsCompleted.ShouldBeFalse();

        _keyboard.PressAge = TimeSpan.Zero;
        _time.Advance(CardPointerGuard.Length);
        Click(answer);
        (await asked).ShouldBe(answer);
    }

    [Fact]
    public async Task Cancel_and_Escape_never_wait()
    {
        Task<int> clicked = _dialogs.ShowAsync(Hooks);
        Click(0);
        (await clicked).ShouldBe(0);

        Task<int> escaped = _dialogs.ShowAsync(Hooks);
        _keyboard.Press(Escape);
        (await escaped).ShouldBe(0);
    }

    [Fact]
    public async Task Enter_waits_as_a_press_does()
    {
        Task<int> asked = _dialogs.ShowAsync(Hooks);
        _keyboard.Press(Tab);
        _keyboard.Press(Enter).ShouldBeTrue("nothing behind the dialog gets it");
        asked.IsCompleted.ShouldBeFalse();

        _keyboard.Paint();
        _time.Advance(CardPointerGuard.Length);
        _keyboard.Press(Enter);
        (await asked).ShouldBe(1);
    }

    [Fact]
    public async Task Enter_in_a_field_waits_too()
    {
        Task<int> asked = _dialogs.ShowAsync(Hooks with { Field = new DialogField("Token", IsPassword: true, SubmitButton: 2) });
        _keyboard.Press(Enter).ShouldBeTrue();
        asked.IsCompleted.ShouldBeFalse();
        _dialogs.FieldFocused.ShouldBeTrue();

        _keyboard.Paint();
        _time.Advance(CardPointerGuard.Length);
        _keyboard.Press(Enter);
        (await asked).ShouldBe(2);
    }
}
