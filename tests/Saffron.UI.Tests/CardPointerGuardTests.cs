using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0027, round 2 (infosec L-1): a card that has just moved under the pointer (bound or brought into view) ignores a
/// pointer press for <see cref="CardPointerGuard.Length"/>, so a click aimed at the row that was there does not answer
/// it. A key press waits as long (feature 0044): it can have been typed ahead. Time is the test's clock.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class CardPointerGuardTests : IDisposable
{
    public void Dispose() => KeyboardState.Reset();

    private static readonly TimeSpan JustUnder = CardPointerGuard.Length - TimeSpan.FromMilliseconds(1);

    private readonly ManualTimeProvider _time = new();

    [Fact]
    public void The_guard_is_about_four_hundred_milliseconds() =>
        CardPointerGuard.Length.ShouldBe(TimeSpan.FromMilliseconds(400));

    [Fact]
    public void A_pointer_press_on_an_approval_card_just_shown_is_ignored()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);
        _time.Advance(JustUnder);

        Button(view, "Allow once").Activate();

        row.IsPending.ShouldBeTrue();
    }

    [Fact]
    public void A_pointer_press_once_the_guard_has_passed_answers_the_approval_card()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);

        Button(view, "Allow once").Activate();

        row.Pressed.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    /// <summary>
    /// Feature 0044 (re-check, Major): a key typed ahead, the second of two quick Returns, was made for what was there before. Each press is a fresh one, not a repeat; Enter
    /// and Space both reach a button as this.
    /// </summary>
    [Theory]
    [InlineData(120, false)]
    [InlineData(300, false)]
    [InlineData(399, false)]
    [InlineData(400, true)]
    public void A_key_press_waits_as_long_as_a_pointers(int after, bool answers)
    {
        ApprovalCardRow approval = Approval();
        RoundsCardRow rounds = Rounds();
        ContentButton[] buttons = [Button(Bound(approval), "Allow once"), Button(Bound(rounds), "One more round")];
        _time.Advance(TimeSpan.FromMilliseconds(after));

        foreach (ContentButton button in buttons)
        {
            button.BeginKeyboardPress();
            button.ActivateFromKeyboard();
        }

        approval.IsPending.ShouldBe(!answers);
        rounds.IsPending.ShouldBe(!answers);
    }

    /// <summary>An assistive technology's action begins with no key: it waits for the card to have been on screen as a press does, and then answers.</summary>
    [Fact]
    public void An_action_that_began_with_no_key_waits_too()
    {
        ApprovalCardRow row = Approval();
        ContentButton deny = Button(Bound(row), "Deny");

        deny.ActivateFromKeyboard();
        row.IsPending.ShouldBeTrue();

        _time.Advance(CardPointerGuard.Length);
        deny.ActivateFromKeyboard();
        row.Pressed.ShouldBe(ApprovalAnswer.Deny);
    }

    /// <summary>The window can stand still between a press and its handling: it was aimed at what was there when it was made.</summary>
    [Fact]
    public void A_press_made_before_the_guard_had_passed_is_ignored_however_late_it_is_handled()
    {
        TestKeyboard presses = new() { PressAge = CardPointerGuard.Length };
        ApprovalCardRow row = Approval(presses);
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length + JustUnder);

        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeTrue();

        presses.PressAge -= TimeSpan.FromMilliseconds(1);
        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeFalse();
    }

    /// <summary>Infosec M-1: making a card ready to be drawn can take the window seconds, and until it is painted the user sees what was there before.</summary>
    [Fact]
    public void A_press_made_after_a_card_was_bound_but_before_it_was_painted_is_ignored()
    {
        TestKeyboard presses = new() { HoldsFrames = true };
        ApprovalCardRow row = Approval(presses);
        View view = Bound(row);
        _time.Advance(TimeSpan.FromSeconds(2));
        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeTrue("nobody has seen it");

        presses.Paint();
        presses.PressAge = TimeSpan.FromSeconds(1);
        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeTrue();

        presses.PressAge = TimeSpan.Zero;
        _time.Advance(CardPointerGuard.Length);
        Button(view, "Allow once").Activate();
        row.Pressed.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    [Fact]
    public void A_card_moved_into_view_waits_until_it_is_painted_there()
    {
        TestKeyboard presses = new() { HoldsFrames = true };
        CardPointerGuard guard = new(_time, presses);
        guard.Arm(1);
        presses.Paint();
        _time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeTrue();

        guard.Restart();
        _time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeFalse();

        presses.Paint();
        _time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    /// <summary>The paint of what was there before says nothing of what is there now.</summary>
    [Fact]
    public void Only_the_last_start_counts_its_paint()
    {
        HeldPaints presses = new();
        CardPointerGuard guard = new(_time, presses);
        guard.Arm(1);
        guard.Arm(2);

        presses.Asked[0]();
        _time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeFalse();

        presses.Asked[1]();
        _time.Advance(CardPointerGuard.Length);
        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    /// <summary>Infosec L-2: it was aimed at what was there as it began, however long the button is held.</summary>
    [Fact]
    public void A_press_that_began_too_early_is_ignored_when_it_ends_later()
    {
        ApprovalCardRow row = Approval();
        ContentButton button = Button(Bound(row), "Allow once");
        _time.Advance(JustUnder);
        button.BeginPointerPress();
        _time.Advance(CardPointerGuard.Length);

        button.Activate();
        row.IsPending.ShouldBeTrue();

        button.BeginPointerPress();
        button.Activate();
        row.Pressed.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    /// <summary>A card can take the place of the one a press began on, before the press ends.</summary>
    [Fact]
    public void A_press_does_not_answer_a_card_that_came_under_it()
    {
        View view = Bound(Approval());
        ContentButton button = Button(view, "Allow once");
        _time.Advance(CardPointerGuard.Length);
        button.BeginPointerPress();
        ApprovalCardRow next = Approval();
        view.BindingContext = next;

        button.Activate();

        next.IsPending.ShouldBeTrue();
    }

    /// <summary>An assistive technology's action is no pointer's, also after a press that was let go elsewhere.</summary>
    [Fact]
    public void A_press_let_go_elsewhere_holds_no_key_back()
    {
        ApprovalCardRow row = Approval();
        ContentButton button = Button(Bound(row), "Deny");
        button.BeginPointerPress();
        _time.Advance(CardPointerGuard.Length);

        button.ActivateFromKeyboard();

        row.Pressed.ShouldBe(ApprovalAnswer.Deny);
    }

    [Fact]
    public void A_press_of_an_unknown_age_is_ignored()
    {
        TestKeyboard presses = new() { PressAge = TimeSpan.MaxValue };
        CardPointerGuard guard = new(_time, presses);
        guard.Arm(1);
        _time.Advance(TimeSpan.FromDays(1));

        guard.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public void A_button_the_user_tabs_to_on_a_card_long_on_screen_answers_at_once()
    {
        ApprovalCardRow row = Approval();
        ContentButton deny = Button(Bound(row), "Deny");
        _time.Advance(CardPointerGuard.Length);

        FocusCame(deny, byUser: true);
        deny.BeginKeyboardPress();
        deny.ActivateFromKeyboard();

        row.Pressed.ShouldBe(ApprovalAnswer.Deny);
    }

    /// <summary>A panel or a dialog that closes gives the focus back to the button that had it, and what had it can be hidden: the key typed next was not for the card.</summary>
    [Fact]
    public void A_button_that_gets_the_focus_by_saffrons_doing_waits_again()
    {
        ApprovalCardRow approval = Approval();
        RoundsCardRow rounds = Rounds();
        ContentButton[] buttons = [Button(Bound(approval), "Allow once"), Button(Bound(rounds), "One more round")];
        _time.Advance(CardPointerGuard.Length);
        foreach (ContentButton button in buttons)
        {
            FocusCame(button, byUser: false);
            button.BeginKeyboardPress();
            button.ActivateFromKeyboard();
        }

        (approval.IsPending, rounds.IsPending).ShouldBe((true, true));
        _time.Advance(CardPointerGuard.Length);
        foreach (ContentButton button in buttons)
        {
            button.BeginKeyboardPress();
            button.ActivateFromKeyboard();
        }

        (approval.IsPending, rounds.IsPending).ShouldBe((false, false));
    }

    [Fact]
    public void Binding_the_same_request_again_does_not_restart_the_guard()
    {
        // Round 3 (reviewer Minor, infosec I-1): only a new request moves a card under the pointer.
        ApprovalCardRow row = Approval();
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);
        view.BindingContext = null;
        view.BindingContext = row;

        Button(view, "Allow once").Activate();

        row.Pressed.ShouldBe(ApprovalAnswer.AllowOnce);
    }

    [Fact]
    public void A_guard_armed_for_a_new_request_starts_again()
    {
        CardPointerGuard guard = new(_time, new TestKeyboard());
        guard.Arm(1);
        _time.Advance(CardPointerGuard.Length);

        guard.Arm(2);
        _time.Advance(JustUnder);

        guard.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public void A_guard_armed_again_for_the_same_request_keeps_its_start()
    {
        CardPointerGuard guard = new(_time, new TestKeyboard());
        guard.Arm(1);
        _time.Advance(CardPointerGuard.Length);

        guard.Arm(1);

        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    [Fact]
    public void Restarting_the_guard_starts_it_again_for_the_same_request()
    {
        // Round 4 (infosec R3-1): a reveal moved the card under the pointer.
        CardPointerGuard guard = new(_time, new TestKeyboard());
        guard.Arm(1);
        _time.Advance(CardPointerGuard.Length);

        guard.Restart();
        _time.Advance(JustUnder);

        guard.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public void The_guard_reads_a_clock_that_only_moves_forward()
    {
        // Round 4 (infosec R3-2): a wall clock set back an hour must not hold a press back for that hour.
        SteppedClock clock = new();
        CardPointerGuard guard = new(clock, new TestKeyboard());
        guard.Arm(1);

        clock.Step(CardPointerGuard.Length, wallClockBy: TimeSpan.FromHours(-1));

        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    [Fact]
    public void A_card_never_shown_takes_no_pointer_press() =>
        new CardPointerGuard(_time, new TestKeyboard()).AcceptsPointerPress().ShouldBeFalse();

    [Fact]
    public void A_pointer_press_on_a_sign_off_card_just_shown_is_ignored()
    {
        GateCardRow row = new(new GateCard(9, "brief_ok", [], [GateAnswers.Accept]), (_, _) => Task.CompletedTask, new TestKeyboard(), time: _time);
        View view = Bound(row);
        _time.Advance(JustUnder);

        Button(view, "Approve").Activate();

        row.IsPending.ShouldBeTrue();
    }

    [Fact]
    public void A_pointer_press_on_a_rounds_card_once_the_guard_has_passed_answers_it()
    {
        RoundsCardRow row = new(new RoundsCard(9, 3, "reviewer"), (_, _) => Task.CompletedTask, new TestKeyboard(), _time);
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);

        Button(view, "One more round").Activate();

        row.Pressed.ShouldBe(nameof(RoundsAnswer.OneMoreRound));
    }

    private ApprovalCardRow Approval(TestKeyboard? presses = null) =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm install --save-dev msw", null, "Every command asks first in this thread.",
            ApprovalOfferKind.Exact, OfferLabel: null, 0), (_, _) => Task.CompletedTask, presses ?? new TestKeyboard(), _time);

    private RoundsCardRow Rounds() => new(new RoundsCard(5, 3, "reviewer"), (_, _) => Task.CompletedTask, new TestKeyboard(), _time);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return SeenCard.Show(view);
    }

    private static void FocusCame(ContentButton button, bool byUser)
    {
        button.SetKeyboardFocus(true, byUser);
        button.SetKeyboardFocus(false);
    }

    private static ContentButton Button(View view, string name) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(button => SemanticProperties.GetDescription(button) == name);

    private sealed class HeldPaints : IPressTiming
    {
        public List<Action> Asked { get; } = [];

        public TimeSpan PressAge => TimeSpan.Zero;

        public void AfterPaint(Action painted) => Asked.Add(painted);
    }

    // A wall clock and a monotonic timestamp that move apart, as when the user sets the system time.
    private sealed class SteppedClock : TimeProvider
    {
        private DateTimeOffset _wall = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => _wall;

        public override long GetTimestamp() => _ticks;

        public void Step(TimeSpan by, TimeSpan wallClockBy)
        {
            _ticks += by.Ticks;
            _wall += wallClockBy;
        }
    }
}
