namespace Saffron.UI.Threads;

/// <summary>Which part of what a card asks about is in view.</summary>
/// <param name="Width">How wide what is asked about is laid out: at another width other lines are where these were.</param>
/// <param name="Height">How high it is.</param>
/// <param name="Top">Where the view begins, from the top of what is asked about; less than 0 when it begins above.</param>
/// <param name="Bottom">Where the view ends; it can lie past the end.</param>
internal readonly record struct Sighting(double Width, double Height, double Top, double Bottom)
{
    /// <summary>What was in view both times; nothing when it was laid out in another way.</summary>
    public Sighting And(Sighting next) =>
        next.Width == Width && next.Height == Height ? next with { Top = Math.Max(Top, next.Top), Bottom = Math.Min(Bottom, next.Bottom) } : next with { Top = 0, Bottom = 0 };
}

/// <summary>
/// What the user has had in view of one request's card (feature 0044, infosec M-4): the agent, a server or a repository wrote what it asks about, and can make it higher than
/// the thread's place, so that a part is never on screen while the buttons that allow are. The parts may be seen at different times; what is whole stays so. A part is kept
/// while the text is laid out the same, as at another width it isn't known which lines were seen. A box that scrolls by itself is followed by its own content too (feature
/// 0047, review 0003, answer 3): its place on the card can be in view while most of what is in it never was. Kept with the thread (<see cref="Terminal.ThreadMemory"/>), for
/// the request and its text, so that it outlives the row and the view. UI thread only.
/// </summary>
public sealed class CardSight
{
    // Within this much two parts meet: places are fractions and the backend's are whole pixels.
    private const double Tolerance = 1;

    /// <summary>A line at the view's edge counts as seen only where it is whole in view, so this much of an edge isn't counted: more than any line of a card is high, in a larger text too.</summary>
    private const double MostEdge = 32;

    private readonly Track _card = new();
    private readonly List<Track> _boxes = [];

    /// <summary>Everything has been in view.</summary>
    public bool IsWhole { get; private set; }

    /// <summary>The view stood still and a part had not been seen: the card says so, until all of it has been.</summary>
    public bool IsHeld { get; private set; }

    /// <summary><see cref="IsHeld"/> changed.</summary>
    public event Action? Changed;

    /// <summary>Where the card's buttons last were in the view, and how much of each was seen; null before the card was shown. It outlives the row, as the card doesn't move when that is made again.</summary>
    internal (double X, double Y, double Seen)[]? Places { get; set; }

    /// <summary>What is above the card changed its height and the list is still to follow: for a frame or two the buttons may be somewhere else, and no press counts.</summary>
    internal bool IsSettling { get; set; }

    /// <summary>The user holds a selection in the thread, and may move the card with it, or has the menu of its text open (feature 0048, AC-6 and AC-6b): no press counts, a key's neither.</summary>
    internal bool IsSelecting { get; set; }

    /// <summary>The buttons may be somewhere else than where the user last saw them.</summary>
    internal bool MayMove => IsSettling || IsSelecting;

    /// <summary>The first part not seen yet, from the top of what is asked about; its end when all of it was, whatever is still unseen in its boxes.</summary>
    internal double FirstUnseen => _card.FirstUnseen;

    /// <summary>The card itself was seen, whatever is still unseen in its boxes.</summary>
    internal bool IsCardSeen => _card.IsWhole;

    /// <summary>What isn't counted at the bottom edge of a view so high: a line cut there. Of a very low view a line or two is all there is.</summary>
    internal static double Edge(double viewHeight) => Math.Min(MostEdge, viewHeight / 3);

    /// <summary>The first part of a box's content not seen yet, from the content's top; null when all of it was.</summary>
    internal double? FirstUnseenIn(int box) => box >= _boxes.Count ? 0 : _boxes[box] is { IsWhole: false } track ? track.FirstUnseen : null;

    /// <summary>This has been on screen for a while (<see cref="CardWatch.LongEnough"/>).</summary>
    /// <param name="boxes">For each box that scrolls by itself, what of its content was; always the same ones for one card.</param>
    internal void Add(Sighting seen, params ReadOnlySpan<Sighting> boxes)
    {
        if (IsWhole)
        {
            return;
        }

        _card.Add(seen);
        for (int box = 0; box < boxes.Length; box++)
        {
            if (box == _boxes.Count)
            {
                _boxes.Add(new Track());
            }

            _boxes[box].Add(boxes[box]);
        }

        if (_card.IsWhole && _boxes.TrueForAll(box => box.IsWhole))
        {
            IsWhole = true;
            Hold(false);
        }
    }

    /// <summary>The view stands still, with a part never seen.</summary>
    internal void Hold() => Hold(!IsWhole);

    private void Hold(bool held)
    {
        if (IsHeld != held)
        {
            IsHeld = held;
            Changed?.Invoke();
        }
    }

    /// <summary>What was seen of one text that is laid out in one piece.</summary>
    private sealed class Track
    {
        private readonly List<(double Top, double Bottom)> _parts = [];
        private double _width;
        private double _height;

        public bool IsWhole { get; private set; }

        public double FirstUnseen => _parts.Count == 0 || _parts[0].Top > Tolerance ? 0 : _parts[0].Bottom;

        public void Add(Sighting seen)
        {
            if (seen.Width != _width || seen.Height != _height)
            {
                _parts.Clear();
                IsWhole = false;
                (_width, _height) = (seen.Width, seen.Height);
            }

            // Two views that overlap by the edge left out of the upper one: a line cut at the top of the lower is whole in the upper.
            double top = seen.Top <= Tolerance ? 0 : seen.Top;
            double bottom = seen.Bottom >= _height - Tolerance ? _height : seen.Bottom - Edge(seen.Bottom - seen.Top);
            if (bottom <= top)
            {
                return;
            }

            _parts.Add((top, bottom));
            _parts.Sort();
            for (int index = _parts.Count - 1; index > 0; index--)
            {
                if (_parts[index].Top <= _parts[index - 1].Bottom + Tolerance)
                {
                    _parts[index - 1] = (_parts[index - 1].Top, Math.Max(_parts[index - 1].Bottom, _parts[index].Bottom));
                    _parts.RemoveAt(index);
                }
            }

            IsWhole = FirstUnseen >= _height - Tolerance;
        }
    }
}
