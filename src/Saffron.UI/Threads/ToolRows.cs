using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>Where a tool row sits in the box it shares with its neighbours (feature 0002, section 6.2).</summary>
public enum GroupPosition
{
    /// <summary>A call with no call beside it: the whole box.</summary>
    Only,

    /// <summary>The box's top edge.</summary>
    First,

    /// <summary>Neither edge.</summary>
    Middle,

    /// <summary>The box's bottom edge.</summary>
    Last,
}

/// <summary>The mark before a tool row's status word (States): the working dot while it runs, the needs-you diamond while it waits.</summary>
public enum ToolStatusMark { None, Working, NeedsYou }

/// <summary>One line of a command's opened output (feature 0022, AC-3); a note ("No output yet") in the secondary ink.</summary>
public sealed record OutputLine(string Text, bool IsNote = false)
{
    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(OutputLine);
}

/// <summary>What an opened row shows: a command's lines, or for a call of a connection's tool what the agent gave it and what came back, each a text in a box of its own.</summary>
public sealed record OpenedOutput(OutputLine[] Lines)
{
    public MarkedText? Input { get; init; }

    public MarkedText? Result { get; init; }

    /// <summary>Not all of the output was kept.</summary>
    public bool IsCut { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold the output.</summary>
    public override string ToString() => nameof(OpenedOutput);
}

/// <summary>
/// Reads a finished command's kept output, and lays out its lines, off the UI thread, then hands them to
/// <paramref name="show"/> on it (feature 0022, AC-3; review of c90393f, m4).
/// </summary>
public delegate void ToolOutputReader(long callSeq, Action<OpenedOutput> show);

/// <summary>
/// One tool call: a fixed-height row of the box its consecutive calls share (feature 0002, section 6.2). Its
/// height is known without measuring: 20 a line, plus the box's border and padding at the top of the first
/// row and the bottom of the last, and the 3 between rows on every other. The thread view model sets
/// <see cref="Position"/> from the row's neighbours.
/// </summary>
public sealed partial class ToolCallRow : TranscriptRow
{
    /// <summary>A command row's tail is at most this many lines (D-17).</summary>
    public const int MaxCommandTailLines = 2;

    private readonly ToolOutputReader? _readOutput;
    private readonly Action<TranscriptRow>? _measureAgain;

    /// <summary>A running command's output so far, cleaned in Core (AC-1); dropped when the call ends (AC-2).</summary>
    private string? _live;

    /// <summary>Its last two lines as the engine worked them out, cut (review of c90393f, m4; infosec L-2).</summary>
    private string? _liveTail;

    /// <summary>Whether the opened output shows the live text, which follows by changes, or the kept output, set whole.</summary>
    private bool _showsLive;

    /// <summary>How many characters the command had written when the live rows were last changed; null when not known.</summary>
    private long? _rowsAppended;

    /// <summary>How many it has written by the live text held now.</summary>
    private long? _liveAppended;

    private bool _isLiveCut;

    /// <summary>A finished command's kept output once read: read once, however often the row opens.</summary>
    private OpenedOutput? _kept;
    private bool _reading;
    private int _longestLine;

    /// <param name="readOutput">Reads a finished command's kept output when its row opens (feature 0022, AC-3).</param>
    /// <param name="measureAgain">Told when the row's height changed by itself (it opened, or its output grew).</param>
    public ToolCallRow(ToolCallItem item, GroupPosition position, ToolOutputReader? readOutput = null, Action<TranscriptRow>? measureAgain = null, Action<long, CommandRun>? openInTerminal = null)
        : base(item.Seq)
    {
        _readOutput = readOutput;
        _measureAgain = measureAgain;
        ToggleCommand = new RelayCommand(Toggle, () => CanOpen);
        OpenInTerminalCommand = new RelayCommand(() =>
        {
            if (Run is { } run)
            {
                openInTerminal?.Invoke(Seq, run);
            }
        });
        _offersTerminal = openInTerminal is not null;
        Run = item.Run;

        // A connection's tool goes by the name Saffron offers it under, which is no name to read; the target has both of its own.
        Tool = item.Kind == ToolKind.Connection ? RunSentences.ConnectionRowName : item.Tool;
        Kind = item.Kind;
        Target = item.Target;
        FileCheck = item.FileCheck;
        CallEnd = item.CallEnd;
        Status = item.Status;
        Tail = item.Tail;
        Opened = item.Opened;
        Why = item.Why;
        Note = item.Note;
        Covered = item.Covered;
        Answer = item.Checker;
        Decision = item.Decision;
        Network = item.Network;
        Registries = item.Registries;
        CommandOrigin = item.CommandOrigin;
        CommandName = item.CommandName;
        Search = item.Search;
        Position = position;
    }

    private readonly bool _offersTerminal;

    /// <summary>Feature 0044: for a command, how it was run; null for any other call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersTerminal), nameof(TerminalWidth), nameof(KeepsTerminal))]
    public partial CommandRun? Run { get; private set; }

    /// <summary>"open in terminal" before the status word (AC-7; ToolRows, DQ-394): once the command has begun.</summary>
    public bool OffersTerminal => _offersTerminal && Run is { State: not CommandState.NotStarted };

    /// <summary>The words' width, as <see cref="StatusWidth"/> is reckoned; 0 without them.</summary>
    public double TerminalWidth => !OffersTerminal ? 0
        : Math.Ceiling(TerminalText.Length * Metrics.ToolBox.StatusFontSize * Metrics.ToolBox.MonoAdvanceEm) + 1;

    public const string TerminalText = Terminal.TerminalSentences.OpenInTerminal;

    /// <summary>It always shows, and has room of its own: on a command that runs or failed. On the others it shows under the pointer or the focus, over the command's end.</summary>
    public bool KeepsTerminal => OffersTerminal && Status is (ToolCallStatus.Running or ToolCallStatus.Failed);

    public string TerminalName => $"{Target}, {Terminal.TerminalSentences.OpenInTerminal}";

    public IRelayCommand OpenInTerminalCommand { get; }

    public string Tool { get; }

    /// <summary>The name as its column draws it.</summary>
    public string ShownTool => CodedText.Cut(Tool, Metrics.ToolBox.LongestName);

    /// <summary>The name's column, as <see cref="StatusWidth"/> is reckoned: the frames', or as wide as a longer name. The label cuts one whose characters are wider than Geist Mono's, so none runs over the target.</summary>
    public double NameWidth => Math.Max(Metrics.ToolBox.NameColumn, Math.Ceiling(ShownTool.Length * Metrics.ToolBox.TargetFontSize * Metrics.ToolBox.MonoAdvanceEm) + 1);

    public ToolKind Kind { get; }

    public string Target { get; }

    /// <summary>Feature 0047, DQ-276: a search, in its two parts, the second empty without a filter; null for any other call.</summary>
    public SearchShown? Search { get; }

    /// <summary>The target in the row's words: for a search, " · not in .git" where Saffron left git folders out. The filter as it was sent stays in the tooltip and the name.</summary>
    public string ShownTarget => Search is { } search ? search.Pattern + search.Filter + (search.LeavesGitOut ? RunSentences.NotInGit : string.Empty) : Target;

    /// <summary>Feature 0024, AC-6: the run had the network, which the user allowed; the row shows a label beside the command.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetworkWidth), nameof(AccessibleName))]
    public partial bool Network { get; private set; }

    /// <summary>
    /// Feature 0024, AC-6 (CommandRows, DQ-231): the "network" pill's width after the gap the row's columns keep; 0 without it. The target gives way.
    /// </summary>
    public double NetworkWidth => !Network ? 0 : Metrics.ToolBox.ColumnGap + Metrics.ToolBox.PillWidth;

    /// <summary>Feature 0025, AC-10: the registries the run's proxy reached and refused; null when it had none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RegistryLines), nameof(UnderHeight), nameof(Height), nameof(AccessibleName))]
    public partial RegistryUse? Registries { get; private set; }

    /// <summary>
    /// Feature 0025, AC-10 (CommandRows, DQ-233): "Reached: …" and "Refused: …" under the row, each only when it names a host.
    /// </summary>
    public IReadOnlyList<string> RegistryLines => Registries is not RegistryUse use ? []
        : [.. new[]
        {
            use.Reached.Count == 0 ? null : RunSentences.RegistryLine(RunSentences.RegistriesReached, use.Reached, use.ReachedMore),
            use.Refused.Count == 0 ? null : RunSentences.RegistryLine(RunSentences.RegistriesRefused, use.Refused, use.RefusedMore),
        }.OfType<string>()];

    /// <summary>Feature 0034, AC-9: for a workflow's run of a project command, where it came from; null otherwise.</summary>
    public ProjectCommandOrigin? CommandOrigin { get; }

    /// <summary>The name it goes by in the project; null in a row from before names were kept.</summary>
    public string? CommandName { get; }

    /// <summary>Feature 0034, AC-9 (CommandCards, DQ-238): "test · Detected by Saffron", first under the row; empty without a source.</summary>
    public string SourceLine => CommandOrigin is ProjectCommandOrigin origin ? RunSentences.CommandSource(origin, CommandName) : string.Empty;

    /// <summary>
    /// The block under the line: the gap between lines, then a tail line for the source and each registry line; none
    /// without them.
    /// </summary>
    public double UnderHeight
    {
        get
        {
            int lines = (SourceLine.Length > 0 ? 1 : 0) + RegistryLines.Count;
            return lines == 0 ? 0 : Metrics.ToolBox.Gap + (lines * Metrics.ToolBox.TailLineHeight);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusColourRole), nameof(StatusMark), nameof(StatusWidth), nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(Height), nameof(AccessibleName), nameof(FollowsOutputEnd))]
    public partial ToolCallStatus Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(Height), nameof(AccessibleName))]
    public partial string? Tail { get; private set; }

    /// <summary>Feature 0047, D-2: what Saffron itself says of a command it didn't run, or whose end it couldn't read, in place of a tail; null for any other call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusColourRole), nameof(StatusWidth), nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(Height), nameof(AccessibleName), nameof(IsMeasured), nameof(WhyFirst), nameof(WhySecond))]
    public partial WhyLines? Why { get; private set; }

    /// <summary>Feature 0051, AC-26: what Saffron adds under the command's own last lines, whole: it wraps and is never cut. Null for any other call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoteHeight), nameof(Height), nameof(AccessibleName), nameof(IsMeasured))]
    public partial string? Note { get; private set; }

    /// <summary>The least height of the note: it wraps, and the view has the rest (<see cref="IsMeasured"/>).</summary>
    public double NoteHeight => Note is null ? 0 : Metrics.ToolBox.Gap + Metrics.ToolBox.WhyLineHeight;

    /// <summary>Feature 0051, AC-20: what a check of several projects covered and what it didn't, whole; null for any other call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoveredText), nameof(NotCoveredText), nameof(CoveredHeight), nameof(Height), nameof(AccessibleName), nameof(IsMeasured))]
    public partial CheckCovered? Covered { get; private set; }

    public string CoveredText => Covered is null ? string.Empty : string.Join('\n', Covered.Lines);

    public string NotCoveredText => Covered is null ? string.Empty : string.Join('\n', Covered.NotLines);

    /// <summary>The least height of those: they wrap, and the view has the rest (<see cref="IsMeasured"/>).</summary>
    public double CoveredHeight => Covered is not { Lines.Count: var ran, NotLines.Count: var not } || ran + not == 0 ? 0 : Metrics.ToolBox.Gap + ((ran + not) * Metrics.ToolBox.WhyLineHeight);

    /// <summary>What the opened row says in its place; null for a row from before it was kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpenReason), nameof(OpenApart))]
    public partial WhyOpened? Opened { get; private set; }

    /// <summary>Feature 0046, AC-13 and AC-17: what the model that answers for the user does, or did, with the command; null when it wasn't asked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusWidth), nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(AnswerLine), nameof(AnswerSites), nameof(AnswerHeight), nameof(Height), nameof(AccessibleName), nameof(IsMeasured))]
    public partial CheckerNote? Answer { get; private set; }

    /// <summary>"Allowed for you: …" or "Refused for you: …", whole: it wraps and is never cut. Empty while it decides.</summary>
    public string AnswerLine => AnswerSentences.RowLine(Answer);

    /// <summary>The sites the command was let through to; empty for one without the network.</summary>
    public string AnswerSites => AnswerSentences.RowSites(Answer);

    /// <summary>The least height of what is said of the answer: it wraps, and the view has the rest (<see cref="IsMeasured"/>).</summary>
    public double AnswerHeight => AnswerLine.Length == 0 ? 0 : Metrics.ToolBox.Gap + ((AnswerSites.Length > 0 ? 2 : 1) * Metrics.ToolBox.WhyLineHeight);

    /// <summary>The two lines, which go while the row is open to all of it (DQ-534).</summary>
    private WhyLines? ShownWhy => OpenReason is null ? Why : null;

    /// <summary>What is in the way, whole: it wraps and is never cut.</summary>
    public string WhyFirst => ShownWhy?.First ?? string.Empty;

    /// <summary>What to do about it, or where it is; empty when there is nothing. A long path in it is cut: all of it is in the opened row.</summary>
    public string WhySecond => ShownWhy?.Second is { } second ? CodedText.Cut(second, Metrics.ToolBox.LongestWhy) : string.Empty;

    /// <summary>DQ-270: it ran, and nobody can say how it ended.</summary>
    private bool IsUnknown => Run?.State == CommandState.Unknown;

    /// <summary>Saffron didn't run it, for a reason of its own.</summary>
    private bool WasRefused => Why is not null && !IsUnknown && Status is ToolCallStatus.Failed or ToolCallStatus.Refused;

    /// <summary>Who decided the call (DQ-41): it leads the status word.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusWidth), nameof(AllowedBy), nameof(AccessibleName))]
    public partial ToolCallDecision Decision { get; private set; }

    /// <summary>Feature 0038, AC-10: what a finished check of one of Saffron's own files found; none for any other call.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusColourRole), nameof(StatusWidth), nameof(AccessibleName))]
    public partial FileCheckResult FileCheck { get; private set; }

    /// <summary>For a call of a connection's tool that was sent, where it was broken off.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusColourRole), nameof(StatusWidth), nameof(TailColourRole), nameof(AccessibleName))]
    public partial ConnectionCallEnd CallEnd { get; private set; }

    /// <summary>Puts what a box shows on the clipboard; null without one.</summary>
    internal Action<string>? CopyText { get; init; }

    /// <summary>What was given and what came back, once read (feature 0047, item 7); null for a command, while it is closed, and before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(OutputHeight), nameof(Height), nameof(IsMeasured))]
    public partial OpenedOutput? Boxes { get; private set; }

    /// <summary>Who let a connection's call through, said over its boxes whatever came of it; empty when that isn't known.</summary>
    public string AllowedBy => Kind == ToolKind.Connection ? RunSentences.ConnectionCallAllowedBy(Decision) : string.Empty;

    /// <summary>What was given and what came back are shown under the row.</summary>
    public bool HasBoxes => IsOpen && Boxes is not null;

    /// <summary>The row is as high as its view: its boxes, or what Saffron says in it, hold texts that wrap.</summary>
    public bool IsMeasured => HasBoxes || Why is not null || Note is not null || CoveredHeight > 0 || AnswerLine.Length > 0 || OpenReason is not null;

    /// <summary>What the agent was told of a command Saffron didn't run, whole, while the row is open (CommandRows, DQ-228); all that was said of it in a row from before that was kept apart; null otherwise.</summary>
    public string? OpenReason => IsOpen && Reason is { } said ? Opened?.Told ?? said : null;

    /// <summary>Under it, what of the two lines and of the refusal isn't in that text, the user's alone (DQ-534); null when there is nothing.</summary>
    public string? OpenApart => OpenReason is not { } told ? null
        : Opened is { } opened ? opened.Apart
        : string.Join('\n', new[] { Why?.First, Why?.Second }.OfType<string>().Where(line => !told.Contains(line, StringComparison.Ordinal))) is { Length: > 0 } left ? left
        : null;

    /// <summary>The foot of the opened output's box, outside what scrolls, so that no output can pass for it (DQ-226): the end of the output wasn't kept.</summary>
    public bool HasFoot => ShowsLines && !FollowsOutputEnd && _kept is { IsCut: true };

    /// <summary>Whether the command's output is shown under the row (feature 0022, AC-3). Per row, not stored.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail), nameof(TailLines), nameof(TailText), nameof(Lines), nameof(TailHeight), nameof(OutputHeight), nameof(Height), nameof(AccessibleName), nameof(IsMeasured), nameof(OpenReason), nameof(OpenApart), nameof(WhyFirst), nameof(WhySecond))]
    public partial bool IsOpen { get; private set; }

    /// <summary>
    /// A command row opens to show its output; a file call's does not (AC-6), nor a command that never ran, refused or denied
    /// (review of c90393f), unless Saffron says why: then it opens to all of that (CommandRows, DQ-228; issue #31). A call of a connection's tool
    /// opens once it is over, however it went, to show its input and what came back (feature 0039, AC-19).
    /// </summary>
    public bool CanOpen => Kind switch
    {
        ToolKind.Command => Status is not (ToolCallStatus.Refused or ToolCallStatus.Denied) || Reason is not null,
        ToolKind.Connection => Status is not (ToolCallStatus.Running or ToolCallStatus.WaitingForYou),
        _ => false,
    };

    /// <summary>
    /// All that Saffron says of a command it didn't run, with what only the user is told; null for one that ran. The opened row shows it: its kept output is only what the
    /// agent was told. A row from before feature 0047 has it when it is more than the two lines it draws (issue #31), which no command that ran has.
    /// </summary>
    private string? Reason => Kind == ToolKind.Command && Status is ToolCallStatus.Failed or ToolCallStatus.Refused or ToolCallStatus.Denied && !IsUnknown
        && Tail is { Length: > 0 } tail && (Why is not null || tail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length > MaxCommandTailLines)
            ? tail
            : null;

    /// <summary>The opened box's name in the accessible tree: the command's output, or why it was not run.</summary>
    public string OutputDescription => Kind == ToolKind.Connection ? RunSentences.InputAndResultOf(Target) : Reason is null ? RunSentences.OutputOf(Target) : RunSentences.WhyNotRun(Target);

    /// <summary>Opens or closes the output: a press, or Enter or Space on the focused row (AC-3).</summary>
    public IRelayCommand ToggleCommand { get; }

    /// <summary>The opened output's lines, drawn by a virtual list of its own: a large output is never one label (AC-3).</summary>
    public VirtualRows<OutputLine> OutputRows { get; } = new();

    /// <summary>A running command's opened output keeps its end in view until the user scrolls up; a finished one is read from its top.</summary>
    public bool FollowsOutputEnd => Status is ToolCallStatus.Running or ToolCallStatus.WaitingForYou;

    /// <summary>How wide the opened output's lines are, so it scrolls sideways to the end of the longest.</summary>
    public double OutputContentWidth => Math.Ceiling(_longestLine * Metrics.ToolBox.StatusFontSize * Metrics.ToolBox.MonoAdvanceEm) + (2 * Metrics.ToolBox.OutputPaddingHorizontal);

    /// <summary>The opened output's block: the 3 between, 4, then its box, at most 320 high with its foot, and 6 (DQ-226); nothing while closed.</summary>
    public double OutputHeight => !ShowsLines ? 0
        : Metrics.ToolBox.Gap + Metrics.ToolBox.OutputMarginTop + Metrics.ToolBox.OutputMarginBottom + Math.Min(
            Metrics.ToolBox.OutputMaxHeight,
            (2 * (Metrics.ToolBox.OutputBorder + Metrics.ToolBox.OutputPaddingVertical)) + (OutputRows.Count * Metrics.ToolBox.TailLineHeight) + (HasFoot ? Metrics.ToolBox.OutputFootHeight : 0));

    /// <summary>
    /// Feature 0022, AC-7: the status column's width, from the word's characters in Geist Mono (every glyph 0.6 em) and the
    /// mark before it, plus 1 for rounding. The target column gives way to it, so the word is never cut.
    /// </summary>
    public double StatusWidth => StatusMark switch
    {
        ToolStatusMark.Working => Metrics.ToolBox.WorkingDot + Metrics.ToolBox.StatusMarkGap,
        ToolStatusMark.NeedsYou => Metrics.ToolBox.WaitingDiamond + Metrics.ToolBox.StatusMarkGap,
        _ => 0,
    } + Math.Ceiling(StatusText.Length * Metrics.ToolBox.StatusFontSize * Metrics.ToolBox.MonoAdvanceEm) + 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Top), nameof(Bottom), nameof(Height))]
    public partial GroupPosition Position { get; set; }

    /// <summary>
    /// The word at the right (DQ-34), led by who decided (DQ-41): "done", "allowed once · done", "denied by you",
    /// "refused", "waiting for you".
    /// </summary>
    public string StatusText => Kind == ToolKind.Connection ? RunSentences.ConnectionCallStatus(Status, Decision, CallEnd)
        : IsUnknown && Status is ToolCallStatus.Succeeded or ToolCallStatus.Failed ? RunSentences.StatusUnknown(Decision)
        : WasRefused || Answer is { Decision: CheckerDecision.Refused } ? RunSentences.ToolStatus(ToolCallStatus.Refused)
        : Answer is { Decision: CheckerDecision.Deciding } && Status == ToolCallStatus.Running ? AnswerSentences.Deciding
        : RunSentences.ToolStatus(Status, Decision, FileCheck);

    /// <summary>The status word's colour role (DQ-34): done ok, failed danger, interrupted secondary, the rest warn, a checked file that doesn't load too (feature 0038, DQ-283).</summary>
    public string StatusColourRole => Status switch
    {
        _ when CallEnd != ConnectionCallEnd.None => "Color.Warn",
        _ when IsUnknown || WasRefused => "Color.Warn",
        ToolCallStatus.Succeeded when Kind == ToolKind.Connection => "Color.TextSecondary",
        ToolCallStatus.Succeeded when FileCheck == FileCheckResult.DoesNotLoad => "Color.Warn",
        ToolCallStatus.Succeeded => "Color.Ok",
        ToolCallStatus.Failed => "Color.Danger",
        ToolCallStatus.Interrupted => "Color.TextSecondary",
        _ => "Color.Warn",
    };

    /// <summary>The tail's: a call that was cut off may have taken effect, which is to be looked at.</summary>
    public string TailColourRole => CallEnd == ConnectionCallEnd.CutOff ? "Color.Warn" : "Color.TextSecondary";

    /// <summary>The mark drawn before the status word (States; delta 2026-12-07, Transcript).</summary>
    public ToolStatusMark StatusMark => Status switch
    {
        ToolCallStatus.Running => ToolStatusMark.Working,
        ToolCallStatus.WaitingForYou => ToolStatusMark.NeedsYou,
        _ => ToolStatusMark.None,
    };

    /// <summary>The frames draw reads and writes in ok and commands in warn; the kind decides, never the name (D-15).</summary>
    public string NameColourRole => Kind switch
    {
        ToolKind.File or ToolKind.Connection => "Color.Ok",
        ToolKind.Command => "Color.Warn",
        _ => "Color.TextSecondary",
    };

    /// <summary>
    /// A command shows its tail for every outcome once it has one (feature 0003, D-17), and while it runs, its live lines
    /// (feature 0022, AC-1); nothing while it waits. A connection's call does when it did not succeed, cut off too: it may have
    /// taken effect (feature 0039, AC-18). A file call says why only when it failed or was denied (feature 0002, D-13).
    /// </summary>
    /// <remarks>What was refused for the user says so in <see cref="AnswerLine"/>, in the tail's place.</remarks>
    public bool HasTail => TailLines.Count > 0;

    private bool GivesTail => Why is null && Answer is not { Decision: CheckerDecision.Refused } && !string.IsNullOrWhiteSpace(TailSource) && (Kind == ToolKind.Command
        ? Status is not ToolCallStatus.WaitingForYou
        : (Kind == ToolKind.Connection && Status == ToolCallStatus.Interrupted) || Status is ToolCallStatus.Failed or ToolCallStatus.Denied or ToolCallStatus.Refused);

    /// <summary>What the tail is drawn from: a running command's live text, else the call's own tail.</summary>
    private string? TailSource => Kind == ToolKind.Command && Status == ToolCallStatus.Running ? _liveTail : Tail;

    /// <summary>
    /// The lines under the target: a command's last two non-empty lines, each on a line of its own (DQ-39); a file
    /// call's lines joined into the one line it has for them.
    /// </summary>
    public IReadOnlyList<string> TailLines
    {
        get
        {
            if (!GivesTail)
            {
                return [];
            }

            string[] lines = TailSource!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string[] shown = Kind is ToolKind.Command or ToolKind.Connection ? lines[^Math.Min(MaxCommandTailLines, lines.Length)..] : [string.Join(' ', lines)];
            return IsOpen && IsUnderIt(shown) ? [] : shown;
        }
    }

    /// <summary>
    /// DQ-462: what is open under the row has these lines, so they are given once. By what they say, not by where they come from: an output can have been kept without its
    /// end, or not at all, and Saffron's own words about a call are in no output.
    /// </summary>
    private bool IsUnderIt(string[] lines)
    {
        if (Kind == ToolKind.Connection)
        {
            // H-S20: of a call that may have taken effect the line stays, whatever the server wrote.
            // Only the very lines that Saffron made of the answer's last ones: its own words can end as an answer does.
            if (Status != ToolCallStatus.Failed || CallEnd != ConnectionCallEnd.None || Boxes?.Result is not { } result || LastOf(result.Text.Split('\n'), line => line) is not { Length: > 0 } said)
            {
                return false;
            }

            Array.Reverse(said);
            said[0] = ConnectionTails.ServerSays + said[0];
            return lines.SequenceEqual(said, StringComparer.Ordinal);
        }

        if (OpenReason is not null)
        {
            return true;
        }

        string[] last = LastOf(OutputRows.Rows, row => row.IsNote ? string.Empty : row.Text);
        return lines.All(line => last.Any(each => each.Contains(line, StringComparison.Ordinal)));
    }

    // The last lines that have anything, as a tail is made. From the end: there can be very many.
    private static string[] LastOf<T>(IReadOnlyList<T> lines, Func<T, string> textOf)
    {
        List<string> last = [];
        for (int index = lines.Count - 1; index >= 0 && last.Count < MaxCommandTailLines; index--)
        {
            if (textOf(lines[index]).Trim() is { Length: > 0 } text)
            {
                last.Add(text);
            }
        }

        return [.. last];
    }

    /// <summary>The tail as drawn, one line per line.</summary>
    public string TailText => string.Join('\n', TailLines);

    public int Lines => 1 + TailLines.Count;

    /// <summary>The space above the first line: the box's top edge, on its first row.</summary>
    public double Top => Position is GroupPosition.Only or GroupPosition.First ? Metrics.ToolBox.Inset : 0;

    /// <summary>The space under the last line: the box's bottom edge and the gap to what comes after it, or the gap to the next row.</summary>
    public double Bottom => Position is GroupPosition.Only or GroupPosition.Last ? Metrics.ToolBox.Inset + Metrics.ToolBox.GapUnder : Metrics.ToolBox.Gap;

    /// <summary>
    /// The tail's block under the line (States, DQ-31/39): the 3 between lines, 1 above, its lines, 4 under; none without a tail. What Saffron says in its place wraps, so
    /// this is only its least height, and the view has the rest (<see cref="IsMeasured"/>).
    /// </summary>
    public double TailHeight => ShownWhy is not null ? Metrics.ToolBox.Gap + ((WhySecond.Length > 0 ? 2 : 1) * Metrics.ToolBox.WhyLineHeight)
        : TailLines.Count == 0 ? 0
        : Metrics.ToolBox.Gap + Metrics.ToolBox.TailMarginTop + (TailLines.Count * Metrics.ToolBox.TailLineHeight) + Metrics.ToolBox.TailMarginBottom;

    /// <summary>What the transcript gives this row, in full. Never measured from the text, unless it <see cref="IsMeasured"/>.</summary>
    public double Height => Top + Metrics.ToolBox.LineHeight + AnswerHeight + TailHeight + NoteHeight + CoveredHeight + UnderHeight + OutputHeight + Bottom;

    /// <summary>"{tool} {target}, {status}", for example "Edit notes.md, denied" (section 6.2); ", output shown" while open (AC-4), or ", reason shown" (issue #31).</summary>
    public string AccessibleName => (Kind == ToolKind.Connection ? RunSentences.ConnectionRowNamed(Target, Status, Decision, CallEnd) : $"{Tool} {Target}, {StatusText}")
        + (AnswerLine.Length > 0 ? ", " + AnswerLine : string.Empty)
        + (AnswerSites.Length > 0 ? ", " + AnswerSites : string.Empty)
        + (WhyFirst.Length > 0 ? ", " + WhyFirst : string.Empty)
        + (WhySecond.Length > 0 ? " " + WhySecond : string.Empty)
        + (Note is null ? string.Empty : ", " + Note)
        + (CoveredHeight > 0 ? ", " + string.Join(' ', Covered!.Lines.Concat(Covered.NotLines)) : string.Empty)
        + (Network ? ", " + RunSentences.WithTheNetwork : string.Empty)
        + (SourceLine.Length > 0 ? ", " + SourceLine : string.Empty)
        + string.Concat(RegistryLines.Select(line => ", " + line))
        + (!IsOpen ? string.Empty : ", " + (Kind == ToolKind.Connection ? RunSentences.InputAndResultShown : Reason is null ? RunSentences.OutputShown : RunSentences.ReasonShown));

    /// <summary>Takes the call's new status and tail. Returns true when the row's height changed, so it must be measured again.</summary>
    public bool Update(ToolCallItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        double before = Height;
        bool wasRunning = FollowsOutputEnd;

        // Before the status, whose change is what redraws the row.
        FileCheck = item.FileCheck;
        CallEnd = item.CallEnd;
        Run = item.Run;
        Status = item.Status;
        Tail = item.Tail;
        Opened = item.Opened;
        Why = item.Why;
        Note = item.Note;
        Covered = item.Covered;
        Answer = item.Checker;
        Decision = item.Decision;
        Network = item.Network;
        Registries = item.Registries;
        if (Status != ToolCallStatus.Running)
        {
            // AC-2: the live text goes when the call ends.
            _live = null;
            _liveTail = null;
        }

        ToggleCommand.NotifyCanExecuteChanged();
        if (IsOpen && !CanOpen)
        {
            IsOpen = false;
        }
        else if (IsOpen && wasRunning && !FollowsOutputEnd)
        {
            Fill();
        }

        return Height != before;
    }

    /// <summary>
    /// A running command's output so far (feature 0022, AC-1): its last lines become the tail, and an open row shows it all.
    /// Ignored unless the command is running. Returns true when the row's height changed, so it must be measured again.
    /// </summary>
    /// <param name="tail">Its last two lines, worked out by the engine: the row does not split the text for them.</param>
    /// <param name="appended">How many characters it has written in all; bounds the rows looked for at the top (re-check of 476eff0, n3).</param>
    /// <param name="isCut">What it wrote first is no longer held.</param>
    public bool ShowLive(string text, string? tail, long? appended = null, bool isCut = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Kind != ToolKind.Command || Status != ToolCallStatus.Running)
        {
            return false;
        }

        double before = Height;
        _live = text;
        _liveTail = tail;
        _liveAppended = appended;
        _isLiveCut = isCut;
        if (IsOpen)
        {
            ShowLiveLines();
        }

        TailMoved();
        OnPropertyChanged(nameof(Height));
        return Height != before;
    }

    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText? TextAt(double width) => CallTexts.Of(this, width);

    /// <summary>
    /// The number of the first line there is of the opened output, among the row's parts (feature 0048): a line keeps its own while the lines before it are dropped, and
    /// the lines of another text have others.
    /// </summary>
    internal int FirstLinePart { get; private set; } = CallTexts.FirstLine;

    private void Toggle()
    {
        if (!CanOpen)
        {
            return;
        }

        Boxes = null;
        IsOpen = !IsOpen;
        if (IsOpen)
        {
            Fill();
        }

        _measureAgain?.Invoke(this);
    }

    /// <summary>The opened output: the live text while the call runs or waits, else the kept output, read once.</summary>
    private void Fill()
    {
        if (FollowsOutputEnd)
        {
            ShowLiveLines();
            return;
        }

        if (Reason is not null)
        {
            // Drawn whole, in a box of its own.
            ShowWhole([]);
            return;
        }

        if (_kept is not null)
        {
            ShowKept(_kept);
            return;
        }

        if (_readOutput is null)
        {
            ShowWhole(SaidWhoAllowed([new OutputLine(RunSentences.NoOutputKept, IsNote: true)]));
            return;
        }

        // The lines a command showed as it ran stay until the kept ones are read: they are the same, and what is selected in them stays.
        if (!_showsLive)
        {
            ShowWhole([new OutputLine(RunSentences.ReadingOutput, IsNote: true)]);
        }

        if (_reading)
        {
            return;
        }

        _reading = true;
        _readOutput(Seq, output =>
        {
            _reading = false;
            _kept = output;
            if (IsOpen && !FollowsOutputEnd)
            {
                double before = Height;
                ShowKept(_kept);
                if (Height != before || IsMeasured)
                {
                    _measureAgain?.Invoke(this);
                }
            }
        });
    }

    private void ShowKept(OpenedOutput output)
    {
        if (Kind == ToolKind.Connection && output is { Input: not null, Result: not null })
        {
            Boxes = output;
            return;
        }

        ShowWhole(SaidWhoAllowed(output.Lines));
    }

    /// <summary>Lines without boxes over which it would stand: who let a connection's call through is known even where nothing of it was kept.</summary>
    private OutputLine[] SaidWhoAllowed(OutputLine[] lines) => AllowedBy.Length == 0 ? lines : [new OutputLine(AllowedBy, IsNote: true), .. lines];

    /// <summary>The kept output, or a note: the rows set whole, read from their top.</summary>
    private void ShowWhole(OutputLine[] lines)
    {
        // The kept output of a command that has just ended has the lines that were shown, after those the live text had dropped: they are the same lines.
        FirstLinePart = _showsLive && Selected is not null && LiveIn(OutputRows.Rows, lines) is { } before ? FirstLinePart - before : FirstLinePart + OutputRows.Count;
        _showsLive = false;
        _longestLine = lines.Length == 0 ? 0 : lines.Max(line => line.Text.Length);
        OutputRows.Reset(lines);
        Changed();
    }

    /// <summary>
    /// The live text, changed by what changed (review of c90393f, M1): lines dropped from the top as the 64 Ki window slides,
    /// then the lines after those still the same, so the list keeps its scroll and a selection in the lines that stayed. A
    /// reset would put a list the user scrolled up back at its end every 100 ms.
    /// </summary>
    private void ShowLiveLines()
    {
        OutputLine[] lines = LiveLines(_live ?? string.Empty);
        long? written = _rowsAppended is long before && _liveAppended is long now ? now - before : null;
        _rowsAppended = _liveAppended;
        if (!_showsLive)
        {
            _showsLive = true;
            _longestLine = 0;
            FirstLinePart += OutputRows.Count;
            OutputRows.Reset([]);
        }

        IReadOnlyList<OutputLine> shown = OutputRows.Rows;
        int dropped = DroppedAtTop(shown, lines, written);
        FirstLinePart += dropped;
        OutputRows.RemoveRange(0, dropped);
        int same = 0;
        while (same < shown.Count && same < lines.Length && shown[same] == lines[same])
        {
            same++;
        }

        OutputRows.RemoveRange(same, shown.Count - same);
        OutputRows.InsertRange(same, lines[same..]);
        _longestLine = lines.Length == 0 ? 0 : lines.Max(line => line.Text.Length);
        Changed();
    }

    /// <summary>
    /// How many rows at the top are no longer in <paramref name="lines"/>: where the first line now is among the rows, the
    /// rows after it matching (the last row may have been written over). Zero when it is not found. Only as far as
    /// <paramref name="written"/> characters could have pushed out (re-check of 476eff0, n3): each row that left took at least
    /// its line end, and the half line before the next whole one goes with them; nothing written, nothing left.
    /// </summary>
    private static int DroppedAtTop(IReadOnlyList<OutputLine> shown, OutputLine[] lines, long? written)
    {
        if (shown.Count == 0 || lines.Length == 0 || shown[0] == lines[0])
        {
            return 0;
        }

        long reach = written is long characters ? (characters <= 0 ? 0 : characters + 1) : shown.Count - 1;
        int furthest = (int)Math.Min(shown.Count - 1, reach);
        for (int first = 1; first <= furthest; first++)
        {
            int compared = Math.Min(shown.Count - first - 1, lines.Length);
            if (shown[first] == lines[0] && Enumerable.Range(0, compared).All(index => shown[first + index] == lines[index]))
            {
                return first;
            }
        }

        return 0;
    }

    /// <summary>What the opened row shows of a command, or would show, as it is now; null when that is still to be read. It opens nothing (feature 0048, AC-4g).</summary>
    internal OpenedOutput? OutputNow => FollowsOutputEnd ? new OpenedOutput(LiveLines(_live ?? string.Empty)) { IsCut = _isLiveCut }
        : Reason is { } reason ? new OpenedOutput([.. reason.Split('\n').Select(static line => new OutputLine(line))])
        : _kept;

    /// <summary>It never ran, and says more of why than the row draws.</summary>
    internal bool HasReason => Reason is not null;

    /// <summary>The output is open under the row, and drawn as lines.</summary>
    internal bool ShowsLines => IsOpen && Boxes is null && Reason is null;

    private const int MostLinesSince = 32;

    /// <summary>How many lines of the kept output come before the ones shown live; null when they aren't in it. The last may have been cut short.</summary>
    private static int? LiveIn(IReadOnlyList<OutputLine> live, OutputLine[] kept)
    {
        // The live lines are the last of it, but for the lines that have come since.
        int compared = Math.Max(1, live.Count - 1);
        int last = kept.Length - compared;
        for (int first = last; live.Count > 0 && first >= Math.Max(0, last - MostLinesSince); first--)
        {
            if (kept[first] == live[0] && Enumerable.Range(1, compared - 1).All(index => kept[first + index] == live[index]))
            {
                return first;
            }
        }

        return null;
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(OutputContentWidth));
        TailMoved();
        OnPropertyChanged(nameof(OutputHeight));
        OnPropertyChanged(nameof(Height));
    }

    private void TailMoved()
    {
        OnPropertyChanged(nameof(HasTail));
        OnPropertyChanged(nameof(TailLines));
        OnPropertyChanged(nameof(TailText));
        OnPropertyChanged(nameof(Lines));
        OnPropertyChanged(nameof(TailHeight));
    }

    private static OutputLine[] LiveLines(string text)
    {
        string[] lines = text.Split('\n');
        int count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        return count == 0 ? [new OutputLine(RunSentences.NoOutputYet, IsNote: true)] : [.. lines.Take(count).Select(Line)];
    }

    /// <summary>A finished command's kept output as its rows: cut lines, or what there is not. Run off the UI thread.</summary>
    public static OpenedOutput Kept(ToolOutput? output) => output is { Input: IReadOnlyList<string> input }
        ? new OpenedOutput([]) { Input = new MarkedText(string.Join('\n', input), []), Result = ResultOf(output) }
        : new OpenedOutput(KeptLines(output)) { IsCut = output is { Truncated: true } };

    // Saffron's own words in it are known by their place, as on a card: a server can write the same.
    private static MarkedText ResultOf(ToolOutput output)
    {
        string text = string.Join('\n', output.Lines);
        string note = output.Truncated ? RunSentences.ResultCut : text.Length == 0 ? RunSentences.NoOutput : string.Empty;
        string between = text.Length > 0 && note.Length > 0 ? "\n" : string.Empty;
        return new MarkedText(text + between + note, note.Length == 0 ? [] : [new TextMark(text.Length + between.Length, note.Length)]);
    }

    private static OutputLine[] KeptLines(ToolOutput? output) => output switch
    {
        null => [new OutputLine(RunSentences.NoOutputKept, IsNote: true)],
        { Lines.Count: 0, Truncated: false } => [new OutputLine(RunSentences.NoOutput, IsNote: true)],
        _ => [.. output.Lines.Select(Line)],
    };

    /// <summary>A line as a row draws it: cut where the file view cuts one, with its marker (DQ-198).</summary>
    private static OutputLine Line(string text) => new(FileViewSentences.Cut(text).Text);
}

/// <summary>
/// The message a Retry sent, drawn as a divider and not a bubble (States and ThreadSingle, DQ-33): the retry icon,
/// "Retried" in 12px secondary ink, a rule, the time at the right; with a note, the note under it in 13px, indented 20.
/// </summary>
/// <param name="time">When it was sent, as "HH:mm" in the user's time zone; empty when not known.</param>
public sealed class RetriedRow(long seq, string note, string time) : TranscriptRow(seq)
{
    internal override bool HasText => true;

    internal override RowText TextAt(double width) => DividerTexts.Of(this);

    public string Label { get; } = RunSentences.RetriedLabel;

    /// <summary>The user's note alone; empty when Retry was pressed with none.</summary>
    public string Note { get; } = note;

    /// <summary>The terminal lines that went with the note (feature 0044, AC-16).</summary>
    public IReadOnlyList<Terminal.SentAttachmentChip> Attachments { get; init; } = [];

    public bool HasNote => !string.IsNullOrWhiteSpace(Note);

    public string Time { get; } = time;

    /// <summary>"Retried at 14:32: the note", or as much of it as there is.</summary>
    public string AccessibleName => (Time.Length > 0 ? $"{Label} at {Time}" : Label) + (HasNote ? $": {Note}" : string.Empty);
}

/// <summary>
/// The failure card (WsFailed; feature 0002, section 5.2): the last row of the transcript while the thread is
/// Failed. Not an item: it has no sequence number of its own and always sorts last.
/// </summary>
public sealed partial class FailureCardRow : TranscriptRow
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => CardTexts.Of(this);

    /// <param name="openAgent">Opens an agent on Agents and skills; the card offers it for a reply that missed twice (DQ-86).</param>
    public FailureCardRow(FailureCard card, string body, Func<Task> retry, Func<Task> stop, IRelayCommand openProviders, Action<DefinitionRef>? openAgent = null)
        : base(long.MaxValue)
    {
        Card = card;
        Body = body;
        RetryCommand = new AsyncRelayCommand(retry, () => IsRetryEnabled);
        StopCommand = new AsyncRelayCommand(stop);
        OpenProvidersCommand = openProviders;
        OffersAgent = card is { Kind: RunErrorKind.OutputInvalid, Agent: not null } && openAgent is not null;
        OpenAgentCommand = new RelayCommand(() => openAgent?.Invoke(card.Agent!), () => OffersAgent);
        IsRetryEnabled = card.CanRetry;
    }

    public FailureCard Card { get; }

    public string Title { get; } = RunSentences.FailureTitle;

    /// <summary>The card is a group named by its title (section 6.2).</summary>
    public string AccessibleName => Title;

    /// <summary>The kind's sentence and how many calls finished; written again if the provider's names arrive later.</summary>
    [ObservableProperty]
    public partial string Body { get; set; }

    /// <summary>Whether Retry can be pressed. A usage limit no longer holds it (DQ-18).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool IsRetryEnabled { get; set; }

    /// <summary>Retry is drawn for a kind that can be retried.</summary>
    public bool OffersRetry => Card.CanRetry;

    /// <summary>A kind that cannot be retried offers Open Providers in Retry's place, unless the Providers page cannot fix it.</summary>
    public bool OffersProviders => !Card.CanRetry && RunSentences.CardLeadsToProviders(Card.Kind);

    /// <summary>Open the agent, between Retry and Stop the thread: a reply that missed its declared fields twice (AgentsSheet, DQ-86).</summary>
    public bool OffersAgent { get; }

    /// <summary>The buttons the card draws, in order. Switch provider is never one of them: there is one adapter.</summary>
    public IReadOnlyList<string> ButtonLabels => OffersRetry ? [RunSentences.Retry, .. OffersAgent ? [RunSentences.OpenTheAgent] : Array.Empty<string>(), RunSentences.StopTheThread]
        : OffersProviders ? [RunSentences.OpenProviders, RunSentences.StopTheThread]
        : [RunSentences.StopTheThread];

    public IRelayCommand OpenAgentCommand { get; }

    public IAsyncRelayCommand RetryCommand { get; }

    public IAsyncRelayCommand StopCommand { get; }

    public IRelayCommand OpenProvidersCommand { get; }
}
