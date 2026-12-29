using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>The words of a returned block and its dividers (ThreadReturned and AgentsSheet, DQ-86).</summary>
public static class ReturnedSentences
{
    /// <summary>The header row's label, drawn in capitals.</summary>
    public const string Title = "Returned";

    /// <summary>The header row's toggle that swaps the rows for the raw JSON.</summary>
    public const string JsonToggle = "{ } JSON";

    /// <summary>The toggle's accessible names, by what pressing it shows.</summary>
    /// <summary>The toggle's accessible name; ", selected" while it is on, as the scope group's say (DQ-100: aria-pressed).</summary>
    public const string JsonName = "Returned JSON";

    /// <summary>An empty list.</summary>
    public const string None = "None";

    /// <summary>A declared field the reply left out.</summary>
    public const string NotReturned = "Not returned";

    /// <summary>The divider drawn where Saffron asked the agent again.</summary>
    public const string AskedAgain = "Asked again: the reply didn't match the declared fields.";

    /// <summary>"7 fields", "1 field".</summary>
    public static string FieldCount(int count) => count == 1 ? "1 field" : count.ToString(CultureInfo.InvariantCulture) + " fields";
}

/// <summary>One declared field and its value as lines, as Core shaped them.</summary>
/// <param name="reason">Why a path of it is opened.</param>
/// <param name="openPath">Opens a path in the file view (AC-7); null where nothing opens one.</param>
public sealed class ReturnedFieldRow(ReturnedField field, FileViewReason reason, Action<string, FileViewReason>? openPath = null)
{
    /// <summary>The fields a review is told by: what the shipped reviewer declares.</summary>
    private static readonly string[] ReviewFields = ["verdict", "findings"];

    /// <summary>
    /// The rows of a finished step's result. Its paths are opened to be read, a review's to be judged (feature 0050, AC-11a, 2): one that declares a verdict or findings.
    /// </summary>
    public static IReadOnlyList<ReturnedFieldRow> OfResult(IReadOnlyList<ReturnedField> fields, Action<string, FileViewReason>? openPath)
    {
        FileViewReason reason = fields.Any(static field => ReviewFields.Contains(field.Name, StringComparer.OrdinalIgnoreCase)) ? FileViewReason.ToJudge : FileViewReason.ToRead;
        return [.. fields.Select(field => new ReturnedFieldRow(field, reason, openPath))];
    }

    /// <summary>
    /// A <c>path</c> or <c>paths</c> field's paths as links, one per line (AC-7): only the lines Core marks as paths, never a
    /// count line after them; empty for any other field.
    /// </summary>
    public IReadOnlyList<PathLink> Links { get; } = openPath is not null && field.Kind == ReturnedValueKind.Paths && field.IsReturned
        ? [.. field.Lines.Take(field.PathLines).Select(line => new PathLink(line, reason, openPath))]
        : [];

    /// <summary>The lines after the links, drawn as text: "And 10 more."</summary>
    public IReadOnlyList<string> LinesAfterLinks { get; } = openPath is not null && field.Kind == ReturnedValueKind.Paths && field.IsReturned
        ? [.. field.Lines.Skip(field.PathLines)]
        : [];

    public string Name { get; } = field.Name;

    public ReturnedValueKind Kind { get; } = field.Kind;

    public IReadOnlyList<string> Lines { get; } = field.Lines;

    /// <inheritdoc cref="ReturnedField.MayHoldCodes"/>
    public bool MayHoldCodes { get; } = field.MayHoldCodes;

    /// <summary>Drawn above the lines in the secondary ink, never as one of them: "And 48 earlier lines." (review of c90393f, M2).</summary>
    public string? Note { get; } = field.Note;

    /// <summary>An object's pairs, per line; null for any other kind.</summary>
    public IReadOnlyList<IReadOnlyList<ReturnedPair>>? Objects { get; } = field.Objects;

    /// <summary>"Not returned" for a field the reply left out, "None" for an empty list (both secondary); null otherwise.</summary>
    public string? Placeholder { get; } = !field.IsReturned ? ReturnedSentences.NotReturned : field.Lines.Count == 0 ? ReturnedSentences.None : null;

    /// <summary>A one_of value's mark (DQ-86): the tick, the cross, the needs-you diamond, or none.</summary>
    public StatusMarkKind Mark { get; } = field.Kind != ReturnedValueKind.Status ? StatusMarkKind.None : field.Meaning switch
    {
        ReturnedMeaning.Ok => StatusMarkKind.Done,
        ReturnedMeaning.Danger => StatusMarkKind.Stopped,
        ReturnedMeaning.NeedsYou => StatusMarkKind.NeedsYou,
        _ => StatusMarkKind.None,
    };

    /// <summary>The value's ink: a one_of value's meaning (ok, danger, warn), else the primary text.</summary>
    public string ColourRole => Mark switch
    {
        StatusMarkKind.Done => "Color.Ok",
        StatusMarkKind.Stopped => "Color.Danger",
        StatusMarkKind.NeedsYou => "Color.Warn",
        _ => "Color.TextPrimary",
    };

    /// <summary>"files: src/a.cs, b.md".</summary>
    public string AccessibleName => $"{Name}: {Placeholder ?? string.Join(", ", Note is null ? Lines : [Note, .. Lines])}";
}

/// <summary>
/// What an agent's step returned, under its message (ThreadReturned, DQ-86): a header row with the label, the field
/// count and the { } JSON toggle, then each declared field in declaration order, or the raw JSON while the toggle is on.
/// </summary>
public sealed partial class ReturnedRow : TranscriptRow
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => ReturnedTexts.Of(this, width);

    /// <param name="toggled">Told when the toggle changed the block, so the thread measures it again.</param>
    /// <param name="openPath">Opens a path field's value in the file view (AC-7).</param>
    public ReturnedRow(ReturnedItem item, Action<ReturnedRow>? toggled = null, Action<string, FileViewReason>? openPath = null)
        : base(item.Seq)
    {
        Fields = ReturnedFieldRow.OfResult(item.Fields, openPath);
        Json = item.Json;
        MayHoldCodes = item.MayHoldCodes;
        CountText = ReturnedSentences.FieldCount(Fields.Count);
        ToggleJsonCommand = new RelayCommand(() =>
        {
            ShowsJson = !ShowsJson;
            toggled?.Invoke(this);
        });
    }

    public string Title { get; } = ReturnedSentences.Title;

    public string CountText { get; }

    public string JsonLabel { get; } = ReturnedSentences.JsonToggle;

    public IReadOnlyList<ReturnedFieldRow> Fields { get; }

    /// <summary>The reply as indented JSON, read-only.</summary>
    public string Json { get; }

    /// <inheritdoc cref="ReturnedItem.MayHoldCodes"/>
    public bool MayHoldCodes { get; }

    /// <summary>True while the rows are swapped for the raw JSON.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleName))]
    public partial bool ShowsJson { get; private set; }

    /// <summary>The toggle's accessible name: what pressing it shows.</summary>
    public string ToggleName => Changes.ChangesSentences.ScopeName(ReturnedSentences.JsonName, ShowsJson);

    public IRelayCommand ToggleJsonCommand { get; }

    /// <summary>The block is read as one: "Returned, 2 fields. summary: Done. tests: passed."</summary>
    public string AccessibleName => $"{Title}, {CountText}. " + string.Join(". ", Fields.Select(shown => shown.AccessibleName.TrimEnd('.'))) + ".";
}

/// <summary>Saffron asked the agent again (DQ-86): a divider with the retry icon, the sentence, a rule and the time.</summary>
/// <param name="time">When it was asked, "14:41" in the user's time zone; empty when not known.</param>
public sealed class AskedAgainRow(long seq, string time) : TranscriptRow(seq)
{
    internal override bool HasText => true;

    internal override RowText TextAt(double width) => DividerTexts.Of(this);

    public string Text { get; } = ReturnedSentences.AskedAgain;

    public string Time { get; } = time;

    public string AccessibleName => Time.Length > 0 ? $"{Text} {Time}" : Text;
}

/// <summary>
/// A connection, or some of its tools, a turn went without (feature 0039, AC-6; DQ-289 to DQ-291, DQ-294): the warn triangle, the whole
/// sentence, which wraps where it is long, a link to where it is put right, a rule and the time.
/// </summary>
/// <param name="open">Opens the Connections page at what the thread stored, and does nothing else; null: no link. The sentence is never read for it (review 0003, answer 4).</param>
public sealed class ConnectionLeftOutRow(long seq, string text, string time, bool isSomeTools = false, Action? open = null) : TranscriptRow(seq)
{
    internal override bool HasText => true;

    internal override RowText TextAt(double width) => DividerTexts.Of(this);

    public string LinkText => isSomeTools ? RunSentences.WhyLeftOut : RunSentences.OpenLeftOut;

    /// <summary>What a screen reader calls the link: with the sentence, as a thread can have several.</summary>
    public string LinkName => $"{LinkText}: {Text}";

    public IRelayCommand? OpenCommand { get; } = open is null ? null : new RelayCommand(open);

    public string Text { get; } = text;

    public string Time { get; } = time;

    public string AccessibleName => Time.Length > 0 ? $"{Text} {Time}" : Text;
}

/// <summary>
/// The end of a turn whose changes weren't recorded (DQ-75; ChangesPanel): a divider in warn with the triangle, the
/// sentence, Why, which opens the Changes panel, a rule and the time.
/// </summary>
public sealed class ChangesNotRecordedRow(long seq, string time, IRelayCommand why) : TranscriptRow(seq)
{
    internal override bool HasText => true;

    internal override RowText TextAt(double width) => DividerTexts.Of(this);

    public const string Sentence = "Changes from this turn couldn't be recorded.";

    public string Text { get; } = Sentence;

    public string WhyLabel { get; } = "Why";

    public string Time { get; } = time;

    public IRelayCommand WhyCommand { get; } = why;

    public string AccessibleName => Time.Length > 0 ? $"{Text} {Time}" : Text;
}

/// <summary>
/// A commit Saffron made in the thread (feature 0020, AC-7): a divider with the tick, "Committed a1b2c3d", the message's first line,
/// the branch, "without review" when the user chose it, and "A hook changed this commit." when one did; a rule; the time.
/// Provisional (DQ-217): the nearest frame is the Retried divider.
/// </summary>
public sealed class CommitRow(CommitItem item, string time) : TranscriptRow(item.Seq)
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => DividerTexts.Of(this, width);

    public string Committed { get; } = "Committed " + item.ShortCommit;

    /// <summary>The most characters of the first line drawn in the row; the rest ends in "…".</summary>
    public const int MostFirstLineCharacters = 72;

    public string FirstLine { get; } = item.FirstLine.Length <= MostFirstLineCharacters ? item.FirstLine : item.FirstLine[..(MostFirstLineCharacters - 1)] + "…";

    public string Branch { get; } = item.Branch;

    /// <summary>"without review", or empty.</summary>
    public string WithoutReview { get; } = item.WithoutReview ? Saffron.UI.Commits.CommitSentences.WithoutReviewMark : string.Empty;

    /// <summary>"without hooks", or empty (ADR 0075, amendment 8).</summary>
    public string WithoutHooks { get; } = item.WithoutHooks ? Saffron.UI.Commits.CommitSentences.WithoutHooksMark : string.Empty;

    /// <summary>What is drawn in warn under the line: each of the marks it has.</summary>
    public string Marks => string.Join(" · ", new[] { WithoutReview, WithoutHooks, ChangedByHooks }.Where(mark => mark.Length > 0));

    /// <summary>"A hook changed this commit.", or empty.</summary>
    public string ChangedByHooks { get; } = item.ChangedByHooks ? Saffron.UI.Commits.CommitSentences.ChangedByHooks : string.Empty;

    public string Time { get; } = time;

    /// <summary>Which steps ran on what was committed (AC-7), under the line; empty for a commit recorded before it was kept.</summary>
    public string Steps { get; } = Saffron.UI.Commits.CommitSentences.StepsRan(item.Steps);

    public string AccessibleName => string.Join(", ", new[] { Committed, FirstLine, "on " + Branch, WithoutReview, WithoutHooks, ChangedByHooks, Steps, Time }.Where(part => part.Length > 0));
}

/// <summary>
/// A push Saffron made from the Commit panel (feature 0035, AC-11): a divider with the up arrow in ok, "Pushed to origin as
/// saffron/…", the short commit in mono, and the time. The remote is named, never its URL. Provisional (DQ-245): drawn as the commit
/// row is, whose nearest frame is the Retried divider.
/// </summary>
public sealed class PushRow(PushItem item, string time) : TranscriptRow(item.Seq)
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => DividerTexts.Of(this, width);

    /// <summary>"Pushed to origin as saffron/…" (DQ-245).</summary>
    public string Pushed { get; } = Saffron.UI.Commits.CommitSentences.PushedTo(item.Remote, item.Destination);

    public string Commit { get; } = item.ShortCommit;

    /// <summary>"without hooks", in warn, or empty (ADR 0075, amendment 8).</summary>
    public string WithoutHooks { get; } = item.WithoutHooks ? Saffron.UI.Commits.CommitSentences.WithoutHooksMark : string.Empty;

    public string Time { get; } = time;

    public string AccessibleName => string.Join(", ", new[] { Pushed, Commit, WithoutHooks, Time }.Where(part => part.Length > 0));
}

/// <summary>
/// A pull request Saffron opened, or found already open, from the Commit panel or a publish step (feature 0036; DQ-255): drawn as
/// the push row is, "Opened pull request #12" with "draft" beside it when it was opened as one, and the time. Provisional: no frame
/// draws it.
/// </summary>
public sealed class PullRequestRow(PullRequestItem item, string time) : TranscriptRow(item.Seq)
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => DividerTexts.Of(this, width);

    /// <summary>"Opened pull request #12", or "Pull request #12 was already open: it is this thread's now" (DQ-255).</summary>
    public string Opened { get; } = item.AlreadyOpen
        ? Saffron.UI.Commits.CommitSentences.TookOpenPullRequest(item.Number)
        : Saffron.UI.Commits.CommitSentences.OpenedPullRequest(item.Number);

    /// <summary>Opened as a draft: "draft" shows beside it.</summary>
    public bool Draft { get; } = item.Draft && !item.AlreadyOpen;

    public static string DraftMark => Saffron.UI.Commits.CommitSentences.DraftMark;

    public string Time { get; } = time;

    public string AccessibleName => string.Join(", ", new[] { Opened, Draft ? DraftMark : string.Empty, Time }.Where(part => part.Length > 0));
}

/// <summary>
/// What the merge watch came to (feature 0036, AC-11, AC-12; DQ-257): the worktree removed, with its branch or not, or kept and
/// why. Drawn as the push row is, its mark in warn when the worktree was kept. Provisional: no frame draws it.
/// </summary>
public sealed class MergeOutcomeRow(MergeOutcomeItem item, string time) : TranscriptRow(item.Seq)
{
    internal override bool HasText => true;

    internal override bool IsTextFixed => false;

    internal override RowText TextAt(double width) => DividerTexts.Of(this, width);

    public string Outcome { get; } = Saffron.UI.Commits.CommitSentences.MergeOutcome(item.Outcome, item.BranchDeleted);

    /// <summary>The watch ended without removing the worktree: the mark is drawn as a warning.</summary>
    public bool Kept { get; } = item.Outcome != Saffron.Contracts.Commits.MergeWatchStatus.Removed;

    public string Time { get; } = time;

    public string AccessibleName => string.Join(", ", new[] { Outcome, Time }.Where(part => part.Length > 0));
}
