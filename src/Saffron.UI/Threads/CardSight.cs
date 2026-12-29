namespace Saffron.UI.Threads;

/// <summary>
/// Where the user last saw one request's buttons (feature 0044, L-4), so that a press aimed at what was there before answers nothing. Kept with the thread
/// (<see cref="Terminal.ThreadMemory"/>), for the request and its text, so that it outlives the row and the view. How much of the text was on screen isn't kept: nothing
/// waits for that (feature 0049, AC-11; R-102). UI thread only.
/// </summary>
public sealed class CardSight
{
    /// <summary>What a view's edge may cut: more than any line of a card is high, in a larger text too.</summary>
    private const double MostEdge = 32;

    /// <summary>Where the card's buttons last were in the view, and how much of each was seen; null before the card was shown. It outlives the row, as the card doesn't move when that is made again.</summary>
    internal (double X, double Y, double Seen)[]? Places { get; set; }

    /// <summary>What is above the card changed its height and the list is still to follow: for a frame or two the buttons may be somewhere else, and no press counts.</summary>
    internal bool IsSettling { get; set; }

    /// <summary>The user holds a selection in the thread, and may move the card with it, or has the menu of its text open (feature 0048, AC-6 and AC-6b): no press counts, a key's neither.</summary>
    internal bool IsSelecting { get; set; }

    /// <summary>The buttons may be somewhere else than where the user last saw them.</summary>
    internal bool MayMove => IsSettling || IsSelecting;

    /// <summary>How much of a view so high a line cut at its edge can take: a page less by that leaves no line out. Of a very low view a line or two is all there is.</summary>
    internal static double Edge(double viewHeight) => Math.Min(MostEdge, viewHeight / 3);
}
