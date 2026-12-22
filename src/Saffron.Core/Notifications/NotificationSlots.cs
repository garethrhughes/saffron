using Saffron.Contracts.Threads;

namespace Saffron.Core.Notifications;

/// <summary>
/// Which notification each thread has up (feature 0037, AC-14). A thread has one place on the desktop, and its notifications are
/// asked for and withdrawn from several threads at once, so one can arrive late. Their ids order them: one that comes after a
/// later one, or after its own withdrawal, is not shown. Not safe for use from several threads: the notifier locks around it.
/// </summary>
public sealed class NotificationSlots
{
    /// <summary>
    /// Stands for whatever an earlier run of the app left up for a thread, which this run knows nothing of. It comes before
    /// every other id.
    /// </summary>
    public const string EarlierRun = "0000000000000000000";

    private readonly Dictionary<string, Slot> _threads = new(StringComparer.Ordinal);

    /// <param name="Newest">The latest id asked for or withdrawn.</param>
    /// <param name="Up">The kind of the notification that is up under <paramref name="UpId"/>; null when none is.</param>
    private readonly record struct Slot(string Newest, string UpId, NotificationKind? Up);

    /// <summary>The id of the engine's <paramref name="number"/>th notification: ids sort as text in the order they were given out.</summary>
    public static string IdOf(long number) => number.ToString("D19", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The thread's notification goes up, in place of an earlier one. False, changing nothing, when it comes too late.</summary>
    public bool TryPut(ThreadId thread, string id, NotificationKind kind)
    {
        if (IsLate(thread, id))
        {
            return false;
        }

        _threads[thread.Value] = new Slot(id, id, kind);
        return true;
    }

    /// <summary>The notification is not shown (the window has focus): one before it that comes late is not shown either.</summary>
    public void Skip(ThreadId thread, string id)
    {
        if (!IsLate(thread, id))
        {
            _threads[thread.Value] = _threads.GetValueOrDefault(thread.Value) with { Newest = id };
        }
    }

    /// <summary>This run has a notification of the thread's up.</summary>
    public bool IsUp(ThreadId thread) => _threads.GetValueOrDefault(thread.Value).Up is not null;

    /// <summary>
    /// Takes the thread's notification away when it is <paramref name="id"/> or an earlier one; a later one stays. Returns the
    /// kind that was up, or null when there was nothing of it to take.
    /// </summary>
    public NotificationKind? Take(ThreadId thread, string id)
    {
        Slot slot = _threads.GetValueOrDefault(thread.Value);
        bool takes = slot.Up is not null && string.CompareOrdinal(slot.UpId, id) <= 0;
        string newest = string.CompareOrdinal(slot.Newest, id) >= 0 ? slot.Newest : id;
        _threads[thread.Value] = takes ? new Slot(newest, string.Empty, Up: null) : slot with { Newest = newest };
        return takes ? slot.Up : null;
    }

    /// <summary>Every thread with a notification up, with its kind; none is up afterwards.</summary>
    public IReadOnlyList<(ThreadId Thread, NotificationKind Kind)> TakeAll()
    {
        List<(ThreadId Thread, NotificationKind Kind)> up = [.. _threads.Where(slot => slot.Value.Up is not null).Select(slot => (new ThreadId(slot.Key), slot.Value.Up!.Value))];
        foreach ((ThreadId thread, _) in up)
        {
            _threads[thread.Value] = _threads[thread.Value] with { UpId = string.Empty, Up = null };
        }

        return up;
    }

    private bool IsLate(ThreadId thread, string id) => _threads.TryGetValue(thread.Value, out Slot slot) && string.CompareOrdinal(slot.Newest, id) >= 0;
}
