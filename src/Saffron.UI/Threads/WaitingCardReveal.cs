using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// "Waiting for you" (feature 0044, AC-3): brings the card that waits, the thread's last row, into view, and tells once it is painted there: whole, or, higher than the
/// thread's place can be, from its top. A drawer that gives the thread its place back lays it out over several frames, and a scroll asked for before the last of them
/// falls short: it is asked for again until the card is seen, for half a second at most, and no longer than the user leaves the view alone. UI thread only.
/// </summary>
public sealed class WaitingCardReveal
{
    /// <summary>The most frames it is looked for in.</summary>
    public const int MostFrames = 30;

    /// <summary>The thread's place that has been as high for so many frames, while the card needs more, has no more to give.</summary>
    private const int SettledFrames = 3;

    private readonly VirtualList _list;
    private int _turn;
    private double _height;
    private int _settled;

    /// <param name="list">The thread's rows.</param>
    public WaitingCardReveal(VirtualList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        _list = list;
        list.UserScrolled += Cancel;
    }

    /// <param name="frames">Tells when a frame was painted.</param>
    /// <param name="needs">Told how high the list has to be for the card, when it is lower.</param>
    /// <param name="shown">Told the card, once, when it has been painted in view.</param>
    public void Bring(IPressTiming frames, Action<double> needs, Action<Border> shown)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(shown);
        (_height, _settled) = (0, 0);
        _list.IsBringing = true;
        Look(++_turn, 1, frames, needs, shown);
    }

    /// <summary>The card went, another thread is shown, or the user scrolls: nothing more is asked for or told.</summary>
    public void Cancel()
    {
        _turn++;
        _list.IsBringing = false;
    }

    private void Look(int turn, int frame, IPressTiming frames, Action<double> needs, Action<Border> shown) => frames.AfterPaint(() =>
    {
        if (turn != _turn)
        {
            return;
        }

        bool isTooHigh = IsTooHigh(needs);
        if (isTooHigh ? _list.ShowsLastRowsTop : _list.ShowsLastRowWhole)
        {
            _list.IsBringing = false;
            if (_list.LastRow is { } last && CardIn(last.View) is { } card)
            {
                shown(card);
            }

            return;
        }

        if (frame < MostFrames)
        {
            if (isTooHigh)
            {
                _list.ShowLastRowsTop();
            }
            else
            {
                _list.ShowEnd();
            }

            Look(turn, frame + 1, frames, needs, shown);
        }
        else
        {
            _list.IsBringing = false;
        }
    });

    // Asks for the height the card needs, and says whether it is not to be had.
    private bool IsTooHigh(Action<double> needs)
    {
        if (_list.LastRow is not { } last || _list.Height <= 0 || last.Height + _list.BottomInset <= _list.Height)
        {
            _settled = 0;
            return false;
        }

        needs(last.Height + _list.BottomInset);
        _settled = _list.Height == _height ? _settled + 1 : 1;
        _height = _list.Height;
        return _settled >= SettledFrames;
    }

    private static Border? CardIn(View row) =>
        ((IVisualTreeElement)row).GetVisualTreeDescendants().OfType<Border>().FirstOrDefault(KeyboardStop.GetIsRead);
}
