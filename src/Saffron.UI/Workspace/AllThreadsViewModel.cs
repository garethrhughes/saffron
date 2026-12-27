using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Workspace;

/// <summary>One of the header's filters.</summary>
public sealed partial class AllThreadsFilterItem(AllThreadsFilter filter, string text, IRelayCommand<AllThreadsFilterItem> select) : ObservableObject
{
    public AllThreadsFilter Filter { get; } = filter;

    public string Text { get; } = text;

    public string DesignId { get; } = "button:" + text;

    public IRelayCommand<AllThreadsFilterItem> SelectCommand { get; } = select;

    /// <summary>"Needs you, selected": the frame's aria-pressed.</summary>
    public string AccessibleName => IsSelected ? Text + ", selected" : Text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// All threads (WsAll; feature 0037, AC-12): every thread in its group, four filters, and the cap in the footer. It reads the
/// engine's rows only while it is shown. The sentences, the groups and their order are <see cref="AllThreadsSentences"/> and
/// <see cref="AllThreadsGroups"/>; this holds the rows and moves only those that moved, so the list keeps its place and focus.
/// </summary>
public sealed partial class AllThreadsViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceService _workspace;
    private readonly ThreadServices _services;
    private readonly Func<ThreadId, Task> _open;
    private readonly Dictionary<ThreadId, AllThreadsRow> _rows = [];
    private readonly Dictionary<ThreadId, AllThreadsThread> _threads = [];
    private readonly AllThreadsHeading[] _headings;
    private Subscription? _subscription;
    private IReadOnlyList<ThreadId> _needsYou = [];
    private IReadOnlyList<ProjectRow> _projects = [];
    private bool _hasRows;

    /// <param name="open">Opens a thread in the Workspace.</param>
    /// <param name="newThread">What the header's New thread does.</param>
    public AllThreadsViewModel(IWorkspaceService workspace, ThreadServices services, Func<ThreadId, Task> open, IRelayCommand newThread)
    {
        ArgumentNullException.ThrowIfNull(services);
        _workspace = workspace;
        _services = services;
        _open = open;
        _headings = [.. Enum.GetValues<AllThreadsGroup>().Select(group => new AllThreadsHeading(group, ResumeAsync, services.Time, services.Keyboard))];
        NewThreadCommand = newThread;
        RelayCommand<AllThreadsFilterItem> select = new(item => Choose(item!.Filter));
        Filters =
        [
            new AllThreadsFilterItem(AllThreadsFilter.All, "All", select) { IsSelected = true },
            new AllThreadsFilterItem(AllThreadsFilter.NeedsYou, "Needs you", select),
            new AllThreadsFilterItem(AllThreadsFilter.Working, "Working", select),
            new AllThreadsFilterItem(AllThreadsFilter.Done, "Done", select),
        ];
        services.Providers.Changed += OnProvidersChanged;
    }

    /// <summary>A sentence for the screen reader: why a Retry or Start now did not begin.</summary>
    public event Action<string>? Announced;

    /// <summary>Raised before and after lines of the list come, go or move, so the view can keep keyboard focus with its thread.</summary>
    public event Action? Moving;

    /// <inheritdoc cref="Moving"/>
    public event Action? Moved;

    /// <summary>The footer's link was pressed: Settings, on General (DQ-267).</summary>
    public event Action? OpensGeneral;

    public IRelayCommand NewThreadCommand { get; }

    public IReadOnlyList<AllThreadsFilterItem> Filters { get; }

    public AllThreadsFilter Filter { get; private set; }

    /// <summary>The list, headings and threads together.</summary>
    public VirtualRows<AllThreadsEntry> Rows { get; } = new();

    /// <summary>True when the filter has nothing in it; never before the engine's first answer.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = string.Empty;

    /// <summary>The cap as the footer writes it; empty before the engine's first answer, when no footer is drawn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCap))]
    public partial string CapText { get; private set; } = string.Empty;

    public bool HasCap => CapText.Length > 0;

    [ObservableProperty]
    public partial string FooterTail { get; private set; } = string.Empty;

    /// <summary>The screen is shown: its list takes the paging keys only then (<see cref="VirtualList.KeyTarget"/>).</summary>
    [ObservableProperty]
    public partial bool IsShown { get; private set; }

    /// <summary>
    /// Starts reading the engine's rows: the screen is shown. The first batch replaces whatever was held; until then the rows are
    /// as they were left, less any refusal.
    /// </summary>
    public void Activate()
    {
        if (IsShown)
        {
            return;
        }

        IsShown = true;
        ForgetRefusals();
        Rebuild();
        foreach (AllThreadsEntry line in Rows.Rows)
        {
            line.Placed();
        }

        _subscription = Subscription.Start(_workspace.ObserveAllThreadsAsync, _services.Ui, Apply);
    }

    /// <summary>Stops reading them: the screen was left.</summary>
    public void Deactivate()
    {
        IsShown = false;
        _subscription?.Dispose();
        _subscription = null;
    }

    /// <summary>The Workspace's own waiting list and projects, which the rows do not carry.</summary>
    public void Update(IReadOnlyList<ThreadId> needsYouOldestFirst, IReadOnlyList<ProjectRow> projects)
    {
        _needsYou = needsYouOldestFirst;
        _projects = projects;
        Rebuild();
    }

    public void Apply(AllThreadsDeltaBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        foreach (AllThreadsDelta delta in batch.Deltas)
        {
            switch (delta)
            {
                case AllThreadsReset reset:
                    _rows.Clear();
                    foreach (AllThreadsRow row in reset.Rows)
                    {
                        _rows[row.Id] = row;
                    }

                    _hasRows = true;
                    ShowCap(reset.RunningCap);
                    break;
                case AllThreadsRowChanged changed:
                    _rows[changed.Row.Id] = changed.Row;
                    break;
                case AllThreadsRowRemoved removed:
                    _rows.Remove(removed.Id);
                    break;
                case RunningCapChanged changed:
                    ShowCap(changed.RunningCap);
                    break;
            }
        }

        Rebuild();
    }

    public void Dispose()
    {
        Deactivate();
        _services.Providers.Changed -= OnProvidersChanged;
    }

    [RelayCommand]
    private void OpenGeneral() => OpensGeneral?.Invoke();

    private void ShowCap(int cap)
    {
        FooterTail = AllThreadsSentences.FooterTail(cap);
        CapText = cap.ToString(CultureInfo.InvariantCulture);
    }

    private void OnProvidersChanged()
    {
        foreach (AllThreadsThread thread in _threads.Values)
        {
            thread.ProviderIs(_services.Providers.Default);
        }

        Rebuild();
    }

    private void ForgetRefusals()
    {
        foreach (AllThreadsThread thread in _threads.Values)
        {
            thread.ForgetRefusal();
        }
    }

    private void Choose(AllThreadsFilter filter)
    {
        if (filter == Filter)
        {
            return;
        }

        Filter = filter;
        foreach (AllThreadsFilterItem item in Filters)
        {
            item.IsSelected = item.Filter == filter;
        }

        Rebuild(fromTop: true);
    }

    /// <summary>
    /// Every row's words as they now are, then the list as it should now be. Nothing while the screen is hidden: it is built when
    /// it is shown again.
    /// </summary>
    /// <param name="fromTop">Another filter was chosen: these are other rows, read from their top.</param>
    private void Rebuild(bool fromTop = false)
    {
        if (!IsShown)
        {
            return;
        }

        foreach (ThreadId gone in _threads.Keys.Where(id => !_rows.ContainsKey(id)).ToList())
        {
            _threads.Remove(gone);
        }

        List<AllThreadsEntry> lines = [];
        foreach (AllThreadsHeading heading in _headings)
        {
            IReadOnlyList<AllThreadsRow> rows = AllThreadsGroups.InOrder(heading.Group, _rows.Values, _needsYou);
            foreach (AllThreadsRow row in rows)
            {
                ThreadFor(row.Id).Show(row, ProjectName(row.ProjectId), _services.Providers.Words);
            }

            if (rows.Count > 0 && AllThreadsGroups.Shows(Filter, heading.Group))
            {
                lines.Add(heading);
                lines.AddRange(rows.Select(row => ThreadFor(row.Id)));
            }
        }

        MoveTo(lines, _rows.Values.Any(static row => row is { State: ThreadState.Queued, QueueBlock: SendBlock.PausedSinceReopened }), fromTop);
        EmptyText = AllThreadsSentences.EmptyText(Filter);
        IsEmpty = _hasRows && lines.Count == 0;
    }

    /// <summary>
    /// Changes <see cref="Rows"/> into <paramref name="target"/> by removing and inserting only the lines that moved, a run at a
    /// time; with <paramref name="fromTop"/> all of them at once, which takes the list to its top.
    /// </summary>
    /// <param name="paused">The queue's heading has Resume (AC-18).</param>
    private void MoveTo(List<AllThreadsEntry> target, bool paused, bool fromTop)
    {
        AllThreadsHeading queued = _headings.Single(heading => heading.Group == AllThreadsGroup.Queued);
        if (!fromTop && queued.IsPaused == paused && target.SequenceEqual(Rows.Rows))
        {
            return;
        }

        Moving?.Invoke();
        Dictionary<AllThreadsEntry, double> before = fromTop ? [] : Tops(Rows.Rows);
        List<int> resized = [];
        for (int index = 0; index < target.Count; index++)
        {
            if (target[index] is AllThreadsHeading heading && heading.IsFirst != (index == 0))
            {
                heading.IsFirst = index == 0;
                resized.Add(index);
            }
        }

        bool changed = queued.IsPaused != paused;
        queued.IsPaused = paused;
        if (changed)
        {
            // Resume came, or went, where the pointer may be.
            queued.Placed();
        }

        if (fromTop)
        {
            Rows.Reset(target);
        }
        else
        {
            HashSet<AllThreadsEntry> kept = KeptInOrder(Rows.Rows, target);
            foreach ((int first, int count) in Enumerable.Reverse(RunsNotIn(kept, Rows.Rows)))
            {
                Rows.RemoveRange(first, count);
            }

            foreach ((int first, int count) in RunsNotIn(kept, target))
            {
                Rows.InsertRange(first, target.GetRange(first, count));
            }

            resized.ForEach(Rows.Invalidate);
        }

        // Another filter's rows may each stand anywhere in the view: they have no place before.
        foreach ((AllThreadsEntry line, double top) in Tops(target))
        {
            if (!before.TryGetValue(line, out double was) || was != top)
            {
                line.Placed();
            }
        }

        Moved?.Invoke();
    }

    /// <summary>How far each of <paramref name="lines"/> is from the first one's top.</summary>
    private static Dictionary<AllThreadsEntry, double> Tops(IReadOnlyList<AllThreadsEntry> lines)
    {
        Dictionary<AllThreadsEntry, double> tops = new(lines.Count);
        double top = 0;
        foreach (AllThreadsEntry line in lines)
        {
            tops[line] = top;
            top += line.Height;
        }

        return tops;
    }

    /// <summary>The runs of <paramref name="lines"/> that are not in <paramref name="kept"/>, first to last.</summary>
    private static List<(int First, int Count)> RunsNotIn(HashSet<AllThreadsEntry> kept, IReadOnlyList<AllThreadsEntry> lines)
    {
        List<(int First, int Count)> runs = [];
        for (int index = 0; index < lines.Count; index++)
        {
            if (kept.Contains(lines[index]))
            {
                continue;
            }

            if (runs.Count > 0 && runs[^1] is var (first, count) && first + count == index)
            {
                runs[^1] = (first, count + 1);
            }
            else
            {
                runs.Add((index, 1));
            }
        }

        return runs;
    }

    /// <summary>
    /// The most lines that are in both lists and in the same order in both (the longest increasing run of old places): they stay
    /// where they are, and so do their views and their focus.
    /// </summary>
    private static HashSet<AllThreadsEntry> KeptInOrder(IReadOnlyList<AllThreadsEntry> old, List<AllThreadsEntry> target)
    {
        Dictionary<AllThreadsEntry, int> places = [];
        for (int index = 0; index < old.Count; index++)
        {
            places[old[index]] = index;
        }

        // ends[n]: the line that ends the best run of n + 1 lines so far, the one with the lowest old place.
        List<AllThreadsEntry> ends = [];
        Dictionary<AllThreadsEntry, AllThreadsEntry?> previous = [];
        foreach (AllThreadsEntry line in target.Where(places.ContainsKey))
        {
            int low = 0;
            int high = ends.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                (low, high) = places[ends[middle]] < places[line] ? (middle + 1, high) : (low, middle);
            }

            previous[line] = low > 0 ? ends[low - 1] : null;
            if (low == ends.Count)
            {
                ends.Add(line);
            }
            else
            {
                ends[low] = line;
            }
        }

        HashSet<AllThreadsEntry> kept = [];
        for (AllThreadsEntry? line = ends.LastOrDefault(); line is not null; line = previous[line])
        {
            kept.Add(line);
        }

        return kept;
    }

    private AllThreadsThread ThreadFor(ThreadId id)
    {
        if (!_threads.TryGetValue(id, out AllThreadsThread? thread))
        {
            thread = new AllThreadsThread(id, ActAsync, opened => _open(opened.Id), _services.Time, _services.Keyboard);
            _threads.Add(id, thread);
        }

        return thread;
    }

    /// <summary>Resume, on the Queued heading (AC-18): the engine lets every paused thread go, and its rows say so.</summary>
    private Task ResumeAsync() => Task.Run(() => _services.Threads.ResumeQueueAsync(CancellationToken.None));

    private string ProjectName(string? id) =>
        id is null ? AllThreadsSentences.Scratchpad : _projects.FirstOrDefault(project => project.Id == id)?.Name ?? id;

    /// <summary>
    /// The row's button: Review and Open open the thread, Retry and Start now act on it here (AC-12). A refusal is said in the row,
    /// since the thread itself does not change.
    /// </summary>
    private async Task ActAsync(AllThreadsThread thread)
    {
        ThreadId id = thread.Id;
        AllThreadsRow? pressed = thread.Row;
        SendBlock block;
        switch (thread.Action)
        {
            case AllThreadsAction.Retry:
                block = await Task.Run(() => _services.Threads.RetryAsync(id, null, CancellationToken.None)).ConfigureAwait(false);
                break;
            case AllThreadsAction.StartNow:
                block = await Task.Run(() => _services.Threads.StartNowAsync(id, CancellationToken.None)).ConfigureAwait(false);
                break;
            default:
                await _open(id).ConfigureAwait(false);
                return;
        }

        // Busy: the thread was begun while the button was pressed, by the queue or from its own view, which is what was asked for.
        if (block is SendBlock.None or SendBlock.ThreadBusy)
        {
            return;
        }

        _services.Ui.Post(() =>
        {
            if (!Equals(thread.Row, pressed))
            {
                // The thread has changed since the press: what the row says now is newer than this answer.
                return;
            }

            string sentence = AllThreadsSentences.ForRefusal(block, _services.Providers.Words);
            thread.Refuse(sentence, block, _services.Providers.Default);
            Announced?.Invoke(sentence);
        });
    }
}
