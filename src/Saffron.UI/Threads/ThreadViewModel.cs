using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>What a thread view model is built from. One per window.</summary>
public sealed record ThreadServices(IThreadService Threads, IUiDispatcher Ui, IKeyboardService Keyboard, ProviderDirectory Providers, TimeProvider Time, Action OpenProviders);

/// <summary>
/// One open thread: its header, its transcript rows, its composer and its event log. Every change arrives as
/// a <see cref="ThreadDeltaBatch"/> and is applied in one post to the UI thread; commands are sent off the UI
/// thread and what they cause comes back as a batch (feature brief 0001, section 6.3).
/// </summary>
public sealed partial class ThreadViewModel : ObservableObject, IDisposable
{
    /// <summary>Opening reads the newest 200 items; scrolling to the top pages 200 older ones.</summary>
    public const int PageSize = 200;

    private readonly ThreadServices _services;
    private Subscription? _subscription;
    private long _oldestLoadedSeq;
    private bool _isLoadingOlder;

    public ThreadViewModel(ThreadServices services, ThreadId id)
    {
        _services = services;
        Id = id;
        Composer = new ComposerViewModel(ComposerForm.Reply, services.Keyboard, services.Providers, SendAsync, services.OpenProviders);
        EventLog = new EventLogViewModel(services.Threads, services.Ui, id);
        OpenProvidersCommand = new RelayCommand(services.OpenProviders);
        services.Providers.Changed += OnProvidersChanged;
    }

    /// <summary>Raised on the UI thread when the thread was deleted.</summary>
    public event Action? Removed;

    public ThreadId Id { get; }

    public VirtualRows<TranscriptRow> Rows { get; } = new();

    public ComposerViewModel Composer { get; }

    public EventLogViewModel EventLog { get; }

    public IRelayCommand OpenProvidersCommand { get; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>"Scratchpad", or a project's name: the pill beside the title (PLACEHOLDER for a Scratchpad thread, design question DQ-28).</summary>
    [ObservableProperty]
    public partial string LocationLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial ThreadState State { get; private set; }

    /// <summary>Pause is drawn only while the engine says the thread can be paused (PLACEHOLDER for the other states, design question DQ-26).</summary>
    [ObservableProperty]
    public partial bool CanPause { get; private set; }

    /// <summary>The latest value the engine sent: true while older items can be paged in.</summary>
    [ObservableProperty]
    public partial bool HasOlder { get; private set; }

    [ObservableProperty]
    public partial bool IsEventLogOpen { get; private set; }

    /// <summary>PLACEHOLDER (design question DQ-23): deleting asks once, in place, in the header.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingDelete { get; private set; }

    public void Activate() =>
        _subscription ??= Subscription.Start(token => _services.Threads.ObserveAsync(Id, PageSize, token), _services.Ui, Apply);

    /// <summary>Applies one batch, in order. A delta of a kind this build does not know is ignored.</summary>
    public void Apply(ThreadDeltaBatch batch)
    {
        foreach (ThreadDelta delta in batch.Deltas)
        {
            switch (delta)
            {
                case ThreadReset reset:
                    ApplyHeader(reset.Snapshot.Header);
                    Composer.Apply(reset.Snapshot.Composer);
                    Rows.Reset(reset.Snapshot.Items.SelectMany(RowsFor));
                    _oldestLoadedSeq = reset.Snapshot.OldestLoadedSeq;
                    HasOlder = reset.Snapshot.HasOlder;
                    break;
                case HeaderChanged changed:
                    ApplyHeader(changed.Header);
                    break;
                case ComposerChanged changed:
                    Composer.Apply(changed.Composer);
                    break;
                case ItemsAppended appended:
                    Rows.AddRange([.. appended.Items.SelectMany(RowsFor)]);
                    break;
                case ItemReplaced replaced:
                    Replace(replaced.Item);
                    break;
                case BlockOpened opened:
                    Rows.InsertRange(IndexAfter(opened.Seq), [new AgentBlockRow(opened.Seq, opened.BlockIndex, opened.Kind)]);
                    break;
                case TailTextAppended tail:
                    if (FindBlock(tail.Seq, tail.BlockIndex) is (int index, AgentBlockRow row) && !row.IsClosed)
                    {
                        row.Append(tail.Text);
                        Rows.Invalidate(index);
                    }

                    break;
                case BlockClosed closed:
                    if (FindBlock(closed.Seq, closed.BlockIndex) is (int closedIndex, AgentBlockRow closedRow) && closedRow.Close(closed.Block))
                    {
                        Rows.Invalidate(closedIndex);
                    }

                    break;
                case MessageClosed closed:
                    if (closed.WasInterrupted)
                    {
                        Rows.InsertRange(IndexAfter(closed.Seq), [new InterruptedRow(closed.Seq)]);
                    }

                    break;
                case ThreadRemoved:
                    Removed?.Invoke();
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>Asks the engine to stop the running turn. The Stopped state arrives as a batch.</summary>
    [RelayCommand]
    public Task PauseAsync() => Task.Run(() => _services.Threads.PauseAsync(Id, CancellationToken.None));

    [RelayCommand]
    private void ToggleEventLog()
    {
        IsEventLogOpen = !IsEventLogOpen;
        if (IsEventLogOpen)
        {
            EventLog.Activate();
        }
    }

    [RelayCommand]
    private void RequestDelete() => IsConfirmingDelete = true;

    [RelayCommand]
    private void CancelDelete() => IsConfirmingDelete = false;

    /// <summary>Deletes the thread and everything it owns. The removal arrives as a batch.</summary>
    [RelayCommand]
    public Task ConfirmDeleteAsync()
    {
        IsConfirmingDelete = false;
        return Task.Run(() => _services.Threads.DeleteAsync(Id, CancellationToken.None));
    }

    /// <summary>Pages older items in above the ones shown. Called when the list is scrolled near its top.</summary>
    [RelayCommand]
    public async Task LoadOlderAsync()
    {
        if (!HasOlder || _isLoadingOlder)
        {
            return;
        }

        _isLoadingOlder = true;
        long before = _oldestLoadedSeq;
        ThreadPage page = await Task.Run(() => _services.Threads.ReadOlderAsync(Id, before, PageSize, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            Rows.InsertRange(0, [.. page.Items.SelectMany(RowsFor)]);
            if (page.Items.Count > 0)
            {
                _oldestLoadedSeq = page.Items[0].Seq;
            }

            HasOlder = page.HasOlder;
            _isLoadingOlder = false;
        });
    }

    public void Dispose()
    {
        _services.Providers.Changed -= OnProvidersChanged;
        _subscription?.Dispose();
        EventLog.Dispose();
        Composer.Detach();
    }

    private async Task SendAsync(string text)
    {
        SendBlock block = await Task.Run(() => _services.Threads.SendAsync(Id, text, CancellationToken.None)).ConfigureAwait(false);
        _services.Ui.Post(() =>
        {
            if (block == SendBlock.None)
            {
                // Accepted: the message itself arrives as a batch.
                Composer.Text = string.Empty;
            }
            else
            {
                Composer.Block = block;
            }
        });
    }

    // A thread can be on screen before the first provider list has arrived: its error rows then name
    // "your provider", and are rewritten here once the card's names are known.
    private void OnProvidersChanged()
    {
        for (int index = 0; index < Rows.Count; index++)
        {
            if (Rows[index] is RunErrorRow error)
            {
                string sentence = RunSentences.ForError(error.Kind, error.RetryAfter, _services.Providers.Words, _services.Time.LocalTimeZone);
                if (sentence != error.Sentence)
                {
                    error.Sentence = sentence;
                    Rows.Invalidate(index);
                }
            }
        }
    }

    private void ApplyHeader(ThreadHeader header)
    {
        Title = header.Title;
        LocationLabel = header.Location.Label;
        State = header.State;
        CanPause = header.CanPause;
    }

    private IEnumerable<TranscriptRow> RowsFor(ThreadItem item)
    {
        switch (item)
        {
            case UserMessageItem user:
                yield return new UserMessageRow(user.Seq, user.Text);
                break;
            case AgentMessageItem agent:
                for (int index = 0; index < agent.Blocks.Count; index++)
                {
                    yield return new AgentBlockRow(agent.Seq, index, agent.Blocks[index]);
                }

                if (agent.WasInterrupted)
                {
                    yield return new InterruptedRow(agent.Seq);
                }

                break;
            case RunErrorItem error:
                yield return new RunErrorRow(
                    error.Seq,
                    error.Kind,
                    error.RetryAfter,
                    RunSentences.ForError(error.Kind, error.RetryAfter, _services.Providers.Words, _services.Time.LocalTimeZone),
                    RunSentences.ErrorLeadsToProviders(error.Kind) ? OpenProvidersCommand : null);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Swaps an item's rows for the ones its new value gives. A closed block whose parsed block is the same
    /// object keeps its row, so nothing that did not change is measured again.
    /// </summary>
    private void Replace(ThreadItem item)
    {
        int last = Rows.LastIndexOf(row => row.Seq == item.Seq);
        if (last < 0)
        {
            return;
        }

        int first = last;
        while (first > 0 && Rows[first - 1].Seq == item.Seq)
        {
            first--;
        }

        TranscriptRow[] replacement = [.. RowsFor(item)];
        int kept = 0;
        while (kept < replacement.Length && first + kept <= last
            && Rows[first + kept] is AgentBlockRow { IsClosed: true } old && replacement[kept] is AgentBlockRow now && ReferenceEquals(old.Block, now.Block))
        {
            kept++;
        }

        Rows.RemoveRange(first + kept, last - first + 1 - kept);
        Rows.InsertRange(first + kept, replacement[kept..]);
    }

    /// <summary>The index just past the last row of the item <paramref name="seq"/>, or the end when it has no row yet.</summary>
    private int IndexAfter(long seq)
    {
        int last = Rows.LastIndexOf(row => row.Seq <= seq);
        return last + 1;
    }

    private (int Index, AgentBlockRow Row)? FindBlock(long seq, int blockIndex)
    {
        int index = Rows.LastIndexOf(row => row is AgentBlockRow block && block.Seq == seq && block.BlockIndex == blockIndex);
        return index < 0 ? null : (index, (AgentBlockRow)Rows[index]);
    }
}
