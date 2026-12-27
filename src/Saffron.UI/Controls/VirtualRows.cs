namespace Saffron.UI.Controls;

/// <summary>What a <see cref="VirtualList"/> draws: rows by index, and what changed.</summary>
public interface IVirtualListSource
{
    int Count { get; }

    object RowAt(int index);

    /// <summary>Everything changed: forget every row.</summary>
    event Action? WasReset;

    /// <summary>Rows were added at an index.</summary>
    event Action<int, int>? Inserted;

    /// <summary>Rows were removed from an index.</summary>
    event Action<int, int>? Removed;

    /// <summary>One row's content changed, so its height may have: it is the only row measured again.</summary>
    event Action<int>? Invalidated;

    /// <summary>
    /// Another row took the place of the one at an index (feature 0041, D-4: a block that closed as another kind). It is measured, and
    /// the view stays where it was in it.
    /// </summary>
    event Action<int>? Replaced;

    /// <summary>
    /// The last row waits for the user: the list shows it whole, at the bottom, and follows its end again, even if the user
    /// had scrolled away (feature 0027).
    /// </summary>
    event Action? EndRevealed;
}

/// <summary>The rows of a virtual list. Changed on the UI thread only.</summary>
public sealed class VirtualRows<T> : IVirtualListSource
    where T : class
{
    private readonly List<T> _rows = [];

    public event Action? WasReset;

    public event Action<int, int>? Inserted;

    public event Action<int, int>? Removed;

    public event Action<int>? Invalidated;

    public event Action<int>? Replaced;

    public event Action? EndRevealed;

    /// <summary>
    /// Told of the rows that came or changed, <c>(index, count)</c>, before the list is: a list measures a row as it is told of it, so a row whose height follows
    /// from the rows round it must have its place by then. Returns the rows whose height it changed; those that were there already are measured again.
    /// </summary>
    public Func<int, int, IReadOnlyList<int>>? Placing { get; set; }

    public int Count => _rows.Count;

    public T this[int index] => _rows[index];

    public IReadOnlyList<T> Rows => _rows;

    public object RowAt(int index) => _rows[index];

    public void Reset(IEnumerable<T> rows)
    {
        _rows.Clear();
        _rows.AddRange(rows);
        _ = Placing?.Invoke(0, _rows.Count);
        WasReset?.Invoke();
    }

    public void Add(T row) => InsertRange(_rows.Count, [row]);

    public void AddRange(IReadOnlyList<T> rows) => InsertRange(_rows.Count, rows);

    public void InsertRange(int index, IReadOnlyList<T> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        _rows.InsertRange(index, rows);
        IReadOnlyList<int>? changed = Placing?.Invoke(index, rows.Count);
        Inserted?.Invoke(index, rows.Count);
        MeasureAgain(changed, index, rows.Count);
    }

    public void RemoveRange(int index, int count)
    {
        if (count == 0)
        {
            return;
        }

        _rows.RemoveRange(index, count);
        IReadOnlyList<int>? changed = Placing?.Invoke(index, 0);
        Removed?.Invoke(index, count);
        MeasureAgain(changed, index, 0);
    }

    /// <summary>Puts <paramref name="row"/> in the place of the row at <paramref name="index"/>.</summary>
    public void Replace(int index, T row)
    {
        _rows[index] = row;
        IReadOnlyList<int>? changed = Placing?.Invoke(index, 1);
        Replaced?.Invoke(index);
        MeasureAgain(changed, index, 1);
    }

    /// <summary>Says that the row at <paramref name="index"/> must be measured again.</summary>
    public void Invalidate(int index)
    {
        IReadOnlyList<int>? changed = Placing?.Invoke(index, 1);
        Invalidated?.Invoke(index);
        MeasureAgain(changed, index, 1);
    }

    /// <summary>The rows of <paramref name="changed"/> but for the <paramref name="count"/> from <paramref name="told"/>, which the list has just been told of.</summary>
    private void MeasureAgain(IReadOnlyList<int>? changed, int told, int count)
    {
        foreach (int index in changed ?? [])
        {
            if (index < told || index >= told + count)
            {
                Invalidated?.Invoke(index);
            }
        }
    }

    /// <summary>Asks the list to show the last row whole and follow the end again: it waits for the user (feature 0027).</summary>
    public void RevealEnd() => EndRevealed?.Invoke();

    /// <summary>The index of the last row that matches, searched from the end: the tail is where changes land.</summary>
    public int LastIndexOf(Func<T, bool> match)
    {
        for (int index = _rows.Count - 1; index >= 0; index--)
        {
            if (match(_rows[index]))
            {
                return index;
            }
        }

        return -1;
    }
}
