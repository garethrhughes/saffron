using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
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
    private static readonly KeyChord Space = new(KeyModifiers.None, KeyNames.Space);

    private readonly TestKeyboard _keyboard = new();
    private readonly ManualTimeProvider _time = new();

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
        DialogPresenter dialogs = new(_keyboard, _time);

        _ = dialogs.ShowAsync(ThreeButtons() with { FocusedButton = 1 });

        dialogs.Current.ShouldNotBeNull().Title.ShouldBe("Delete this thread?");
        dialogs.FocusIndex.ShouldBe(1);
    }

    [Fact]
    public async Task Choosing_a_button_answers_with_its_index_and_closes_the_dialog()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons());

        dialogs.Choose(2);

        (await answer).ShouldBe(2);
        dialogs.Current.ShouldBeNull();
    }

    /// <summary>A press that began in time on one button says nothing of a press of another that was made too soon.</summary>
    [Fact]
    public void A_press_begun_on_one_button_does_not_vouch_for_another()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.ShowAsync(ThreeButtons());
        _time.Advance(CardPointerGuard.Length);
        dialogs.PressBegan(1, isPointer: true).ShouldBeTrue();
        _keyboard.PressAge = CardPointerGuard.Length;

        dialogs.Press(2).ShouldBeFalse();

        dialogs.Current.ShouldNotBeNull();
    }

    [Fact]
    public async Task Escape_answers_cancel_and_stops_listening()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons() with { CancelButton = 0, FocusedButton = 2 });

        _keyboard.Press(Escape).ShouldBeTrue();

        (await answer).ShouldBe(0);
        (_keyboard.Listening(Escape), _keyboard.Listening(Tab), _keyboard.Listening(ShiftTab), _keyboard.Listening(Enter)).ShouldBe((0, 0, 0, 0));
    }

    [Fact]
    public void Tab_and_shift_tab_cycle_the_buttons_inside_the_dialog()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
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
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<int> answer = dialogs.ShowAsync(ThreeButtons());
        _keyboard.Press(Tab);
        _time.Advance(CardPointerGuard.Length);

        _keyboard.Press(Enter).ShouldBeTrue();

        (await answer).ShouldBe(1);
    }

    [Fact]
    public async Task A_second_dialog_while_one_shows_is_answered_cancel_at_once_and_the_first_stays()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.ShowAsync(ThreeButtons());

        int second = await dialogs.ShowAsync(ThreeButtons() with { Title = "Other", CancelButton = 2 });

        second.ShouldBe(2);
        dialogs.Current.ShouldNotBeNull().Title.ShouldBe("Delete this thread?");
    }

    [Fact]
    public void Keys_are_not_taken_while_no_dialog_shows()
    {
        DialogPresenter dialogs = new(_keyboard, _time);

        (_keyboard.Press(Escape), _keyboard.Press(Tab), _keyboard.Press(Enter)).ShouldBe((false, false, false));
        dialogs.Current.ShouldBeNull();
    }

    private static DialogRequest WithFindings() => ThreeButtons() with
    {
        Findings =
        [
            new DialogFinding(DialogFindingMark.Ok, 2, "agents to import", ["triage", "release-notes"], IsOpen: true),
            new DialogFinding(DialogFindingMark.Warn, 3, "lines tell agents to commit, push or open pull requests", ["triage (3)"]),
        ],
    };

    [Fact]
    public void A_finding_opened_by_the_request_starts_open_and_the_others_closed()
    {
        DialogPresenter dialogs = new(_keyboard, _time);

        _ = dialogs.ShowAsync(WithFindings());

        (dialogs.IsOpen(0), dialogs.IsOpen(1)).ShouldBe((true, false));
    }

    [Fact]
    public void Shift_Tab_from_the_first_button_reaches_the_last_finding_and_Enter_there_opens_it_without_answering()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<int> answer = dialogs.ShowAsync(WithFindings());

        _keyboard.Press(ShiftTab).ShouldBeTrue();
        (dialogs.FocusIndex, dialogs.FocusedFinding).ShouldBe((-1, 1));
        _keyboard.Press(Enter).ShouldBeTrue();

        dialogs.IsOpen(1).ShouldBeTrue();
        answer.IsCompleted.ShouldBeFalse();
        dialogs.Current.ShouldNotBeNull();
    }

    [Fact]
    public void Toggling_an_open_finding_closes_it()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.ShowAsync(WithFindings());

        dialogs.ToggleFinding(0);

        dialogs.IsOpen(0).ShouldBeFalse();
    }

    [Fact]
    public void Tab_from_the_last_button_goes_round_to_the_first_finding_then_the_buttons()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.ShowAsync(WithFindings() with { FocusedButton = 2 });

        _keyboard.Press(Tab);
        dialogs.FocusedFinding.ShouldBe(0);
        _keyboard.Press(Tab);
        _keyboard.Press(Tab);

        (dialogs.FocusIndex, dialogs.FocusedFinding).ShouldBe((0, -1));
    }

    private static DialogRequest WithCheck() => WithFindings() with
    {
        Buttons = [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Import", DialogButtonKind.Filled)],
        Check = new DialogCheck("Add an \"In Saffron\" note to those files", "So agents leave committing to you."),
    };

    [Fact]
    public void The_checkbox_is_a_stop_between_the_findings_and_the_buttons_and_Space_or_Enter_turns_it()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.AskAsync(WithCheck());
        dialogs.IsChecked.ShouldBeTrue();

        _keyboard.Press(Space).ShouldBeFalse();
        _keyboard.Press(ShiftTab).ShouldBeTrue();
        (dialogs.FocusIndex, dialogs.FocusedFinding, dialogs.CheckFocused).ShouldBe((-1, -1, true));
        _keyboard.Press(Space).ShouldBeTrue();
        dialogs.IsChecked.ShouldBeFalse();
        _keyboard.Press(Enter).ShouldBeTrue();
        dialogs.IsChecked.ShouldBeTrue();
        dialogs.Current.ShouldNotBeNull();

        _keyboard.Press(ShiftTab);
        (dialogs.FocusedFinding, dialogs.CheckFocused).ShouldBe((1, false));
        _keyboard.Press(Tab);
        _keyboard.Press(Tab);
        (dialogs.FocusIndex, dialogs.CheckFocused).ShouldBe((0, false));
    }

    [Fact]
    public async Task The_answer_carries_the_checkbox_as_it_was_when_a_button_was_chosen()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<DialogAnswer> on = dialogs.AskAsync(WithCheck());
        dialogs.Choose(1);
        (await on).ShouldBe(new DialogAnswer(1, true));

        Task<DialogAnswer> off = dialogs.AskAsync(WithCheck());
        dialogs.ToggleCheck();
        dialogs.Choose(1);
        (await off).ShouldBe(new DialogAnswer(1, false));

        Task<DialogAnswer> none = dialogs.AskAsync(ThreeButtons());
        dialogs.Choose(2);
        (await none).ShouldBe(new DialogAnswer(2, false));
    }

    // Feature 0036 (DQ-253): a dialog with a field, such as the token dialog.

    private static DialogRequest TokenDialog() => ThreeButtons() with
    {
        Buttons = [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)],
        Field = new DialogField("Token", IsPassword: true, SubmitButton: 1),
    };

    [Fact]
    public void A_dialog_with_a_field_opens_with_focus_in_the_field()
    {
        DialogPresenter dialogs = new(_keyboard, _time);

        _ = dialogs.AskAsync(TokenDialog());

        (dialogs.FieldFocused, dialogs.FocusIndex).ShouldBe((true, -1));
    }

    [Fact]
    public void Tab_goes_from_the_field_to_the_buttons_and_back()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.AskAsync(TokenDialog());

        _keyboard.Press(Tab);
        (bool, int) first = (dialogs.FieldFocused, dialogs.FocusIndex);
        _keyboard.Press(Tab);
        _keyboard.Press(Tab);

        (first, (dialogs.FieldFocused, dialogs.FocusIndex)).ShouldBe(((false, 0), (true, -1)));
    }

    [Fact]
    public async Task Enter_in_the_field_saves_and_the_answer_carries_what_was_typed()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<DialogAnswer> answer = dialogs.AskAsync(TokenDialog());
        dialogs.SetFieldText("github_pat_typed");
        _time.Advance(CardPointerGuard.Length);

        _keyboard.Press(Enter).ShouldBeTrue();

        DialogAnswer answered = await answer;
        (answered.Button, answered.Field?.Reveal()).ShouldBe((1, "github_pat_typed"));
    }

    [Fact]
    public async Task Cancel_carries_nothing_typed_and_the_field_is_emptied()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        Task<DialogAnswer> answer = dialogs.AskAsync(TokenDialog());
        dialogs.SetFieldText("github_pat_typed");

        _keyboard.Press(Escape);

        ((await answer).Field, dialogs.FieldIsEmpty).ShouldBe((null, true));
    }

    [Fact]
    public void A_new_dialog_starts_with_its_field_empty()
    {
        DialogPresenter dialogs = new(_keyboard, _time);
        _ = dialogs.AskAsync(TokenDialog());
        dialogs.SetFieldText("github_pat_typed");
        dialogs.Choose(1);

        _ = dialogs.AskAsync(TokenDialog());

        dialogs.FieldIsEmpty.ShouldBeTrue();
    }
}
