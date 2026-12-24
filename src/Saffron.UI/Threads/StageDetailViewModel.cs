using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// One row of what a step was given: DQ-195's diff line is drawn in the secondary ink where the diff went. A line over the
/// file view's bound is cut there with its marker (infosec's final review of 4c, M-3).
/// </summary>
public sealed record GivenLine(string Text, bool IsDiffLine, int CutCharacters = 0);

/// <summary>
/// The opened Stages row (feature 0018, AC-6; RunView, StagesDetails): "STEP n · ROUND r" over its name, then the Result
/// tab (the returned fields as the returned block draws them, the raw JSON beside, What happened next under the fields),
/// What it was given, Tool calls and Conversation. Updated in place as the step runs.
/// </summary>
public sealed partial class StageDetailViewModel : ObservableObject
{
    private readonly Func<ThreadItem, IEnumerable<TranscriptRow>> _rowsFor;
    private readonly Action<string>? _openPath;
    private readonly ItemRows _toolItems;
    private readonly ItemRows _conversationItems;

    /// <param name="rowsFor">The transcript's rows for an item, so the tabs draw tools and messages as the thread does.</param>
    /// <param name="openPath">Opens a Result path in the file view (AC-7).</param>
    public StageDetailViewModel(StageDetail detail, Func<ThreadItem, IEnumerable<TranscriptRow>> rowsFor, Action<string>? openPath = null)
    {
        _rowsFor = rowsFor;
        _openPath = openPath;
        _toolItems = new ItemRows(ToolRows, rowsFor);
        _conversationItems = new ItemRows(ConversationRows, rowsFor);
        Update(detail);
    }

    public string JsonTitle { get; } = StageSentences.ReturnedJson.ToUpperInvariant();

    public string JsonMatches { get; } = StageSentences.MatchesInterface;

    public string NextTitle { get; } = StageSentences.WhatHappenedNext.ToUpperInvariant();

    /// <summary>DQ-195's line above the text.</summary>
    public string GivenNote { get; } = StageSentences.GivenRebuilt;

    /// <summary>For a step that is sent nothing (a gate, a run step, a report): DQ-183's sentence.</summary>
    public string GivenNothing { get; } = StageSentences.GivenNothing;

    public string NoToolCalls { get; } = StageSentences.NoToolCalls;

    public string NoMessages { get; } = StageSentences.NoMessages;

    /// <summary>The execution's tool calls as the transcript draws them. A later value keeps the rows already drawn.</summary>
    public VirtualRows<TranscriptRow> ToolRows { get; } = new();

    public VirtualRows<TranscriptRow> ConversationRows { get; } = new();

    /// <summary>Raised once after each value is taken, so the view draws once rather than per property.</summary>
    public event Action? Updated;

    /// <summary>The row's key: what the detail stands for.</summary>
    [ObservableProperty]
    public partial string Key { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string StepText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFields))]
    public partial IReadOnlyList<ReturnedFieldRow> Fields { get; private set; } = [];

    public bool HasFields => Fields.Count > 0;

    /// <summary>What the Result tab says for a row that returned nothing: why, when the row says (AC-6).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResultNote))]
    public partial string? ResultNote { get; private set; }

    public bool HasResultNote => ResultNote is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJson))]
    public partial string Json { get; private set; } = string.Empty;

    public bool HasJson => Json.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial StageNext? Next { get; private set; }

    public bool HasNext => Next is not null;

    public string NextCondition => Next?.Condition ?? string.Empty;

    /// <summary>"true" or "false", in Geist Mono (DQ-192): never a value the condition read.</summary>
    public string NextResult => Next is { } next ? (next.Result ? "true" : "false") : string.Empty;

    public string NextSentence => Next?.Sentence ?? string.Empty;

    /// <summary>Said as one: "until reviewer.verdict == "approved", false. The loop went round again: Developer, round 2."</summary>
    public string NextName => Next is null ? string.Empty : $"{NextTitle}: {NextCondition}, {NextResult}. {NextSentence}";

    /// <summary>
    /// What it was given, one row per line, drawn by a virtual list (infosec's final review of 4c, M-3): only the rows in view
    /// have views. Reset only when the text or its diff line changes, so a running step's updates leave it as drawn.
    /// </summary>
    public VirtualRows<GivenLine> GivenRows { get; } = new();

    public bool HasGiven => GivenRows.Count > 0;

    public bool HasNoGiven => !HasGiven;

    [ObservableProperty]
    public partial bool HasToolCalls { get; private set; }

    [ObservableProperty]
    public partial bool HasConversation { get; private set; }

    /// <summary>Takes the row's latest value. Another row's value starts its rows again.</summary>
    public void Update(StageDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        if (detail.Row.Key != Key)
        {
            _toolItems.Clear();
            _conversationItems.Clear();
        }

        Key = detail.Row.Key;
        StepText = StageSentences.StepLine(detail.Row);
        Name = detail.Row.Name;
        Fields = detail.Result is { } result ? [.. result.Fields.Select(field => new ReturnedFieldRow(field, _openPath))] : [];
        ResultNote = Fields.Count > 0 ? null : StageSentences.ResultNote(detail.Row);
        // Feature 0022, AC-8: beside the fields there is no toggle back to them, so a string with line ends is drawn as its lines.
        Json = detail.Result is { } returned ? (returned.JsonLines.Length > 0 ? returned.JsonLines : returned.Json) : string.Empty;
        Next = detail.Next;
        OnPropertyChanged(nameof(NextCondition));
        OnPropertyChanged(nameof(NextResult));
        OnPropertyChanged(nameof(NextSentence));
        OnPropertyChanged(nameof(NextName));
        FollowGiven(detail.Given, detail.DiffLine);
        int kept = _toolItems.Follow(detail.ToolCalls);
        Regroup(ToolRows, kept);
        _conversationItems.Follow(detail.Conversation);
        HasToolCalls = ToolRows.Count > 0;
        HasConversation = ConversationRows.Count > 0;
        Updated?.Invoke();
    }

    private string? _given;
    private string? _givenDiffLine;

    private void FollowGiven(string? given, string? diffLine)
    {
        if (string.Equals(given, _given, StringComparison.Ordinal) && string.Equals(diffLine, _givenDiffLine, StringComparison.Ordinal))
        {
            return;
        }

        _given = given;
        _givenDiffLine = diffLine;
        bool had = HasGiven;
        GivenRows.Reset(given is null ? [] : given.Split('\n').Select(line =>
        {
            (string text, int cut) = FileViewSentences.Cut(line);
            return new GivenLine(text, diffLine is not null && line == diffLine, cut);
        }));
        if (had != HasGiven)
        {
            OnPropertyChanged(nameof(HasGiven));
            OnPropertyChanged(nameof(HasNoGiven));
        }
    }

    // Calls side by side are one box, as the transcript draws them (feature 0002). Set in place on the rows drawn; a row
    // already drawn whose place in its group changed is measured again, as its height follows its place (ToolRows).
    // The rows after `kept` are new and measured anyway.
    private static void Regroup(VirtualRows<TranscriptRow> rows, int kept)
    {
        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index] is not ToolCallRow call)
            {
                continue;
            }

            bool afterCall = index > 0 && rows[index - 1] is ToolCallRow;
            bool beforeCall = index < rows.Count - 1 && rows[index + 1] is ToolCallRow;
            GroupPosition position = (afterCall, beforeCall) switch
            {
                (false, false) => GroupPosition.Only,
                (false, true) => GroupPosition.First,
                (true, true) => GroupPosition.Middle,
                _ => GroupPosition.Last,
            };
            if (call.Position == position)
            {
                continue;
            }

            call.Position = position;
            if (index < kept)
            {
                rows.Invalidate(index);
            }
        }
    }

    /// <summary>
    /// A list's items and the rows drawn for each. A later value keeps the rows of every item before the first that
    /// changed, and replaces only from there: a step that runs on adds rows at the end, and the list keeps its scroll.
    /// </summary>
    private sealed class ItemRows(VirtualRows<TranscriptRow> rows, Func<ThreadItem, IEnumerable<TranscriptRow>> rowsFor)
    {
        private readonly List<ThreadItem> _items = [];
        private readonly List<int> _counts = [];

        public void Clear()
        {
            _items.Clear();
            _counts.Clear();
            rows.Reset([]);
        }

        // Returns how many rows were kept as they were drawn.
        public int Follow(IReadOnlyList<ThreadItem> items)
        {
            int same = 0;
            while (same < _items.Count && same < items.Count && Same(_items[same], items[same]))
            {
                same++;
            }

            if (same < _items.Count)
            {
                int keep = _counts.Take(same).Sum();
                rows.RemoveRange(keep, rows.Count - keep);
                _items.RemoveRange(same, _items.Count - same);
                _counts.RemoveRange(same, _counts.Count - same);
            }

            List<TranscriptRow> added = [];
            foreach (ThreadItem item in items.Skip(same))
            {
                TranscriptRow[] drawn = [.. rowsFor(item)];
                _items.Add(item);
                _counts.Add(drawn.Length);
                added.AddRange(drawn);
            }

            int kept = rows.Count;
            if (added.Count > 0)
            {
                rows.AddRange(added);
            }

            // Feature 0022, AC-3: a command row that opens, or whose live lines grow, is taller; the list measures it again.
            foreach (ToolCallRow call in added.OfType<ToolCallRow>())
            {
                call.PropertyChanged += (_, args) =>
                {
                    int index = args.PropertyName is nameof(ToolCallRow.OutputHeight) or nameof(ToolCallRow.TailHeight) ? IndexOf(call) : -1;
                    if (index >= 0)
                    {
                        rows.Invalidate(index);
                    }
                };
            }

            return kept;
        }

        private int IndexOf(TranscriptRow row)
        {
            for (int index = 0; index < rows.Count; index++)
            {
                if (ReferenceEquals(rows[index], row))
                {
                    return index;
                }
            }

            return -1;
        }

        // Each value is a new projection: a message's blocks are new lists with the same contents, so they compare by value.
        private static bool Same(ThreadItem before, ThreadItem after) => (before, after) switch
        {
            (AgentMessageItem was, AgentMessageItem now) => was.Seq == now.Seq && was.IsStreaming == now.IsStreaming
                && was.WasInterrupted == now.WasInterrupted && was.Model == now.Model && was.Blocks.Count == now.Blocks.Count
                && was.Blocks.Zip(now.Blocks).All(pair => SameBlock(pair.First, pair.Second)),
            _ => Equals(before, after),
        };

        private static bool SameBlock(TextBlock was, TextBlock now) =>
            was.Kind == now.Kind && was.Level == now.Level && was.Marker == now.Marker && was.IsClosed == now.IsClosed
            && was.IsDone == now.IsDone && was.Within.SequenceEqual(now.Within)
            && was.Spans.SequenceEqual(now.Spans); // A table's one span is its source, so its cells need no comparing.
    }
}
