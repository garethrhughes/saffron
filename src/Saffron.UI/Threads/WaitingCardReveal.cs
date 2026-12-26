using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// "Waiting for you" (feature 0044, AC-3): brings the card that waits, the thread's last row, into view, and tells once it is painted there whole. A drawer that gives
/// the thread its place back lays it out over several frames, and a scroll asked for before the last of them falls short: the end is asked for again until the card is
/// seen, for half a second at most. UI thread only.
/// </summary>
/// <param name="list">The thread's rows.</param>
public sealed class WaitingCardReveal(VirtualList list)
{
    /// <summary>The most frames it is looked for in: past them the card can't be shown whole, as when it is higher than the thread's place.</summary>
    public const int MostFrames = 30;

    private int _turn;

    /// <param name="frames">Tells when a frame was painted.</param>
    /// <param name="needs">Told how high the list has to be for the card, when it is lower.</param>
    /// <param name="shown">Told the card, once, when it has been painted whole in view. Never when it can't be.</param>
    public void Bring(IPressTiming frames, Action<double> needs, Action<Border> shown)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(needs);
        ArgumentNullException.ThrowIfNull(shown);
        Look(++_turn, 1, frames, needs, shown);
    }

    /// <summary>The card went, or another thread is shown: nothing more is asked for or told.</summary>
    public void Cancel() => _turn++;

    private void Look(int turn, int frame, IPressTiming frames, Action<double> needs, Action<Border> shown) => frames.AfterPaint(() =>
    {
        if (turn != _turn)
        {
            return;
        }

        if (list.ShowsLastRowWhole)
        {
            if (list.LastRow is { } last && CardIn(last.View) is { } card)
            {
                shown(card);
            }

            return;
        }

        if (list.LastRow is { } low && list.Height > 0 && low.Height + list.BottomInset > list.Height)
        {
            needs(low.Height + list.BottomInset);
        }

        if (frame < MostFrames)
        {
            list.ShowEnd();
            Look(turn, frame + 1, frames, needs, shown);
        }
    });

    private static Border? CardIn(View row) =>
        ((IVisualTreeElement)row).GetVisualTreeDescendants().OfType<Border>().FirstOrDefault(KeyboardStop.GetIsRead);
}
