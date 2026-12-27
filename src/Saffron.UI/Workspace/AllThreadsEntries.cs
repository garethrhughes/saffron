using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Providers;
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

    /// <summary>The line was put in its place, or moved: a button of it that acts takes no pointer press for a moment.</summary>
    internal abstract void Placed();
}

/// <summary>A group's heading (WsAll's h2): one per group for the life of the screen.</summary>
public sealed partial class AllThreadsHeading : AllThreadsEntry
{
    private readonly Func<Task> _resume;
    private readonly CardPointerGuard _guard;

    /// <param name="resume">What Resume does, on the queue's heading.</param>
    /// <param name="time">The clock the pointer guard reads.</param>
    /// <param name="presses">When the press now handled was made, and when the card was painted, for the same guard.</param>
    public AllThreadsHeading(AllThreadsGroup group, Func<Task> resume, TimeProvider time, IPressTiming presses)
    {
        Group = group;
        Name = AllThreadsSentences.GroupName(group);
        Text = Name.ToUpperInvariant();
        _resume = resume;
        _guard = new CardPointerGuard(time, presses);
    }

    public AllThreadsGroup Group { get; }

    /// <summary>The group's name; the heading's accessible name.</summary>
    public string Name { get; }

    /// <summary>Upper case, as the frame draws it.</summary>
    public string Text { get; }

    /// <summary>The first heading drawn has no gap above it.</summary>
    public bool IsFirst { get; set; }

    /// <summary>
    /// Some of the group's threads were queued when Saffron last closed and wait for the user (feature 0037, AC-18): the heading has
    /// Resume on its line, which makes it no higher (DQ-269).
    /// </summary>
    [ObservableProperty]
    public partial bool IsPaused { get; internal set; }

    public override double Height => (IsFirst ? 0 : Metrics.AllThreads.GroupGap) + Metrics.AllThreads.HeadingHeight;

    internal override void Placed()
    {
        _guard.Arm(0);
        _guard.Restart();
    }

    /// <summary>Asked before a pointer press on Resume, as for a row's Retry and Start now.</summary>
    internal bool AcceptsPointerPress() => _guard.AcceptsPointerPress();

    [RelayCommand]
    private Task ResumeAsync() => _resume();
}

/// <summary>
/// One thread's row (WsAll): its mark, title, project, sentence and one button. The same object stays with the thread while the
/// screen is open, so a change redraws its row in place and keeps the row's keyboard focus.
/// </summary>
public sealed partial class AllThreadsThread : AllThreadsEntry
{
    private readonly Func<AllThreadsThread, Task> _act;
    private readonly Func<AllThreadsThread, Task> _open;
    private readonly CardPointerGuard _guard;
    private AllThreadsRefusal? _refusal;

    /// <param name="act">What the button does.</param>
    /// <param name="open">What a press anywhere else on the row does.</param>
    /// <param name="time">The clock the pointer guard reads.</param>
    /// <param name="presses">When the press now handled was made, and when the card was painted, for the same guard.</param>
    public AllThreadsThread(ThreadId id, Func<AllThreadsThread, Task> act, Func<AllThreadsThread, Task> open, TimeProvider time, IPressTiming presses)
    {
        _guard = new CardPointerGuard(time, presses);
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

    /// <summary>
    /// The row was put in its place, or its button became another: Retry and Start now take no pointer press for a moment, so the
    /// second click of a double click does not act on the thread that moved under the pointer (feature 0027's guard).
    /// </summary>
    internal override void Placed()
    {
        _guard.Arm(0);
        _guard.Restart();
    }

    /// <summary>Asked before a pointer press on the row's button. Review and Open only open a thread, so they take every press.</summary>
    internal bool AcceptsPointerPress() => Action is not (AllThreadsAction.Retry or AllThreadsAction.StartNow) || _guard.AcceptsPointerPress();

    /// <summary>Draws <paramref name="row"/>. A refusal shown in the sentence's place goes once the thread itself has changed.</summary>
    internal void Show(AllThreadsRow row, string project, ProviderWords words)
    {
        if (!Equals(Row, row))
        {
            _refusal = null;
        }

        Row = row;
        Title = row.Title;
        Project = project;
        AllThreadsAction action = AllThreadsGroups.ActionOf(row);
        if (action != Action)
        {
            Action = action;
            Placed();
        }

        ActionText = AllThreadsSentences.ActionName(Action);
        ActionLabel = $"{ActionText} {row.Title}";
        (Mark, MarkName) = row.State switch
        {
            ThreadState.NeedsYou => (StatusMarkKind.NeedsYou, "Needs you"),
            ThreadState.Working => (StatusMarkKind.Working, "Working"),
            ThreadState.Queued => (StatusMarkKind.Queued, "Queued"),
            ThreadState.Done => (StatusMarkKind.Done, "Done"),
            ThreadState.Stopped when row.StoppedByUser => (StatusMarkKind.StoppedByUser, "Stopped"),
            _ => (StatusMarkKind.Stopped, "Stopped"),
        };
        Sentence = _refusal?.Sentence ?? AllThreadsSentences.For(row, words);
        AccessibleName = $"{Title}, {MarkName}: {Sentence}, {Project}";
    }

    /// <summary>The screen is shown again: what was refused before may no longer be. Drawn by the next <see cref="Show"/>.</summary>
    internal void ForgetRefusal() => _refusal = null;

    /// <summary>The provider's card as it now is: a refusal goes once the card shows its cause gone. Drawn by the next <see cref="Show"/>.</summary>
    internal void ProviderIs(ProviderCard? card)
    {
        if (_refusal?.IsGoneIn(card) == true)
        {
            _refusal = null;
        }
    }

    /// <summary>
    /// Retry or Start now was refused for <paramref name="block"/>: the reason takes the sentence's place until the thread changes,
    /// <paramref name="card"/>'s provider shows the cause gone, or <see cref="ForgetRefusal"/>.
    /// </summary>
    internal void Refuse(string sentence, SendBlock block, ProviderCard? card)
    {
        _refusal = new AllThreadsRefusal(sentence, block);
        ProviderIs(card);
        Sentence = sentence;
        AccessibleName = $"{Title}, {MarkName}: {Sentence}, {Project}";
    }

    [RelayCommand]
    private Task ActAsync() => _act(this);

    [RelayCommand]
    private Task OpenAsync() => _open(this);
}
