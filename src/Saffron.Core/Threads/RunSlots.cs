using Saffron.Contracts.Threads;

namespace Saffron.Core.Threads;

/// <summary>
/// Which threads are working, and which wait for their turn (feature 0037; ADR 0077 points 1, 2 and 5). A thread takes a slot
/// or a place in the queue in one step, before it is written, so two starts can never both take the last slot. After that a slot
/// follows the thread's state: <see cref="ThreadEntry.State"/>'s setter tells <see cref="Follow"/>, whoever set it. Only that
/// setter, <see cref="Claim"/> and <see cref="Remove"/> change what is here (an architecture test holds it).
/// <para>
/// The lock is a leaf: nothing else is locked while it is held, and both events are raised after it is let go. They are raised on
/// the caller's flow, often under a thread's lock, so a handler only sends a signal on.
/// </para>
/// </summary>
/// <param name="cap">How many threads may work before a new one queues; read under the lock, so it must take none.</param>
internal sealed class RunSlots(Func<int> cap)
{
    private readonly Lock _gate = new();
    private readonly HashSet<ThreadEntry> _working = [];

    /// <summary>Oldest first: by when the thread was made, then by its id.</summary>
    private readonly SortedSet<ThreadEntry> _queue = new(Comparer<ThreadEntry>.Create(static (one, other) =>
        one.CreatedAt != other.CreatedAt ? one.CreatedAt.CompareTo(other.CreatedAt) : string.CompareOrdinal(one.Id, other.Id)));

    /// <summary>What a start would be told may have changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// A thread queued may now be able to start: a slot was freed, or the queue is not what it was. Not raised when a thread goes
    /// from working back to its place, which is a begin the store refused: that thread waits for the next one (point 7).
    /// </summary>
    public event Action? Freed;

    /// <summary>Whether a thread started now would wait: no slot is free, or an older one already waits for it.</summary>
    public bool WouldQueue
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count > 0 || _working.Count >= cap();
            }
        }
    }

    /// <summary>
    /// A slot (true) or a place in the queue (false), decided in one step. A slot is given only when one is free and no older thread
    /// waits; a thread at the head of the queue takes its slot the same way. A thread that has a slot keeps it.
    /// </summary>
    public bool Claim(ThreadEntry thread)
    {
        bool taken;
        bool changed;
        lock (_gate)
        {
            if (_working.Contains(thread))
            {
                return true;
            }

            taken = _working.Count < cap() && (_queue.Count == 0 || ReferenceEquals(_queue.Min, thread));
            if (taken)
            {
                _queue.Remove(thread);
                changed = _working.Add(thread);
            }
            else
            {
                changed = _queue.Add(thread);
            }
        }

        if (changed)
        {
            Changed?.Invoke();
        }

        return taken;
    }

    /// <summary>
    /// The thread's state is now <paramref name="state"/>: it has a slot while it works, a place while it is queued, and neither
    /// otherwise. Called by <see cref="ThreadEntry.State"/>'s setter and nothing else. Over the cap is allowed (point 3). A thread
    /// being deleted takes no place again.
    /// </summary>
    public void Follow(ThreadEntry thread, ThreadState state)
    {
        bool working = state == ThreadState.Working;
        bool queued = state == ThreadState.Queued && !thread.Deleted;
        bool left;
        bool placed;
        bool changed;
        lock (_gate)
        {
            left = !working && _working.Remove(thread);
            changed = left | (working && _working.Add(thread));
            changed |= !queued && _queue.Remove(thread);
            placed = queued && _queue.Add(thread);
            changed |= placed;
        }

        Raise(changed, freed: left != placed);
    }

    /// <summary>The thread is gone, or was never written: its slot, or its place, is given back.</summary>
    public void Remove(ThreadEntry thread)
    {
        bool changed;
        lock (_gate)
        {
            changed = _working.Remove(thread) | _queue.Remove(thread);
        }

        Raise(changed, freed: changed);
    }

    /// <summary>The oldest thread queued, while a slot is free for it; null otherwise. It takes the slot with <see cref="Claim"/>.</summary>
    public ThreadEntry? Next()
    {
        lock (_gate)
        {
            return _working.Count < cap() ? _queue.Min : null;
        }
    }

    private void Raise(bool changed, bool freed)
    {
        if (changed)
        {
            Changed?.Invoke();
        }

        if (freed)
        {
            Freed?.Invoke();
        }
    }
}
