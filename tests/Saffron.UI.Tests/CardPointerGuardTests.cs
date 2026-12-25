using Microsoft.Maui.Controls;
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
/// it. A focused button activated from the keyboard answers at once, as before (D-19). Time is the test's clock.
/// </summary>
public sealed class CardPointerGuardTests
{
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

    /// <summary>The window can stand still between a press and its handling: it was aimed at what was there when it was made.</summary>
    [Fact]
    public void A_press_made_before_the_guard_had_passed_is_ignored_however_late_it_is_handled()
    {
        TimeSpan age = CardPointerGuard.Length;
        ApprovalCardRow row = Approval(() => age);
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length + JustUnder);

        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeTrue();

        age -= TimeSpan.FromMilliseconds(1);
        Button(view, "Allow once").Activate();
        row.IsPending.ShouldBeFalse();
    }

    [Fact]
    public void A_focused_button_activated_from_the_keyboard_answers_at_once()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);

        Button(view, "Deny").ActivateFromKeyboard();

        row.Pressed.ShouldBe(ApprovalAnswer.Deny);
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
        CardPointerGuard guard = new(_time);
        guard.Arm(1);
        _time.Advance(CardPointerGuard.Length);

        guard.Arm(2);
        _time.Advance(JustUnder);

        guard.AcceptsPointerPress().ShouldBeFalse();
    }

    [Fact]
    public void A_guard_armed_again_for_the_same_request_keeps_its_start()
    {
        CardPointerGuard guard = new(_time);
        guard.Arm(1);
        _time.Advance(CardPointerGuard.Length);

        guard.Arm(1);

        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    [Fact]
    public void Restarting_the_guard_starts_it_again_for_the_same_request()
    {
        // Round 4 (infosec R3-1): a reveal moved the card under the pointer.
        CardPointerGuard guard = new(_time);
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
        CardPointerGuard guard = new(clock);
        guard.Arm(1);

        clock.Step(CardPointerGuard.Length, wallClockBy: TimeSpan.FromHours(-1));

        guard.AcceptsPointerPress().ShouldBeTrue();
    }

    [Fact]
    public void A_card_never_shown_takes_no_pointer_press() =>
        new CardPointerGuard(_time).AcceptsPointerPress().ShouldBeFalse();

    [Fact]
    public void A_pointer_press_on_a_sign_off_card_just_shown_is_ignored()
    {
        GateCardRow row = new(new GateCard(9, "brief_ok", [], [GateAnswers.Accept]), (_, _) => Task.CompletedTask, time: _time);
        View view = Bound(row);
        _time.Advance(JustUnder);

        Button(view, "Approve").Activate();

        row.IsPending.ShouldBeTrue();
    }

    [Fact]
    public void A_pointer_press_on_a_rounds_card_once_the_guard_has_passed_answers_it()
    {
        RoundsCardRow row = new(new RoundsCard(9, 3, "reviewer"), (_, _) => Task.CompletedTask, _time);
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);

        Button(view, "One more round").Activate();

        row.Pressed.ShouldBe(nameof(RoundsAnswer.OneMoreRound));
    }

    private ApprovalCardRow Approval(Func<TimeSpan>? pressAge = null) =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm install --save-dev msw", null, "Every command asks first in this thread.",
            ApprovalOfferKind.Exact, OfferLabel: null, 0), (_, _) => Task.CompletedTask, _time, pressAge);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static ContentButton Button(View view, string name) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(button => SemanticProperties.GetDescription(button) == name);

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
