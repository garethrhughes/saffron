using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Changes;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>The opened row's tabs (RunView).</summary>
public enum StageTab { Result, Given, ToolCalls, Conversation }

/// <summary>An entry of the Stages list: a section's title or a row, each this far in from the list's inner edge (DQ-190).</summary>
public abstract class StageListEntry(double indent) : ObservableObject
{
    public double Indent { get; } = indent;
}

/// <summary>A section's title (RunView): "LOOP · ROUND 1", "IF · …", "FINISH", in capitals.</summary>
public sealed class StageSectionEntry(string title, double indent) : StageListEntry(indent)
{
    public string Title { get; } = title.ToUpperInvariant();

    public Thickness Margin { get; } = Metrics.Stages.TitleMargin(indent);
}

/// <summary>One row of the list (RunView; DQ-191): the mark, the name, the label at the right.</summary>
public sealed partial class StageRowEntry : StageListEntry
{
    private readonly StageRow _row;

    public StageRowEntry(StageRow row, double indent, Action<string> open)
        : base(indent)
    {
        _row = row;
        Mark = StageSentences.MarkKind(row.Mark);
        Padding = Metrics.Stages.RowPadding(indent);
        OpenCommand = new RelayCommand(() => open(row.Key));
    }

    public string Key => _row.Key;

    public string Name => _row.Name;

    public string RightLabel => _row.RightLabel ?? string.Empty;

    public bool HasRightLabel => RightLabel.Length > 0;

    /// <summary>The line under the name: the Done row's headline (review of 3206997, Major 2); empty for none.</summary>
    public string Note => _row.Note ?? string.Empty;

    public bool HasNote => Note.Length > 0;

    /// <summary>The headline says the review ended against the change (DQ-207): the warn triangle beside it, and the primary ink.</summary>
    public bool NoteWarns => _row.NoteWarns;

    /// <summary>The id the fidelity check knows the note by; null for a row with none.</summary>
    public string? NoteDesignId => HasNote ? "div:" + Name + " note" : null;

    public StatusMarkKind Mark { get; }

    public Thickness Padding { get; }

    /// <summary>The id the fidelity check knows the row by: RunView's button, its name then its label.</summary>
    public string DesignId => "button:" + Name + RightLabel;

    public IRelayCommand OpenCommand { get; }

    /// <summary>The row whose detail shows: surface-active, title ink, its label in the primary ink (DQ-191).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsOpened { get; set; }

    /// <summary>Where the arrows have moved to; Enter opens it.</summary>
    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    /// <summary>The highlight is drawn: the row is highlighted and the list has keyboard focus (a focus ring, ButtonStates).</summary>
    [ObservableProperty]
    public partial bool ShowsHighlight { get; set; }

    /// <summary>"Reviewer, step 3, round 1, done, changes requested", and ", open" while its detail shows.</summary>
    public string AccessibleName => StageSentences.RowName(_row, IsOpened);
}

/// <summary>
/// The Stages view (feature 0018, section 3; RunView, StagesDetails): the list of every step execution in its sections,
/// and the opened row's detail, live through <see cref="IThreadStages.ObserveStageDetailAsync"/> while Stages shows.
/// Keyboard: Up and Down move the highlight over rows, Home and End jump, Enter opens it, Escape goes back.
/// </summary>
/// <param name="openPath">Opens a Result path in the file view (AC-7); null where nothing opens one.</param>
public sealed partial class StagesViewModel(
    IThreadStages stages, IUiDispatcher ui, ThreadId thread, Func<ThreadItem, IEnumerable<TranscriptRow>> rowsFor, Action back, Action<string, FileViewReason>? openPath = null)
    : ObservableObject, IDisposable
{
    /// <summary>Makes a tab of the opened row a place whose text can be selected; set by the thread it is of.</summary>
    internal Func<IVirtualListSource, SelectablePlace>? PlaceFor { get; init; }

    private Subscription? _detail;
    private string? _currentKey;
    private bool _isShown;

    public string ListName { get; } = StageSentences.List;

    public string DetailName { get; } = StageSentences.Detail;

    public string ResultText { get; } = StageSentences.ResultTab;

    public string GivenText { get; } = StageSentences.GivenTab;

    public string ToolCallsText { get; } = StageSentences.ToolCallsTab;

    public string ConversationText { get; } = StageSentences.ConversationTab;

    [ObservableProperty]
    public partial IReadOnlyList<StageListEntry> Entries { get; private set; } = [];

    /// <summary>The row whose detail shows.</summary>
    [ObservableProperty]
    public partial string? OpenedKey { get; private set; }

    /// <summary>The row the arrows are on.</summary>
    [ObservableProperty]
    public partial string? HighlightedKey { get; private set; }

    /// <summary>The opened row's detail; null until it has arrived, or while the row is not there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial StageDetailViewModel? Detail { get; private set; }

    partial void OnDetailChanged(StageDetailViewModel? oldValue, StageDetailViewModel? newValue) => oldValue?.Dispose();

    public bool HasDetail => Detail is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResultTab), nameof(IsGivenTab), nameof(IsToolCallsTab), nameof(IsConversationTab),
        nameof(ResultName), nameof(GivenName), nameof(ToolCallsName), nameof(ConversationName))]
    public partial StageTab Tab { get; private set; }

    public bool IsResultTab => Tab == StageTab.Result;

    public bool IsGivenTab => Tab == StageTab.Given;

    public bool IsToolCallsTab => Tab == StageTab.ToolCalls;

    public bool IsConversationTab => Tab == StageTab.Conversation;

    public string ResultName => ChangesSentences.ScopeName(ResultText, IsResultTab);

    public string GivenName => ChangesSentences.ScopeName(GivenText, IsGivenTab);

    public string ToolCallsName => ChangesSentences.ScopeName(ToolCallsText, IsToolCallsTab);

    public string ConversationName => ChangesSentences.ScopeName(ConversationText, IsConversationTab);

    /// <summary>Raised when the highlight moves by a key, so the view can bring that row into view.</summary>
    public event Action<string>? HighlightMoved;

    /// <summary>The row the highlight moved to, said by name: the rows are not focus stops, the list is.</summary>
    public event Action<string>? Announced;

    /// <summary>The list has keyboard focus; the view sets it. The highlight is drawn only then.</summary>
    [ObservableProperty]
    public partial bool IsListFocused { get; set; }

    partial void OnIsListFocusedChanged(bool value) => DrawHighlight();

    /// <summary>The row Stages opens at with none named: the step the workflow is at, else the last row.</summary>
    public string? DefaultKey => _currentKey ?? Rows().LastOrDefault()?.Key;

    /// <summary>Takes the engine's latest value whole, keeping what is opened and highlighted.</summary>
    public void Apply(StagesView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        _currentKey = view.CurrentKey;
        List<StageListEntry> entries = [];
        foreach (StageSection section in view.Sections)
        {
            bool titled = section.Kind != StageSectionKind.Steps && section.Title is not null;
            double titleIndent = Metrics.Stages.IndentBase + (Metrics.Stages.IndentStep * section.Depth);
            if (titled)
            {
                entries.Add(new StageSectionEntry(section.Title!, titleIndent));
            }

            // DQ-190: a loop's or an if's rows sit 12 further in than its title; the steps outside every block and Finish's do not.
            double rowIndent = titled && section.Kind != StageSectionKind.Finish ? titleIndent + Metrics.Stages.IndentStep : titleIndent;
            entries.AddRange(section.Rows.Select(row => new StageRowEntry(row, rowIndent, Open)
            {
                IsOpened = row.Key == OpenedKey,
                IsHighlighted = row.Key == HighlightedKey,
                ShowsHighlight = IsListFocused && row.Key == HighlightedKey,
            }));
        }

        Entries = entries;
    }

    /// <summary>Stages is shown, opened at <paramref name="key"/>, or at <see cref="DefaultKey"/> when it is null.</summary>
    public void Show(string? key)
    {
        _isShown = true;
        if ((key ?? DefaultKey) is { } opened)
        {
            Open(opened);
        }
    }

    /// <summary>Stages is hidden: the opened row's detail is no longer followed. What was opened is kept.</summary>
    public void Hide()
    {
        _isShown = false;
        _detail?.Dispose();
        _detail = null;
    }

    /// <summary>Opens <paramref name="key"/>: highlights it and follows its detail while Stages shows.</summary>
    public void Open(string key)
    {
        if (key != OpenedKey || _detail is null)
        {
            if (key != OpenedKey)
            {
                Detail = null;
            }

            OpenedKey = key;
            Follow(key);
        }

        Highlight(key);
        foreach (StageRowEntry row in Rows())
        {
            row.IsOpened = row.Key == key;
        }
    }

    /// <summary>A key pressed while the list has focus. True when it was used.</summary>
    public bool Keys(KeyChord chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        if (chord.Modifiers != KeyModifiers.None)
        {
            return false;
        }

        if (chord.Key == KeyNames.Escape)
        {
            back();
            return true;
        }

        if (chord.Key == KeyNames.Enter)
        {
            if (HighlightedKey is { } highlighted)
            {
                Open(highlighted);
            }

            return HighlightedKey is not null;
        }

        StageRowEntry[] rows = [.. Rows()];
        if (rows.Length == 0)
        {
            return false;
        }

        int at = Array.FindIndex(rows, row => row.Key == HighlightedKey);
        int to = chord.Key switch
        {
            KeyboardStop.Up => Math.Max(0, at - 1),
            KeyboardStop.Down => at < 0 ? 0 : Math.Min(rows.Length - 1, at + 1),
            KeyboardStop.Home => 0,
            KeyboardStop.End => rows.Length - 1,
            _ => -1,
        };
        if (to < 0)
        {
            return false;
        }

        Highlight(rows[to].Key);
        HighlightMoved?.Invoke(rows[to].Key);
        Announced?.Invoke(rows[to].AccessibleName);
        return true;
    }

    [RelayCommand]
    private void ShowResult() => Tab = StageTab.Result;

    [RelayCommand]
    private void ShowGiven() => Tab = StageTab.Given;

    [RelayCommand]
    private void ShowToolCalls() => Tab = StageTab.ToolCalls;

    [RelayCommand]
    private void ShowConversationTab() => Tab = StageTab.Conversation;

    public void Dispose()
    {
        _detail?.Dispose();
        _detail = null;
        Detail?.Dispose();
    }

    private void Highlight(string key)
    {
        HighlightedKey = key;
        foreach (StageRowEntry row in Rows())
        {
            row.IsHighlighted = row.Key == key;
        }

        DrawHighlight();
    }

    private void DrawHighlight()
    {
        foreach (StageRowEntry row in Rows())
        {
            row.ShowsHighlight = IsListFocused && row.IsHighlighted;
        }
    }

    private void Follow(string key)
    {
        _detail?.Dispose();
        _detail = _isShown ? Subscription.Start(token => stages.ObserveStageDetailAsync(thread, key, token), ui, value => ApplyDetail(key, value)) : null;
    }

    private void ApplyDetail(string key, StageDetail? value)
    {
        if (key != OpenedKey)
        {
            return;
        }

        if (value is null)
        {
            Detail = null;
        }
        else if (Detail is { } shown && shown.Key == value.Row.Key)
        {
            shown.Update(value);
        }
        else
        {
            Detail = new StageDetailViewModel(value, rowsFor, openPath, PlaceFor);
        }
    }

    private IEnumerable<StageRowEntry> Rows() => Entries.OfType<StageRowEntry>();
}
