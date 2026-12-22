using Saffron.Contracts.Threads;

namespace Saffron.Core.Threads;

/// <summary>
/// Which threads are working, and which wait for their turn (feature 0037; ADR 0077 points 1, 2 and 5). A thread takes a slot
/// or a place in the queue in one step, before it is written, so two starts can never both take the last slot. After that a slot
/// follows the thread's state: <see cref="ThreadEntry.State"/>'s setter tells <see cref="Follow"/>, whoever set it. Only that
/// setter, <see cref="Claim"/> and <see cref="Remove"/> change who works and who is queued (an architecture test holds it).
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

    /// <summary>
    /// Threads in the queue that nobody waits behind: a check they need, and others do not, cannot be made now (point 7). Each keeps its
    /// place for when it can.
    /// </summary>
    private readonly HashSet<ThreadEntry> _aside = [];

    /// <summary>
    /// The threads that were queued when Saffron last closed, until the user resumes them (point 8): nobody waits behind one, and it takes
    /// no slot by itself. A thread stays here though it leaves the queue, so one that is put back in its place, after a begin or a deletion
    /// the store refused, is paused still.
    /// </summary>
    private readonly HashSet<ThreadEntry> _paused = [];

    /// <summary>What a start would be told may have changed.</summary>
    public event Action? Changed;

    /// <summary>
    /// A thread queued may now be able to start: a slot was freed, the queue was resumed, or a deletion that was refused gave a thread its place back. Not
    /// raised when a thread's state is put back to queued, which is a begin or a failure the store refused: it waits for the next
    /// one (point 7), or the loop would try it again for as long as the store refuses.
    /// </summary>
    public event Action? Freed;

    /// <summary>Whether a thread started now would wait: no slot is free, or an older one already waits for it.</summary>
    public bool WouldQueue
    {
        get
        {
            lock (_gate)
            {
                return First() is not null || _working.Count >= cap();
            }
        }
    }

    /// <summary>
    /// A slot (true) or a place in the queue (false), decided in one step. A slot is given only when one is free and no older thread
    /// waits that could take it; a thread at the head of the queue, or one passed over, takes its slot the same way. A thread that has
    /// a slot keeps it.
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

            taken = _working.Count < cap() && !_paused.Contains(thread) && (First() is not ThreadEntry first || ReferenceEquals(first, thread) || _aside.Contains(thread));
            if (taken)
            {
                Leave(thread);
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
    /// <param name="again">A refused deletion gives the place back: those that waited behind it may have been looked at without it.</param>
    public void Follow(ThreadEntry thread, ThreadState state, bool again = false)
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
            changed |= !queued && Leave(thread);
            placed = queued && _queue.Add(thread);
            changed |= placed;
        }

        Raise(changed, freed: placed ? again : left);
    }

    /// <summary>The thread is gone, or was never written: its slot, or its place, is given back.</summary>
    public void Remove(ThreadEntry thread)
    {
        bool changed;
        lock (_gate)
        {
            changed = _working.Remove(thread) | Leave(thread);
        }

        Raise(changed, freed: changed);
    }

    /// <summary>The oldest thread queued that was not passed over, while a slot is free for it; null otherwise. It takes the slot with <see cref="Claim"/>.</summary>
    public ThreadEntry? Next()
    {
        lock (_gate)
        {
            return _working.Count < cap() ? First() : null;
        }
    }

    /// <summary>The oldest thread that was passed over, while a slot is free for it; null otherwise.</summary>
    public ThreadEntry? NextPassedOver()
    {
        lock (_gate)
        {
            return _working.Count < cap() ? _queue.FirstOrDefault(_aside.Contains) : null;
        }
    }

    /// <summary>The thread keeps its place, and those behind it need not wait for it, until <see cref="LookAgain"/>.</summary>
    public void PassOver(ThreadEntry thread)
    {
        bool changed;
        lock (_gate)
        {
            changed = _queue.Contains(thread) && _aside.Add(thread);
        }

        Raise(changed, freed: false);
    }

    /// <summary>Whether any thread in the queue is passed over.</summary>
    public bool HasPassedOver
    {
        get
        {
            lock (_gate)
            {
                return _aside.Count > 0;
            }
        }
    }

    public bool IsPassedOver(ThreadEntry thread)
    {
        lock (_gate)
        {
            return _aside.Contains(thread);
        }
    }

    /// <summary>The threads passed over wait in their places like any other again.</summary>
    public void LookAgain()
    {
        bool changed;
        lock (_gate)
        {
            changed = _aside.Count > 0;
            _aside.Clear();
        }

        Raise(changed, freed: false);
    }

    /// <summary>Pauses every thread now in the queue, once, as the app opens and before the queue's first pass; returns how many.</summary>
    public int PauseQueued()
    {
        lock (_gate)
        {
            _paused.UnionWith(_queue);
            return _paused.Count;
        }
    }

    /// <summary>The paused threads wait in their places like any other. False when none was paused.</summary>
    public bool Resume()
    {
        bool resumed;
        lock (_gate)
        {
            resumed = _queue.Overlaps(_paused);
            _paused.Clear();
        }

        Raise(resumed, freed: resumed);
        return resumed;
    }

    /// <summary>Whether the thread is queued and waits for <see cref="Resume"/>.</summary>
    public bool IsPaused(ThreadEntry thread)
    {
        lock (_gate)
        {
            return _paused.Contains(thread) && _queue.Contains(thread);
        }
    }

    /// <summary>Under the lock.</summary>
    private ThreadEntry? First() =>
        _aside.Count == 0 && _paused.Count == 0 ? _queue.Min : _queue.FirstOrDefault(thread => !_aside.Contains(thread) && !_paused.Contains(thread));

    /// <summary>Under the lock.</summary>
    private bool Leave(ThreadEntry thread)
    {
        _aside.Remove(thread);
        return _queue.Remove(thread);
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
