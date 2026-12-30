using Saffron.UI.Controls;

namespace Saffron.UI.Selecting;

/// <summary>
/// The rows of several lists as those of one, in the order they are read (feature 0048): a panel's file list, its notes and its diff have one selection. A list that starts
/// again tells of its rows alone, so that what is selected in another stays. UI thread only.
/// </summary>
internal sealed class JoinedRows : IVirtualListSource, IDisposable
{
    private readonly IVirtualListSource[] _lists;
    private readonly int[] _counts;
    private readonly List<Action> _leave = [];

    public JoinedRows(params IVirtualListSource[] lists)
    {
        _lists = lists;
        _counts = [.. lists.Select(static list => list.Count)];
        for (int index = 0; index < lists.Length; index++)
        {
            Follow(index);
        }
    }

    public event Action<int, int>? Inserted;

    public event Action<int, int>? Removed;

    public event Action<int>? Replaced;

    // One of them starting again is no reset of all, and nothing here is measured or scrolled.
    event Action? IVirtualListSource.WasReset
    {
        add { }
        remove { }
    }

    event Action<int>? IVirtualListSource.Invalidated
    {
        add { }
        remove { }
    }

    event Action? IVirtualListSource.EndRevealed
    {
        add { }
        remove { }
    }

    public int Count => _lists.Sum(static list => list.Count);

    public object RowAt(int index)
    {
        foreach (IVirtualListSource list in _lists)
        {
            if (index < list.Count)
            {
                return list.RowAt(index);
            }

            index -= list.Count;
        }

        throw new ArgumentOutOfRangeException(nameof(index));
    }

    /// <summary>Which of the rows are one list's.</summary>
    public (int First, int Count) RangeOf(IVirtualListSource list) => (_lists.TakeWhile(before => !ReferenceEquals(before, list)).Sum(static before => before.Count), list.Count);

    public void Dispose()
    {
        foreach (Action leave in _leave)
        {
            leave();
        }

        _leave.Clear();
    }

    private void Follow(int which)
    {
        IVirtualListSource list = _lists[which];
        list.WasReset += OnReset;
        list.Inserted += OnInserted;
        list.Removed += OnRemoved;
        list.Replaced += OnReplaced;
        _leave.Add(() =>
        {
            list.WasReset -= OnReset;
            list.Inserted -= OnInserted;
            list.Removed -= OnRemoved;
            list.Replaced -= OnReplaced;
        });

        int First() => _lists.Take(which).Sum(static before => before.Count);

        void OnReset()
        {
            int had = _counts[which];
            _counts[which] = list.Count;
            if (had > 0)
            {
                Removed?.Invoke(First(), had);
            }

            if (list.Count > 0)
            {
                Inserted?.Invoke(First(), list.Count);
            }
        }

        void OnInserted(int index, int count)
        {
            _counts[which] = list.Count;
            Inserted?.Invoke(First() + index, count);
        }

        void OnRemoved(int index, int count)
        {
            _counts[which] = list.Count;
            Removed?.Invoke(First() + index, count);
        }

        void OnReplaced(int index) => Replaced?.Invoke(First() + index);
    }
}
