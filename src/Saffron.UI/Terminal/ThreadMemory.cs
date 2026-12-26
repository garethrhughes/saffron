using Saffron.Contracts.Threads;

namespace Saffron.UI.Terminal;

/// <summary>
/// What a window keeps of a thread while Saffron runs, so that going to another thread and back loses nothing (feature 0044, AC-3, AC-5, AC-15): the
/// drawer, the tabs the user kept, and what is attached to the unsent message. Never on disk, never logged. UI thread only.
/// </summary>
public sealed class ThreadMemory
{
    public bool IsTerminalOpen { get; set; }

    public bool IsTerminalMaximised { get; set; }

    /// <summary>The commands whose tabs stay until the user closes them, with the lines selected in each.</summary>
    public Dictionary<long, (CommandRun Run, LineSelection? Selection)> Kept { get; } = [];

    /// <summary>The commands whose tabs the user closed.</summary>
    public HashSet<long> Closed { get; } = [];

    /// <summary>The tab the user chose to look at; a new command doesn't take the view from it.</summary>
    public long? Chosen { get; set; }

    public List<MessageAttachment> Attachments { get; } = [];
}

/// <summary>Every thread's <see cref="ThreadMemory"/>, one per window.</summary>
public sealed class ThreadMemories
{
    private readonly Dictionary<ThreadId, ThreadMemory> _threads = [];

    public ThreadMemory Of(ThreadId thread)
    {
        if (!_threads.TryGetValue(thread, out ThreadMemory? memory))
        {
            _threads.Add(thread, memory = new ThreadMemory());
        }

        return memory;
    }

    /// <summary>The thread was deleted.</summary>
    public void Forget(ThreadId thread) => _threads.Remove(thread);
}
