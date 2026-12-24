using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>How far a page is scrolled for a form that opened in it (feature 0040). That it does is checked in the drive, check-connections.sh.</summary>
public sealed class FormScrollTests
{
    private const double Window = 500;

    [Theory]
    [InlineData(100, 400, 0, 0)] // in view: left alone
    [InlineData(400, 700, 0, 200)] // its end is under the edge: as far as that needs, no further
    [InlineData(100, 400, 250, 100)] // its start is over the edge
    [InlineData(300, 900, 0, 300)] // higher than the window: from its start, where what is said over the field is
    [InlineData(-10, 200, 0, 0)]
    public void It_scrolls_no_more_than_shows_the_form_from_its_start(double top, double bottom, double scrolled, double expected) =>
        FormScroll.ScrollFor(top, bottom, scrolled, Window).ShouldBe(expected);

    [Fact]
    public void The_head_finishes_its_scrolls() => VirtualList.FinishesShortScrolls(new FormScroll()).ShouldBeTrue();

    /// <summary>A page 1000 high in a window of 500, with a form in it from 600 to 800, and where the page was asked to scroll to.</summary>
    private sealed class Opened
    {
        public Opened()
        {
            ManualDispatch.Install();
            ManualDispatch.Begin();
            Ui = new FormScroll();
            Ui.ScrollToRequested += (_, asked) => Asked.Add(asked.ScrollY);
        }

        public VerticalStackLayout Page { get; } = new();

        public FormScroll Ui { get; }

        public BoxView Form { get; } = new();

        public List<double> Asked { get; } = [];

        public async Task PlaceAsync()
        {
            Page.Add(Form);
            Ui.Content = Page;
            Ui.Frame = new Rect(0, 0, 400, 500);
            Form.Frame = new Rect(0, 600, 400, 200);
            Ui.Bring(Form, 0);
            Asked.ShouldBeEmpty("it has no place yet");
            Page.Frame = new Rect(0, 0, 400, 1000);
            await Ui.Placing.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
            ManualDispatch.Pump();
            Asked.ShouldBe([300]);
            ((IScrollViewController)Ui).SetScrolledPosition(0, 300);
            Asked.Clear();
        }
    }

    [Fact]
    public async Task A_form_asked_for_while_it_is_open_is_shown_at_once_and_nothing_is_kept()
    {
        Opened opened = new();
        await opened.PlaceAsync();
        ((IScrollViewController)opened.Ui).SetScrolledPosition(0, 0);

        opened.Ui.Bring(opened.Form, 0);

        opened.Asked.ShouldBe([300]);
        opened.Ui.IsAwaitingPlace.ShouldBeFalse("a later change of the page would take it away from where the user is by then");
    }

    [Fact]
    public async Task A_form_that_was_closed_waits_for_its_place_again()
    {
        Opened opened = new();
        await opened.PlaceAsync();
        opened.Form.IsVisible = false;
        opened.Form.IsVisible = true;

        opened.Ui.Bring(opened.Form, 0);

        (opened.Asked.Count, opened.Ui.IsAwaitingPlace).ShouldBe((0, true));
    }

    [Fact]
    public async Task A_form_that_waits_for_its_place_is_let_go_when_the_page_is_scrolled_or_it_closes()
    {
        Opened opened = new();
        await opened.PlaceAsync();
        opened.Form.IsVisible = false;
        opened.Form.IsVisible = true;
        opened.Ui.Bring(opened.Form, 0);

        ((IScrollViewController)opened.Ui).SetScrolledPosition(0, 120);
        opened.Ui.IsAwaitingPlace.ShouldBeFalse();

        opened.Ui.Bring(opened.Form, 0);
        opened.Form.IsVisible = false;
        opened.Ui.IsAwaitingPlace.ShouldBeFalse();
    }
}
