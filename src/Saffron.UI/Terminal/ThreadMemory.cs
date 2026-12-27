using System.Collections.ObjectModel;
using Saffron.Contracts.Threads;
using Saffron.UI.Threads;

namespace Saffron.UI.Terminal;

/// <summary>A command whose tab stays until the user closes it.</summary>
/// <param name="Selection">The lines selected in it.</param>
/// <param name="SelectedText">What those lines said when the thread was left: they are selected again only over the same text.</param>
public sealed record KeptTab(CommandRun Run, LineSelection? Selection = null, string? SelectedText = null)
{
    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(KeptTab);
}

/// <summary>
/// What a window keeps of a thread while Saffron runs, so that going to another thread and back loses nothing (feature 0044, AC-3, AC-5, AC-15): the
/// drawer, the tabs the user kept, and what is attached to the unsent message. Never on disk, never logged. UI thread only.
/// </summary>
public sealed class ThreadMemory
{
    public bool IsTerminalOpen { get; set; }

    public bool IsTerminalMaximised { get; set; }

    /// <summary>The commands whose tabs stay until the user closes them, with the lines selected in each.</summary>
    public Dictionary<long, KeptTab> Kept { get; } = [];

    /// <summary>The commands whose tabs the user closed.</summary>
    public HashSet<long> Closed { get; } = [];

    /// <summary>The tab the user chose to look at; a new command doesn't take the view from it.</summary>
    public long? Chosen { get; set; }

    /// <summary>The commands that can be put on the prompt of the user's shell again (feature 0045, AC-15), as their rows said.</summary>
    public HashSet<long> RunnableAgain { get; } = [];

    /// <summary>The rounds card whose "Take over in the terminal" was pressed last: the next card says nothing of it (DQ-411).</summary>
    public long? TakenOverAt { get; set; }

    /// <summary>Where the thread's shells are in the drawer.</summary>
    public ShellPlaces Shells { get; } = new();

    /// <summary>The tab that was shown when the thread was left: it is shown again, chosen or not, where lines are selected in it or no newer command has a tab.</summary>
    public long? LeftShown { get; set; }

    // One for each kind of card: a request's goes with the next.
    private readonly Dictionary<Type, (long Request, string Content, CardSight Sight)> _sights = [];

    /// <summary>What the user has had in view of the card that asks <paramref name="request"/> with <paramref name="content"/> (infosec M-4): another request, or another text, begins anew.</summary>
    public CardSight SightOf<TCard>(long request, string content)
        where TCard : TranscriptRow
    {
        if (!_sights.TryGetValue(typeof(TCard), out (long Request, string Content, CardSight Sight) kept) || kept.Request != request || kept.Content != content)
        {
            _sights[typeof(TCard)] = kept = (request, content, new CardSight());
        }

        return kept.Sight;
    }

    /// <summary>
    /// What is attached to the unsent message. It says when it changes: a message can be taken after the user left its thread and came back, and the
    /// composer they came back to has the same list.
    /// </summary>
    public ObservableCollection<MessageAttachment> Attachments { get; } = [];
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

    /// <summary>The thread is gone.</summary>
    public void Forget(ThreadId thread) => _threads.Remove(thread);
}
