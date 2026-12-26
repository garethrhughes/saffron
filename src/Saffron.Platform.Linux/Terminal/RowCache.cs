using System.Runtime.CompilerServices;
using Saffron.Contracts.Shells;

namespace Saffron.Platform.Linux.Terminal;

/// <summary>
/// Keeps what was made to draw each row, for as long as the row is on the screen (feature 0045, AC-7): a row that is the same object looks the same (<see cref="ShellRow"/>), so one that only moved,
/// as the screen scrolled, isn't made again.
/// </summary>
/// <param name="release">Lets go of what a row was drawn with.</param>
internal sealed class RowCache<TDrawn>(Action<TDrawn> release)
{
    private Dictionary<Key, TDrawn> _shown = [];
    private Dictionary<Key, TDrawn> _next = [];

    /// <summary>How many rows are kept.</summary>
    public int Count => _shown.Count;

    /// <summary>One row of the frame being drawn. <see cref="End"/> lets go of those that no longer are.</summary>
    public TDrawn Get(ShellRow row, (int From, int To)? selected, double height, Func<TDrawn> draw)
    {
        Key key = new(row, selected, height);
        if (_next.TryGetValue(key, out TDrawn? drawn))
        {
            return drawn;
        }

        drawn = _shown.Remove(key, out TDrawn? kept) ? kept : draw();
        _next.Add(key, drawn);
        return drawn;
    }

    public void End()
    {
        foreach (TDrawn gone in _shown.Values)
        {
            release(gone);
        }

        _shown.Clear();
        (_shown, _next) = (_next, _shown);
    }

    /// <summary>Lets go of every row: the colours changed, or the view is gone.</summary>
    public void Clear()
    {
        foreach (TDrawn drawn in _shown.Values.Concat(_next.Values))
        {
            release(drawn);
        }

        _shown.Clear();
        _next.Clear();
    }

    private readonly record struct Key(ShellRow Row, (int From, int To)? Selected, double Height)
    {
        public bool Equals(Key other) => ReferenceEquals(Row, other.Row) && Selected == other.Selected && Height.Equals(other.Height);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Row), Selected, Height);
    }
}
