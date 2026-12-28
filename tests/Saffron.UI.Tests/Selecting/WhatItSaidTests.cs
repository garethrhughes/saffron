using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>Feature 0047, DQ-479 (infosec H-S16 to H-S18): how high the box is that holds what a blocked agent said, beside Saffron's sentence and the buttons under it.</summary>
public sealed class WhatItSaidTests
{
    private static readonly string Long = string.Join('\n', Enumerable.Range(1, 200).Select(line => "line " + line));

    private static ShownThread Blocked(double window, double list, string? said = null, string before = "before")
    {
        ShownThread thread = new(list, new UserMessageItem(1, before));
        thread.Do(() =>
        {
            // Only its height is asked for: the list is laid out by the test.
            BoxView around = new();
            ((IView)around).Arrange(new Rect(0, 0, 1440, window));
            thread.List.Parent = around;
        });
        thread.Apply(new RoundsCardChanged(new RoundsCard(50, 2, "developer") { Reason = LoopEndReason.Blocked, Blocked = new MarkedText(said ?? Long, []) }));
        thread.Settle();
        return thread;
    }

    private static ReadBox BoxOf(ShownThread thread) => ((IVisualTreeElement)thread.ViewOf(1)).GetVisualTreeDescendants().OfType<ReadBox>().Single();

    private static double RestOf(ShownThread thread) => thread.ViewOf(1).Height - BoxOf(thread).Pane.Height;

    [Theory]
    [InlineData(640, 188)]
    [InlineData(799, 188)]
    [InlineData(800, 320)]
    [InlineData(900, 320)]
    public void With_room_the_window_says_how_high_it_is(double window, double high)
    {
        using ShownThread thread = Blocked(window, 700);

        BoxOf(thread).Pane.Height.ShouldBe(high);
    }

    /// <summary>The room is the thread's own, whatever takes it from the window: its header, the composer or the drawer.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(150)]
    public void It_gives_way_to_the_rest_of_the_card(double less)
    {
        using ShownThread roomy = Blocked(900, 700);
        double rest = RestOf(roomy);

        using ShownThread thread = Blocked(900, rest + 320 - less);

        BoxOf(thread).Pane.Height.ShouldBe(320 - less, 1);
        thread.ViewOf(1).Height.ShouldBeLessThanOrEqualTo(thread.List.Height);
    }

    /// <summary>Three lines at least: with less room than that the end of the card, with the sentence and the buttons, is what shows.</summary>
    [Fact]
    public void With_no_room_it_keeps_three_lines_and_the_buttons_are_in_view()
    {
        using ShownThread roomy = Blocked(900, 700);

        using ShownThread thread = Blocked(900, RestOf(roomy) + 20);

        BoxOf(thread).Pane.Height.ShouldBe(Metrics.QuestionCard.SaidLeastHeight);
        thread.List.ScrollY.ShouldBe(thread.List.Extent - thread.List.Height, 1);
    }

    [Fact]
    public void A_short_text_is_as_high_as_it_is()
    {
        using ShownThread thread = Blocked(900, 700, "One line.");

        BoxOf(thread).Pane.Height.ShouldBeLessThan(60);
    }

    /// <summary>The drawer opens under a card that waits: its buttons move, so a press aimed at what was there is ignored for a while; the text stays where it was read to.</summary>
    [Fact]
    public void When_its_height_changes_the_wait_begins_again_and_the_text_keeps_its_place()
    {
        using ShownThread thread = Blocked(900, 700);
        QuestionCardRow card = (QuestionCardRow)thread.Row(1);
        ReadBox box = BoxOf(thread);
        IScrollViewController pane = (IScrollViewController)box.Pane;
        thread.Do(() => pane.ScrollToRequested += (_, args) => pane.SetScrolledPosition(0, Math.Clamp(args.ScrollY, 0, box.ContentHeight - box.Pane.Height)));
        thread.Do(() => box.ShowFrom(100));
        box.Offset.ShouldBe(100);
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        double rest = RestOf(thread);
        thread.Do(() => ((IView)thread.List).Arrange(new Rect(0, 0, ShownThread.Width, rest + 200)));
        thread.Settle();

        box.Pane.Height.ShouldBe(200, 1);
        box.Offset.ShouldBe(100);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();

        // All of it is reached by scrolling.
        thread.Harness.Ui.Run(() => box.ShowFrom(double.MaxValue)).ShouldBe(box.ContentHeight - box.Pane.Height, 1);
    }

    /// <summary>At the end of a long thread the buttons stay where they are as the box grows over them: the card is another to read all the same.</summary>
    [Fact]
    public void It_begins_again_also_when_the_buttons_stay_in_their_place()
    {
        using ShownThread thread = Blocked(799, 700, before: string.Join('\n', Enumerable.Repeat("word", 100)));
        QuestionCardRow card = (QuestionCardRow)thread.Row(1);
        thread.Harness.Time.Advance(CardPointerGuard.Length);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
        double top = thread.List.Extent - thread.List.Height;

        thread.Do(() => ((IView)thread.List.Parent).Arrange(new Rect(0, 0, 1440, 800)));
        thread.Do(() => ((IView)thread.List).Arrange(new Rect(0, 0, ShownThread.Width, 700)));
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse("from the moment that it changes, before anything is painted");
        thread.Settle();

        (BoxOf(thread).Pane.Height, thread.List.ScrollY).ShouldBe((320, top + 132));
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeFalse();
    }

    /// <summary>It changes only with the room: laying it out again and again leaves it, and the wait, alone.</summary>
    [Fact]
    public void A_layout_that_changes_nothing_starts_no_wait()
    {
        using ShownThread thread = Blocked(900, 420);
        QuestionCardRow card = (QuestionCardRow)thread.Row(1);
        double high = BoxOf(thread).Pane.Height;
        thread.Harness.Time.Advance(CardPointerGuard.Length);

        thread.Do(() => ((IView)thread.List).Arrange(new Rect(0, 0, ShownThread.Width, 420)));
        thread.Settle();

        BoxOf(thread).Pane.Height.ShouldBe(high);
        thread.Harness.Ui.Run(card.AcceptsPointerPress).ShouldBeTrue();
    }
}
