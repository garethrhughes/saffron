using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The window's one modal dialog (frame Dialogs; DQ-23, DQ-50): what it shows, its keys, its answer.</summary>
public sealed class DialogPresenterTests
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);
    private static readonly KeyChord ShiftTab = new(KeyModifiers.Shift, KeyNames.Tab);

    private readonly TestKeyboard _keyboard = new();

    private static DialogRequest ThreeButtons() => new(
        "Delete this thread?",
        [new DialogRun("Notes", DialogRunStyle.Strong), new DialogRun(" runs in its own worktree.")],
        [],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Keep", DialogButtonKind.Raised), new DialogButton("Both", DialogButtonKind.Danger)],
        FocusedButton: 0,
        CancelButton: 0);

    [Fact]
    public void Showing_a_request_makes_it_current_with_focus_on_the_named_button()
    {
        DialogPresenter dialogs = new(_keyboard);

        _ = dialogs.ShowAsync(ThreeButtons() with { FocusedButton = 1 });

        dialogs.Current.ShouldNotBeNull().Title.ShouldBe("Delete this thread?");
        dialogs.FocusIndex.ShouldBe(1);
    }

    [Fact]
    public async Task Choosing_a_button_answers_with_its_index_and_closes_the_dialog()
    {
        DialogPresenter dialogs = new(_keyboard);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons());

        dialogs.Choose(2);

        (await answer).ShouldBe(2);
        dialogs.Current.ShouldBeNull();
    }

    [Fact]
    public async Task Escape_answers_cancel_and_stops_listening()
    {
        DialogPresenter dialogs = new(_keyboard);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons() with { CancelButton = 0, FocusedButton = 2 });

        _keyboard.Press(Escape).ShouldBeTrue();

        (await answer).ShouldBe(0);
        (_keyboard.Listening(Escape), _keyboard.Listening(Tab), _keyboard.Listening(ShiftTab), _keyboard.Listening(Enter)).ShouldBe((0, 0, 0, 0));
    }

    [Fact]
    public void Tab_and_shift_tab_cycle_the_buttons_inside_the_dialog()
    {
        DialogPresenter dialogs = new(_keyboard);
        _ = dialogs.ShowAsync(ThreeButtons());

        _keyboard.Press(Tab).ShouldBeTrue();
        dialogs.FocusIndex.ShouldBe(1);
        _keyboard.Press(Tab);
        _keyboard.Press(Tab);
        dialogs.FocusIndex.ShouldBe(0);
        _keyboard.Press(ShiftTab).ShouldBeTrue();
        dialogs.FocusIndex.ShouldBe(2);
    }

    [Fact]
    public async Task Enter_chooses_the_button_that_has_focus()
    {
        DialogPresenter dialogs = new(_keyboard);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons());
        _keyboard.Press(Tab);

        _keyboard.Press(Enter).ShouldBeTrue();

        (await answer).ShouldBe(1);
    }

    [Fact]
    public async Task A_second_dialog_while_one_shows_is_answered_cancel_at_once_and_the_first_stays()
    {
        DialogPresenter dialogs = new(_keyboard);
        _ = dialogs.ShowAsync(ThreeButtons());

        int second = await dialogs.ShowAsync(ThreeButtons() with { Title = "Other", CancelButton = 2 });

        second.ShouldBe(2);
        dialogs.Current.ShouldNotBeNull().Title.ShouldBe("Delete this thread?");
    }

    [Fact]
    public void Keys_are_not_taken_while_no_dialog_shows()
    {
        DialogPresenter dialogs = new(_keyboard);

        (_keyboard.Press(Escape), _keyboard.Press(Tab), _keyboard.Press(Enter)).ShouldBe((false, false, false));
        dialogs.Current.ShouldBeNull();
    }
}
