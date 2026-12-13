using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// A keyboard stop (feature 0005, section 10.4): a group or a list that is one Tab stop and takes the keys pressed
/// while it has focus. The platform says which stop has focus; the stop's own handler says which keys it used.
/// </summary>
[Collection(nameof(KeyboardStopTests))]
[CollectionDefinition(nameof(KeyboardStopTests), DisableParallelization = true)]
public sealed class KeyboardStopTests : IDisposable
{
    private static readonly KeyChord Down = new(KeyModifiers.None, KeyboardStop.Down);
    private static readonly KeyChord Up = new(KeyModifiers.None, KeyboardStop.Up);

    private readonly List<KeyChord> _seen = [];

    public void Dispose() => KeyboardStop.Reset();

    private ContentView Stop(Func<KeyChord, bool>? keys = null)
    {
        ContentView view = new();
        KeyboardStop.SetKeys(view, keys ?? (chord =>
        {
            _seen.Add(chord);
            return chord == Down;
        }));
        return view;
    }

    [Fact]
    public void With_no_stop_in_focus_a_key_is_nobodys()
    {
        Stop();

        KeyboardStop.Offer(Down).ShouldBeFalse();
        _seen.ShouldBeEmpty();
    }

    [Fact]
    public void The_stop_in_focus_is_offered_the_key_and_says_whether_it_used_it()
    {
        ContentView stop = Stop();
        KeyboardStop.SetFocused(stop, true);

        KeyboardStop.Offer(Down).ShouldBeTrue();
        KeyboardStop.Offer(Up).ShouldBeFalse();

        _seen.ShouldBe([Down, Up]);
        KeyboardStop.Focused.ShouldBeSameAs(stop);
    }

    [Fact]
    public void A_stop_that_lost_focus_is_offered_nothing()
    {
        ContentView stop = Stop();
        KeyboardStop.SetFocused(stop, true);
        KeyboardStop.SetFocused(stop, false);

        KeyboardStop.Offer(Down).ShouldBeFalse();
        _seen.ShouldBeEmpty();
        KeyboardStop.Focused.ShouldBeNull();
    }

    [Fact]
    public void Focus_moving_from_one_stop_to_the_next_is_not_undone_by_the_first_ones_leave()
    {
        // GTK tells the stop that gets focus before, or after, it tells the one that lost it.
        ContentView first = Stop();
        List<KeyChord> second = [];
        ContentView next = Stop(chord =>
        {
            second.Add(chord);
            return true;
        });
        KeyboardStop.SetFocused(first, true);
        KeyboardStop.SetFocused(next, true);
        KeyboardStop.SetFocused(first, false);

        KeyboardStop.Offer(Down).ShouldBeTrue();

        second.ShouldBe([Down]);
        _seen.ShouldBeEmpty();
    }

    [Fact]
    public void A_stop_that_is_hidden_is_offered_nothing_even_if_nobody_said_it_lost_focus()
    {
        ContentView stop = Stop();
        KeyboardStop.SetFocused(stop, true);
        stop.IsVisible = false;

        KeyboardStop.Offer(Down).ShouldBeFalse();
        _seen.ShouldBeEmpty();
    }

    [Fact]
    public void A_view_that_is_no_stop_never_takes_the_keys()
    {
        ContentView plain = new();
        KeyboardStop.SetFocused(plain, true);

        KeyboardStop.Offer(Down).ShouldBeFalse();
        KeyboardStop.Focused.ShouldBeNull();
    }

    [Fact]
    public void Asking_for_focus_goes_to_the_platform_when_it_has_said_how()
    {
        ContentView stop = Stop();
        List<View> asked = [];
        KeyboardStop.FocusRequested = view =>
        {
            asked.Add(view);
            return true;
        };

        KeyboardStop.Focus(stop).ShouldBeTrue();

        asked.ShouldBe([stop]);
    }

    [Fact]
    public void Focus_entering_and_leaving_a_stop_is_said_once_each()
    {
        ContentView stop = Stop();
        int changes = 0;
        void Count() => changes++;
        KeyboardStop.FocusedChanged += Count;
        try
        {
            KeyboardStop.SetFocused(stop, true);
            KeyboardStop.SetFocused(stop, true);
            KeyboardStop.SetFocused(stop, false);
        }
        finally
        {
            KeyboardStop.FocusedChanged -= Count;
        }

        changes.ShouldBe(2);
    }
}
