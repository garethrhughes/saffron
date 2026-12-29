using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// One row of what a step was given: DQ-195's diff line is drawn in the secondary ink where the diff went. A line over the
/// file view's bound is cut there with its marker (infosec's final review of 4c, M-3).
/// </summary>
public sealed class GivenLine(string text, bool isDiffLine, int cutCharacters = 0) : TextRow
{
    public string Text { get; } = text;

    public bool IsDiffLine { get; } = isDiffLine;

    public int CutCharacters { get; } = cutCharacters;

    internal override bool HasText => true;

    internal override RowText? TextAt(double width) => LineTexts.Of(Text);

    /// <summary>Never its text: a log must not hold it.</summary>
    public override string ToString() => nameof(GivenLine);
}

/// <summary>
/// The opened Stages row (feature 0018, AC-6; RunView, StagesDetails): "STEP n · ROUND r" over its name, then the Result
/// tab (the returned fields as the returned block draws them, the raw JSON beside, What happened next under the fields),
/// What it was given, Tool calls and Conversation. Updated in place as the step runs.
/// </summary>
public sealed partial class StageDetailViewModel : ObservableObject, IDisposable
{
    private readonly Func<ThreadItem, IEnumerable<TranscriptRow>> _rowsFor;
    private readonly Action<string, FileViewReason>? _openPath;
    private readonly ItemRows _toolItems;
    private readonly ItemRows _conversationItems;
    private readonly JoinedRows _givenReading;
    private readonly Dictionary<StageTab, SelectablePlace> _places = [];

    /// <param name="rowsFor">The transcript's rows for an item, so the tabs draw tools and messages as the thread does.</param>
    /// <param name="openPath">Opens a Result path in the file view (AC-7).</param>
    /// <param name="placeFor">Makes a tab a place with a selection of its own (feature 0048, AC-19).</param>
    internal StageDetailViewModel(
        StageDetail detail, Func<ThreadItem, IEnumerable<TranscriptRow>> rowsFor, Action<string, FileViewReason>? openPath = null, Func<IVirtualListSource, SelectablePlace>? placeFor = null)
    {
        _givenReading = new JoinedRows(WordsRow.Only(GivenWords), GivenRows);
        if (placeFor is not null)
        {
            _places = new Dictionary<StageTab, SelectablePlace>
            {
                [StageTab.Result] = placeFor(WordsRow.Only(ResultWords)),
                [StageTab.Given] = placeFor(_givenReading),
                [StageTab.ToolCalls] = placeFor(ToolRows),
                [StageTab.Conversation] = placeFor(ConversationRows),
            };
        }

        _rowsFor = rowsFor;
        _openPath = openPath;
        _toolItems = new ItemRows(ToolRows, rowsFor);
        _conversationItems = new ItemRows(ConversationRows, rowsFor);
        Update(detail);
    }

    // The parts of the Result tab after its fields (feature 0048, AC-18).
    internal const int NotePart = ReturnedTexts.Most;
    internal const int NextTitlePart = NotePart + 1;
    internal const int NextPart = NotePart + 2;
    internal const int JsonTitlePart = NotePart + 3;
    internal const int JsonMatchesPart = NotePart + 4;
    internal const int JsonPart = NotePart + 5;

    /// <summary>What the Result tab says, as its view draws it.</summary>
    internal WordsRow ResultWords { get; } = new();

    /// <summary>The sentence over what the step was given, or that it was given nothing.</summary>
    internal WordsRow GivenWords { get; } = new();

    /// <summary>A tab as a place whose text can be selected; null where nothing can.</summary>
    internal SelectablePlace? PlaceOf(StageTab tab) => _places.GetValueOrDefault(tab);

    /// <summary>The parts of <see cref="GivenWords"/>.</summary>
    internal const int GivenNotePart = 0;

    /// <inheritdoc cref="GivenNotePart"/>
    internal const int GivenNothingPart = 1;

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
    public VirtualRows<TranscriptRow> ToolRows { get; } = ToolRuns.Follow(new());

    public VirtualRows<TranscriptRow> ConversationRows { get; } = ToolRuns.Follow(new());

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

    /// <summary>What looks like a code in the JSON is one of Saffron's (AC-14).</summary>
    private bool ResultMayHoldCodes { get; set; }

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
        Fields = detail.Result is { } result ? ReturnedFieldRow.OfResult(result.Fields, _openPath) : [];
        ResultNote = Fields.Count > 0 ? null : StageSentences.ResultNote(detail.Row);
        // Feature 0022, AC-8: beside the fields there is no toggle back to them, so a string with line ends is drawn as its lines.
        Json = detail.Result is { } returned ? (returned.JsonLines.Length > 0 ? returned.JsonLines : returned.Json) : string.Empty;
        ResultMayHoldCodes = detail.Result?.MayHoldCodes ?? false;
        Next = detail.Next;
        OnPropertyChanged(nameof(NextCondition));
        OnPropertyChanged(nameof(NextResult));
        OnPropertyChanged(nameof(NextSentence));
        OnPropertyChanged(nameof(NextName));
        FollowGiven(detail.Given, detail.DiffLine);
        _toolItems.Follow(detail.ToolCalls);
        _conversationItems.Follow(detail.Conversation);
        HasToolCalls = ToolRows.Count > 0;
        HasConversation = ConversationRows.Count > 0;
        ResultWords.Say(ResultAt);
        GivenWords.Say([HasGiven ? new RowPart(GivenNotePart, GivenNote) : new RowPart(GivenNothingPart, GivenNothing)]);
        Updated?.Invoke();
    }

    /// <summary>The Result tab in a page so wide: the fields, why there are none, what happened next, and the JSON beside them.</summary>
    private RowText ResultAt(double width)
    {
        double page = width - Metrics.Stages.BodyPadding.HorizontalThickness;
        double fields = width <= 0 ? 0 : HasJson ? Metrics.Stages.ResultColumns(page).Left : page;
        (IReadOnlyList<ReturnedFieldRow> rows, string? note, string json) = (Fields, ResultNote, Json);
        (string condition, string result, string sentence) = (NextCondition, NextResult, NextSentence);
        bool hasNext = HasNext, mayHoldCodes = ResultMayHoldCodes;
        return new RowText(RowShape.Block, () =>
        {
            SaidParts parts = new();
            ReturnedTexts.Add(parts, rows, first: 0, fields);
            parts.Add(NotePart, note);
            if (hasNext)
            {
                parts.Add(NextTitlePart, NextTitle).Add(new RowPart(NextPart, NextWords(condition, result, sentence), "\n") { Literals = [new(0, condition.Length), new(condition.Length + 1, result.Length)] });
            }

            if (json.Length > 0)
            {
                parts.Add(JsonTitlePart, JsonTitle).AddBeside(JsonMatchesPart, JsonMatches)
                    .Add(new RowPart(JsonPart, json, "\n") { IsLiteral = true, HasLines = true, IsCode = true, MayHoldCodes = mayHoldCodes });
            }

            return parts.All;
        });
    }

    /// <summary>What happened next, on one line, as it is drawn.</summary>
    internal static string NextWords(string condition, string result, string sentence) => condition + " " + result + StageSentences.ResultSeparator + sentence;

    /// <summary>The detail isn't shown any more.</summary>
    public void Dispose()
    {
        foreach (SelectablePlace place in _places.Values)
        {
            place.Selection.Dispose();
        }

        _givenReading.Dispose();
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

        public void Follow(IReadOnlyList<ThreadItem> items)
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
