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
    public long Seq { get; } = row.Seq;

    public string SeqText { get; } = row.Seq.ToString(CultureInfo.InvariantCulture);

    /// <summary>The time of day the event was stored, in UTC as the store holds it.</summary>
    public string TimeText { get; } = row.At.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string Kind { get; } = row.Kind;

    /// <summary>The fields as "name value" pairs.</summary>
    public string FieldsText { get; } = string.Join("  ", row.Fields.Select(field => $"{field.Name} {field.Value}"));
}

/// <summary>
/// PLACEHOLDER (design question DQ-16): the event log panel under the transcript, read-only, newest at the
/// bottom, in the row style of the "Event kinds in the log" list in docs/design/WsStates.dc.html.
/// It subscribes when the panel is first opened.
/// </summary>
public sealed partial class EventLogViewModel(IThreadService threads, IUiDispatcher ui, ThreadId thread) : ObservableObject, IDisposable
{
    public const int PageSize = 200;

    private Subscription? _subscription;
    private bool _isLoadingOlder;

    public VirtualRows<EventLogRowViewModel> Rows { get; } = new();

    /// <summary>The latest value the engine sent.</summary>
    [ObservableProperty]
    public partial bool HasOlder { get; private set; }

    public void Activate() =>
        _subscription ??= Subscription.Start(token => threads.ObserveEventLogAsync(thread, PageSize, token), ui, Apply);

    public void Apply(EventLogBatch batch)
    {
        EventLogRowViewModel[] rows = [.. batch.Rows.Select(row => new EventLogRowViewModel(row))];
        if (batch.IsReset)
        {
            Rows.Reset(rows);
        }
        else
        {
            Rows.AddRange(rows);
        }

        HasOlder = batch.HasOlder;
    }

    [RelayCommand]
    public async Task LoadOlderAsync()
    {
        if (!HasOlder || _isLoadingOlder || Rows.Count == 0)
        {
            return;
        }

        _isLoadingOlder = true;
        long before = Rows[0].Seq;
        EventLogPage page = await Task.Run(() => threads.ReadOlderEventsAsync(thread, before, PageSize, CancellationToken.None)).ConfigureAwait(false);
        ui.Post(() =>
        {
            Rows.InsertRange(0, [.. page.Rows.Select(row => new EventLogRowViewModel(row))]);
            HasOlder = page.HasOlder;
            _isLoadingOlder = false;
        });
    }

    public void Dispose() => _subscription?.Dispose();
}
