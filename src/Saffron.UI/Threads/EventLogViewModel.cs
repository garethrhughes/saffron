using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>One line of the event log: sizes and names, never message text.</summary>
public sealed class EventLogRowViewModel(EventLogRow row)
{
    /// <summary>Between the fields, as frame ThreadSingle joins them ("role user · 118 chars").</summary>
    public const string FieldSeparator = " · ";

    public long Seq { get; } = row.Seq;

    public string SeqText { get; } = row.Seq.ToString(CultureInfo.InvariantCulture);

    /// <summary>The time of day the event was stored, in UTC as the store holds it.</summary>
    public string TimeText { get; } = row.At.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string Kind { get; } = row.Kind;

    /// <summary>The fields as "name value" pairs; a handoff as its two step ids, "plan → build" (feature 0013, section 6, AC-11).</summary>
    public string FieldsText { get; } = FieldsOf(row);

    private static string FieldsOf(EventLogRow row) => row is { Kind: HandoffKind, Fields: [{ Name: "from" } from, { Name: "to" } to] }
        ? from.Value + WorkflowSentences.HandoffArrow + to.Value
        : string.Join(FieldSeparator, row.Fields.Select(field => $"{field.Name} {field.Value}"));

    /// <summary>
    /// The engine's kind of a handoff between two workflow steps. Contracts names no event kinds (the engine's constants are in
    /// Core, which the UI may not reference), so the kind is written here once.
    /// </summary>
    private const string HandoffKind = "handoff";
}

/// <summary>
/// The Events view of the thread's right-hand panel (DQ-16, frame ThreadSingle): the thread's event log, read-only,
/// newest at the bottom, with a filter field and a count at its top. It subscribes when the view is first shown.
/// The service has no filter, so the filter is applied here, to the rows read so far: older ones join as they are paged in.
/// </summary>
public sealed partial class EventLogViewModel(IThreadService threads, IUiDispatcher ui, ThreadId thread) : ObservableObject, IDisposable
{
    public const int PageSize = 200;

    /// <summary>The filter field's placeholder (frame ThreadSingle).</summary>
    public const string FilterPlaceholder = "Filter by kind";

    private readonly List<EventLogRowViewModel> _all = [];
    private Subscription? _subscription;
    private bool _isLoadingOlder;

    /// <summary>The rows shown: every row read whose kind holds <see cref="FilterText"/>, oldest first.</summary>
    public VirtualRows<EventLogRowViewModel> Rows { get; } = new();

    /// <summary>The latest value the engine sent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText))]
    public partial bool HasOlder { get; private set; }

    /// <summary>What the filter field holds; matched against each row's kind, ignoring case.</summary>
    [ObservableProperty]
    public partial string FilterText { get; set; } = string.Empty;

    /// <summary>
    /// "56 events", of the whole log whatever the filter shows. With older events not read yet, the newest event's
    /// number stands for the count: a thread's events are numbered from 1 as they are stored.
    /// </summary>
    [ObservableProperty]
    public partial string CountText { get; private set; } = Count(0);

    public void Activate() =>
        _subscription ??= Subscription.Start(token => threads.ObserveEventLogAsync(thread, PageSize, token), ui, Apply);

    public void Apply(EventLogBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        EventLogRowViewModel[] rows = [.. batch.Rows.Select(row => new EventLogRowViewModel(row))];
        if (batch.IsReset)
        {
            _all.Clear();
            _all.AddRange(rows);
            Rows.Reset(rows.Where(Matches));
        }
        else
        {
            _all.AddRange(rows);
            Rows.AddRange([.. rows.Where(Matches)]);
        }

        HasOlder = batch.HasOlder;
        Recount();
    }

    [RelayCommand]
    public async Task LoadOlderAsync()
    {
        if (!HasOlder || _isLoadingOlder || _all.Count == 0)
        {
            return;
        }

        _isLoadingOlder = true;
        long before = _all[0].Seq;
        EventLogPage page;
        try
        {
            page = await Task.Run(() => threads.ReadOlderEventsAsync(thread, before, PageSize, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Saffron is closing: its store reads nothing more, and this window is going too.
            return;
        }

        ui.Post(() =>
        {
            EventLogRowViewModel[] older = [.. page.Rows.Select(row => new EventLogRowViewModel(row))];
            _all.InsertRange(0, older);
            Rows.InsertRange(0, [.. older.Where(Matches)]);
            HasOlder = page.HasOlder;
            _isLoadingOlder = false;
            Recount();
        });
    }

    public void Dispose() => _subscription?.Dispose();

    partial void OnFilterTextChanged(string value) => Rows.Reset(_all.Where(Matches));

    private bool Matches(EventLogRowViewModel row) =>
        FilterText.Length == 0 || row.Kind.Contains(FilterText.Trim(), StringComparison.OrdinalIgnoreCase);

    private void Recount() => CountText = Count(HasOlder && _all.Count > 0 ? _all[^1].Seq : _all.Count);

    private static string Count(long events) => events == 1 ? "1 event" : string.Create(CultureInfo.InvariantCulture, $"{events} events");
}
