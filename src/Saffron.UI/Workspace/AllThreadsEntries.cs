using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;

namespace Saffron.UI.Workspace;

/// <summary>One line of All threads' list: a group's heading, or a thread.</summary>
public abstract class AllThreadsEntry : ObservableObject
{
    /// <summary>The line's height, known without a measure (<see cref="VirtualList.RowHeight"/>).</summary>
    public abstract double Height { get; }
}

/// <summary>A group's heading (WsAll's h2): one per group for the life of the screen.</summary>
public sealed class AllThreadsHeading(AllThreadsGroup group) : AllThreadsEntry
{
    public AllThreadsGroup Group { get; } = group;

    /// <summary>The group's name; the heading's accessible name.</summary>
    public string Name { get; } = AllThreadsSentences.GroupName(group);

    /// <summary>Upper case, as the frame draws it.</summary>
    public string Text { get; } = AllThreadsSentences.GroupName(group).ToUpperInvariant();

    /// <summary>The first heading drawn has no gap above it.</summary>
    public bool IsFirst { get; set; }

    public override double Height => (IsFirst ? 0 : Metrics.AllThreads.GroupGap) + Metrics.AllThreads.HeadingHeight;
}

/// <summary>
/// One thread's row (WsAll): its mark, title, project, sentence and one button. The same object stays with the thread while the
/// screen is open, so a change redraws its row in place and keeps the row's keyboard focus.
/// </summary>
public sealed partial class AllThreadsThread : AllThreadsEntry
{
    private readonly Func<AllThreadsThread, Task> _act;
    private readonly Func<AllThreadsThread, Task> _open;
    private string _said = string.Empty;

    /// <param name="act">What the button does.</param>
    /// <param name="open">What a press anywhere else on the row does.</param>
    public AllThreadsThread(ThreadId id, Func<AllThreadsThread, Task> act, Func<AllThreadsThread, Task> open)
    {
        Id = id;
        _act = act;
        _open = open;
    }

    public ThreadId Id { get; }

    public override double Height => Metrics.AllThreads.RowHeight;

    public AllThreadsAction Action { get; private set; }

    /// <summary>The row as the engine last sent it.</summary>
    public AllThreadsRow? Row { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Project { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Sentence { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial StatusMarkKind Mark { get; private set; }

    /// <summary>The mark's name as the frame gives it; a failed thread's cross is "Stopped" there.</summary>
    [ObservableProperty]
    public partial string MarkName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ActionText { get; private set; } = string.Empty;

    /// <summary>"Review Model calls behind a Provider": the button's accessible name says which thread it is for.</summary>
    [ObservableProperty]
    public partial string ActionLabel { get; private set; } = string.Empty;

    /// <summary>The row's accessible name: its title first, then its state, sentence and project.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = string.Empty;

    /// <summary>Draws <paramref name="row"/>. A refusal shown in the sentence's place goes once the thread itself has changed.</summary>
    internal void Show(AllThreadsRow row, string project, ProviderWords words)
    {
        bool changed = !Equals(Row, row);
        Row = row;
        Title = row.Title;
        Project = project;
        Action = AllThreadsGroups.ActionOf(row);
        ActionText = AllThreadsSentences.ActionName(Action);
        ActionLabel = $"{ActionText} {row.Title}";
        (Mark, MarkName) = row.State switch
        {
            ThreadState.NeedsYou => (StatusMarkKind.NeedsYou, "Needs you"),
            ThreadState.Working => (StatusMarkKind.Working, "Working"),
            ThreadState.Queued => (StatusMarkKind.Queued, "Queued"),
            ThreadState.Done => (StatusMarkKind.Done, "Done"),
            _ => (StatusMarkKind.Stopped, "Stopped"),
        };
        string sentence = AllThreadsSentences.For(row, words);
        if (changed || sentence != _said)
        {
            _said = sentence;
            Sentence = sentence;
        }

        AccessibleName = $"{Title}, {MarkName}: {Sentence}, {Project}";
    }

    /// <summary>Retry or Start now was refused: the reason takes the sentence's place until the thread changes.</summary>
    internal void Refuse(string sentence)
    {
        Sentence = sentence;
        AccessibleName = $"{Title}, {MarkName}: {Sentence}, {Project}";
    }

    [RelayCommand]
    private Task ActAsync() => _act(this);

    [RelayCommand]
    private Task OpenAsync() => _open(this);
}
