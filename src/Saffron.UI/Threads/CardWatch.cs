using System.ComponentModel;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// Where the buttons of a card are on screen (feature 0044): it starts the card's wait again when a button comes into view or is moved by something other than the user's scroll
/// (AC-3, infosec L-4), and lets a key answer only on a button that is in view. UI thread only.
/// </summary>
/// <param name="row">The card's row view.</param>
/// <param name="buttonRow">What the buttons are laid out in: it moves when anything above them in the card changes its height.</param>
internal sealed class CardWatch(View row, Layout buttonRow)
{
    // Less than this is rounding.
    private const double Moved = 1;

    private CardSight? _sight;
    private IPressTiming? _frames;
    private Action? _restart;

    // What is shown of the row, from its own top; empty when nothing is.
    private (double Top, double Bottom) _view;
    private bool _placesAsked;

    /// <param name="restart">Starts the card's wait again.</param>
    public void Follow(CardSight sight, IPressTiming frames, Action restart)
    {
        Unfollow();
        (_sight, _frames, _restart) = (sight, frames, restart);
        buttonRow.PropertyChanged += OnButtonRowChanged;
    }

    public void Unfollow()
    {
        buttonRow.PropertyChanged -= OnButtonRowChanged;
        _sight?.IsSettling = false;
        _sight?.IsSelecting = false;
        (_sight, _frames, _restart) = (null, null, null);
        _view = default;
    }

    /// <summary>What is shown of the row, after a scroll or a layout (<see cref="IWatchesTheView.InView"/>).</summary>
    public void InView((double Top, double Bottom) view, bool scrolled, bool settling)
    {
        _sight?.IsSelecting = VirtualList.Around(row) is { IsSelecting: true } or { HasMenu: true };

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
    }

    /// <summary>
    /// <paramref name="button"/> lets something happen: a key on it counts only while the button itself is in view (feature 0048, infosec L-1). It can have the keyboard
    /// while the thread is somewhere else, as nothing scrolls when a dialog or the menu gives the keyboard back. A key that finds it out of view brings the card there
    /// instead, which begins the wait again.
    /// </summary>
    /// <param name="accepts">What else is asked of a key.</param>
    public Func<bool> InView(ContentButton button, Func<bool> accepts) => () => IsInView(button) && accepts();

    /// <summary>For each button that <see cref="InView(ContentButton, Func{bool})"/> is asked about, once: shows the card where a key was refused as the button is out of view.</summary>
    public void ShowsCard(ContentButton button) => button.KeyboardPressRefused += (_, _) =>
    {
        if (!IsInView(button) && _sight is { MayMove: false })
        {
            // A card that waits is the thread's last row, with its buttons at its end.
            VirtualList.Around(row)?.ShowEnd();
        }
    };

    private bool IsInView(ContentButton button) => Place(button).Seen > 0;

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
}
