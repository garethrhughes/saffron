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
    private readonly AllThreadsHeading[] _headings = [.. Enum.GetValues<AllThreadsGroup>().Select(group => new AllThreadsHeading(group))];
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
        NewThreadCommand = newThread;
        RelayCommand<AllThreadsFilterItem> select = new(item => Choose(item!.Filter));
        Filters =
        [
            new AllThreadsFilterItem(AllThreadsFilter.All, "All", select) { IsSelected = true },
            new AllThreadsFilterItem(AllThreadsFilter.NeedsYou, "Needs you", select),
            new AllThreadsFilterItem(AllThreadsFilter.Working, "Working", select),
            new AllThreadsFilterItem(AllThreadsFilter.Done, "Done", select),
        ];
        services.Providers.Changed += Rebuild;
    }

    /// <summary>A sentence for the screen reader: why a Retry or Start now did not begin.</summary>
    public event Action<string>? Announced;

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

    /// <summary>Starts reading the engine's rows: the screen is shown. The first batch replaces whatever was held.</summary>
    public void Activate()
    {
        IsShown = true;
        _subscription ??= Subscription.Start(_workspace.ObserveAllThreadsAsync, _services.Ui, Apply);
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
        _services.Providers.Changed -= Rebuild;
    }

    private void ShowCap(int cap)
    {
        FooterTail = AllThreadsSentences.FooterTail(cap);
        CapText = cap.ToString(CultureInfo.InvariantCulture);
    }

    private void Choose(AllThreadsFilter filter)
    {
        Filter = filter;
        foreach (AllThreadsFilterItem item in Filters)
        {
            item.IsSelected = item.Filter == filter;
        }

        Rebuild();
    }

    /// <summary>Every row's words as they now are, then the list as it should now be.</summary>
    private void Rebuild()
    {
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

        MoveTo(lines);
        EmptyText = AllThreadsSentences.EmptyText(Filter);
        IsEmpty = _hasRows && lines.Count == 0;
    }

    /// <summary>Changes <see cref="Rows"/> into <paramref name="target"/> by removing and inserting only the lines that moved.</summary>
    private void MoveTo(List<AllThreadsEntry> target)
    {
        HashSet<AllThreadsEntry> wanted = [.. target];
        for (int index = Rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Rows[index]))
            {
                Rows.RemoveRange(index, 1);
            }
        }

        for (int index = 0; index < target.Count; index++)
        {
            AllThreadsEntry line = target[index];
            if (index < Rows.Count && ReferenceEquals(Rows[index], line))
            {
                continue;
            }

            if (index + 1 < Rows.Count && ReferenceEquals(Rows[index + 1], line))
            {
                // The line here belongs further down, where it is put when its turn comes.
                Rows.RemoveRange(index, 1);
                continue;
            }

            int now = Rows.LastIndexOf(row => ReferenceEquals(row, line));
            if (now >= 0)
            {
                Rows.RemoveRange(now, 1);
            }

            Rows.InsertRange(index, [line]);
        }

        if (Rows.Count > target.Count)
        {
            Rows.RemoveRange(target.Count, Rows.Count - target.Count);
        }

        for (int index = 0; index < target.Count; index++)
        {
            if (target[index] is AllThreadsHeading heading && heading.IsFirst != (index == 0))
            {
                heading.IsFirst = index == 0;
                Rows.Invalidate(index);
            }
        }
    }

    private AllThreadsThread ThreadFor(ThreadId id)
    {
        if (!_threads.TryGetValue(id, out AllThreadsThread? thread))
        {
            thread = new AllThreadsThread(id, ActAsync, opened => _open(opened.Id));
            _threads.Add(id, thread);
        }

        return thread;
    }

    private string ProjectName(string? id) =>
        id is null ? AllThreadsSentences.Scratchpad : _projects.FirstOrDefault(project => project.Id == id)?.Name ?? id;

    /// <summary>
    /// The row's button: Review and Open open the thread, Retry and Start now act on it here (AC-12). A refusal is said in the row,
    /// since the thread itself does not change.
    /// </summary>
    private async Task ActAsync(AllThreadsThread thread)
    {
        ThreadId id = thread.Id;
        AllThreadsAction action = thread.Action;
        SendBlock block;
        switch (action)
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

        // Busy: the queue began it while the button was pressed, which is what was asked for.
        bool began = block == SendBlock.None || (action == AllThreadsAction.StartNow && block == SendBlock.ThreadBusy);
        if (!began)
        {
            _services.Ui.Post(() =>
            {
                string sentence = AllThreadsSentences.ForRefusal(block, _services.Providers.Words);
                thread.Refuse(sentence);
                Announced?.Invoke(sentence);
            });
        }
    }
}
