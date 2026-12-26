using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// What of a card's view is on screen (feature 0044): it starts the card's wait again when a button comes into view or is moved by something other than the user's scroll
/// (AC-3, infosec L-4), and tells the card's <see cref="CardSight"/> which parts of what it asks about have stayed in view (M-4). UI thread only.
/// </summary>
/// <param name="row">The card's row view.</param>
/// <param name="asked">The parts of the card, from the first the user must have seen to the last, those that show and those that don't.</param>
/// <param name="buttonRow">What the buttons are laid out in: it moves when anything above them in the card changes its height.</param>
internal sealed class CardWatch(View row, IReadOnlyList<View> asked, Layout buttonRow)
{
    /// <summary>
    /// 250 ms: how long a part has to stay in view to count. A frame is not enough: GTK glides to where a key scrolls, about ten frames over a fifth of a second,
    /// and End would show the whole of a command to nobody. Shorter than a card's own wait (<see cref="CardPointerGuard.Length"/>), so one that fits is never held up by it.
    /// </summary>
    internal static readonly TimeSpan LongEnough = TimeSpan.FromMilliseconds(250);

    // Less than this is rounding.
    private const double Moved = 1;

    private CardSight? _sight;
    private IPressTiming? _frames;
    private TimeProvider _time = TimeProvider.System;
    private Action? _restart;
    private bool _holds;

    // What is shown of the row, from its own top; empty when nothing is.
    private (double Top, double Bottom) _view;

    // What has stayed in view since it was painted, and what the view last came to rest at.
    private Sighting? _staying;
    private Sighting? _rested;
    private bool _isUnderCover;
    private int _turn;
    private bool _placesAsked;

    /// <param name="holds">Whether the card's buttons wait for all of it to be seen.</param>
    /// <param name="restart">Starts the card's wait again.</param>
    public void Follow(CardSight sight, bool holds, IPressTiming frames, TimeProvider time, Action restart)
    {
        Unfollow();
        (_sight, _holds, _frames, _time, _restart) = (sight, holds, frames, time, restart);
        buttonRow.PropertyChanged += OnButtonRowChanged;
    }

    public void Unfollow()
    {
        buttonRow.PropertyChanged -= OnButtonRowChanged;
        Rest();
        _sight?.IsSettling = false;
        (_sight, _frames, _restart, _rested) = (null, null, null, null);
        _view = default;
    }

    /// <summary>What is shown of the row, after a scroll or a layout (<see cref="IWatchesTheView.InView"/>).</summary>
    public void InView((double Top, double Bottom) view, bool scrolled, bool settling)
    {
        // Told the same again after a paint, the list has not followed.
        bool isStillToMove = settling && (view != _view || _placesAsked);
        _view = view;
        if (isStillToMove)
        {
            // Once the list has followed they can be where they were on the screen. Did it not, that is seen at the next paint.
            _sight?.IsSettling = true;
            AskForPlaces();
        }
        else
        {
            LookAtPlaces(scrolled);
        }

        Look();
    }

    /// <summary>Where a list so high has to begin, from the row's top, to show the first part not seen yet, whether or not something lies over it.</summary>
    public double? NextUnseen(double listHeight)
    {
        if (_sight is not { } sight || asked.FirstOrDefault(part => part.IsVisible) is not { } first)
        {
            return null;
        }

        // From its beginning the whole card is shown, with its title.
        double unseen = sight.FirstUnseen;
        return unseen <= 0 ? 0 : At(first).Y + unseen - CardSight.Edge(listHeight);
    }

    private bool IsShown => _view.Bottom > _view.Top;

    private void OnButtonRowChanged(object? sender, PropertyChangedEventArgs args)
    {
        // Something in the card changed its height: where that leaves the buttons is known once it is all laid out.
        if (args.PropertyName is nameof(VisualElement.Y) or nameof(VisualElement.Height))
        {
            AskForPlaces();
        }
    }

    private void AskForPlaces()
    {
        if (!_placesAsked && _frames is { } frames)
        {
            _placesAsked = true;
            frames.AfterPaint(() =>
            {
                _placesAsked = false;
                _sight?.IsSettling = false;
                LookAtPlaces(scrolled: false);
                Look();
            });
        }
    }

    private void LookAtPlaces(bool scrolled)
    {
        ContentButton[] buttons = [.. buttonRow.Children.OfType<ContentButton>().Where(button => button.IsVisible)];
        if (_sight is not { } sight || buttons.Any(button => button.Height <= 0))
        {
            // Not laid out yet.
            return;
        }

        sight.IsSettling = false;
        (double X, double Y, double Seen)[] now = [.. buttons.Select(Place)];
        (double X, double Y, double Seen)[]? before = sight.Places;
        sight.Places = now;
        if (now.Where((place, index) => IsNew(before is { } was && was.Length == now.Length ? was[index] : default, place)).Any())
        {
            _restart?.Invoke();
        }

        // More of it than was seen, as a button cut by the view's edge has not been seen whole; or it is somewhere else, and the user didn't scroll there.
        bool IsNew((double X, double Y, double Seen) was, (double X, double Y, double Seen) place) =>
            place.Seen > was.Seen || (!scrolled && place.Seen > 0 && (Math.Abs(place.Y - was.Y) > Moved || Math.Abs(place.X - was.X) > Moved));
    }

    private (double X, double Y, double Seen) Place(ContentButton button)
    {
        (double x, double y) = At(button);
        double seen = IsShown ? Math.Max(0, Math.Min(y + button.Height, _view.Bottom) - Math.Max(y, _view.Top)) : 0;
        return (x, y - _view.Top, seen);
    }

    private (double X, double Y) At(View part)
    {
        (double x, double y) = (0, 0);
        for (Element? at = part; at is VisualElement element && !ReferenceEquals(element, row); at = at.Parent)
        {
            (x, y) = (x + element.X, y + element.Y);
        }

        return (x, y);
    }

    private Sighting? Now()
    {
        View[] shown = [.. asked.Where(part => part.IsVisible)];
        if (!IsShown || shown.Length == 0 || shown.Any(part => part.Height <= 0))
        {
            return null;
        }

        double top = At(shown[0]).Y;
        return new Sighting(shown[0].Width, At(shown[^1]).Y + shown[^1].Height - top, _view.Top - top, _view.Bottom - top);
    }

    private void Look()
    {
        if (!_holds || _sight is not { IsWhole: false } sight)
        {
            Rest();
        }
        else if (Now() is not { } now)
        {
            LookUnderCover(sight);
        }
        else if (_staying is { } staying)
        {
            _staying = staying.And(now);
        }
        else if (_rested != now)
        {
            Wait(now);
        }
    }

    private void Rest()
    {
        _turn++;
        _staying = null;
        _isUnderCover = false;
    }

    // Nothing is seen under a dialog, a menu or a panel: when that stays, the card says why it allows nothing, as with a part out of view.
    private void LookUnderCover(CardSight sight)
    {
        bool isUnderCover = VirtualList.Around(row) is { IsShownUnderACover: true };
        if (isUnderCover && _isUnderCover)
        {
            return;
        }

        Rest();
        if (isUnderCover && !sight.IsHeld)
        {
            _isUnderCover = true;
            int turn = _turn;
            _frames?.AfterPaint(() => Covered(turn, _time.GetTimestamp()));
        }
    }

    private void Covered(int turn, long since)
    {
        if (turn != _turn)
        {
            return;
        }

        if (_time.GetElapsedTime(since) < LongEnough)
        {
            _frames?.AfterPaint(() => Covered(turn, since));
            return;
        }

        Rest();
        _sight?.Hold();
    }

    private void Wait(Sighting now)
    {
        Rest();
        _staying = now;
        int turn = _turn;
        _frames?.AfterPaint(() => Painted(turn, now, _time.GetTimestamp()));
    }

    // Each frame since the first, until the view was there for long enough: a window that isn't painted shows nothing.
    private void Painted(int turn, Sighting first, long since)
    {
        if (turn != _turn || _staying is not { } stayed || _sight is not { } sight)
        {
            return;
        }

        if (_time.GetElapsedTime(since) < LongEnough)
        {
            _frames?.AfterPaint(() => Painted(turn, first, since));
            return;
        }

        sight.Add(stayed);
        if (sight.IsWhole || Now() is not { } next)
        {
            Rest();
        }
        else if (next != first || stayed != first)
        {
            // It moved, also when it is back where it was: what stayed is less than what is there now.
            Wait(next);
        }
        else
        {
            // It stands still, with a part never seen.
            _rested = next;
            Rest();
            sight.Hold();
        }
    }
}
