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

    [Fact]
    public void A_focused_button_activated_from_the_keyboard_answers_at_once()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);

        Button(view, "Deny").ActivateFromKeyboard();

        row.Pressed.ShouldBe(ApprovalAnswer.Deny);
    }

    [Fact]
    public void Binding_the_card_again_starts_the_guard_again()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);
        view.BindingContext = null;
        view.BindingContext = row;
        _time.Advance(JustUnder);

        Button(view, "Allow once").Activate();

        row.IsPending.ShouldBeTrue();
    }

    [Fact]
    public void Arming_the_card_starts_the_guard_again()
    {
        ApprovalCardRow row = Approval();
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);

        row.Arm();
        _time.Advance(JustUnder);
        Button(view, "Allow once").Activate();

        row.IsPending.ShouldBeTrue();
    }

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
    public void Binding_a_sign_off_card_again_starts_the_guard_again()
    {
        GateCardRow row = new(new GateCard(9, "brief_ok", [], [GateAnswers.Accept]), (_, _) => Task.CompletedTask, time: _time);
        View view = Bound(row);
        _time.Advance(CardPointerGuard.Length);
        view.BindingContext = null;
        view.BindingContext = row;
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

    private ApprovalCardRow Approval() =>
        new(new ApprovalCard(5, 4, "Bash", ToolKind.Command, "npm install --save-dev msw", null, "Every command asks first in this thread.",
            ApprovalOfferKind.Exact, OfferLabel: null, 0), (_, _) => Task.CompletedTask, _time);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static ContentButton Button(View view, string name) =>
        ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>()
            .Single(button => SemanticProperties.GetDescription(button) == name);
}
