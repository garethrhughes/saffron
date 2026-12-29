namespace Saffron.Contracts.Threads;

/// <summary>
/// That the user is at Saffron's window (feature 0049, AC-6 and AC-7), for the one reminder of a thread that waits for them. It is held as
/// a moment in memory, never stored and never logged. Both return at once and never throw, so they can be called on the UI thread.
/// </summary>
public interface IUserPresence
{
    /// <summary>A key or a pointer button was pressed in the window. Which one, where, and what it wrote are never told.</summary>
    void Acted();

    /// <summary>The press came while <paramref name="thread"/> was on screen: a reminder of it that is up has done its work.</summary>
    void Saw(ThreadId thread);
}
