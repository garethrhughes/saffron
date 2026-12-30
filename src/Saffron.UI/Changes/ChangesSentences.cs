using System.Globalization;
using Saffron.Contracts.Changes;

namespace Saffron.UI.Changes;

/// <summary>
/// Every word the Changes panel says (feature 0005, sections 8.3 and 10.2), as the designer wrote them on 2026-12-07
/// (DELTA-2026-12-07-design-answers.md, frame ChangesPanel: DQ-65 to DQ-69, DQ-73, DQ-74, DQ-82, DQ-84, DQ-85).
/// </summary>
public static class ChangesSentences
{
    public const string Title = "Changes";
    public const string ScopeGroup = "Diff scope";
    public const string ThisRound = "This round";
    public const string WholeThread = "Whole thread";
    public const string FileList = "Changed files";

    /// <summary>Feature 0050, AC-5 and AC-6: the panel's edge; the button at the end of its header, with the words of the frame ChangesWindow once the view fills the window.</summary>
    public const string PanelEdge = "Panel width";
    public const string WholeWindow = "Whole window";
    public const string BackToThread = "Back to the thread";

    /// <summary>The one button of the waiting request's bar (AC-6a).</summary>
    public const string ShowIt = "Show it";
    public const string DiffList = "Diff";

    /// <summary>
    /// The thread header's Changes button (frame ThreadHeader; Diff or Changes, 2026-12-07) and its accessible name while
    /// some changes weren't recorded (DQ-72), when it carries the warn dot.
    /// </summary>
    public const string ChangesButton = "Changes";
    public const string ChangesButtonNotRecorded = "Changes, some changes weren't recorded";

    public const string Recording = "Recording changes…";
    public const string NotRecorded = "Changes from the last turn couldn't be recorded.";
    public const string Unreadable = "These changes can no longer be read.";

    /// <summary>DQ-85: a list that is slow to arrive, after 300 ms, with the spinner.</summary>
    public const string Reading = "Reading changes…";

    /// <summary>DQ-67: the starting point is being recorded; with the spinner.</summary>
    public const string RecordingStart = "Recording the starting point…";

    /// <summary>DQ-67: the small button beside "Saffron can't run git".</summary>
    public const string OpenProviders = "Open Providers";

    /// <summary>Feature 0050, AC-13: in place of the lines of a file nobody was near yet, and while they come.</summary>
    public const string NotReadYet = "Not read yet.";
    public const string ReadingFile = "Reading…";

    /// <summary>On the header of a file that failed; under it stands <see cref="Unreadable"/>, with this button.</summary>
    public const string CouldNotBeRead = "Couldn't be read";
    public const string TryAgain = "Try again";

    /// <summary>That button's name, which says of which file it is.</summary>
    public static string TryAgainFor(string path) => $"Try again to read {path}";

    /// <summary>With a copy across files, some of which weren't open.</summary>
    public const string CopyLeavesOut = "Files that are folded or not read yet are named in the copy, without their lines.";

    /// <summary>
    /// A rename whose content and mode are as they were (DQ-94, as built). A rename that also changed its content shows
    /// its diff; one that also changed its mode takes DQ-68's mode sentence.
    /// </summary>
    public const string RenamedOnly = "Only its name changed.";

    private const long Kibibyte = 1024;
    private const long Mebibyte = Kibibyte * Kibibyte;
    private const string Arrow = "→";
    private const char Separator = '/';
    private const int ModeDigits = 3;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A scope button's accessible name: it says which of the two is pressed (section 10.4).</summary>
    public static string ScopeName(string label, bool selected) => selected ? $"{label}, selected" : label;

    /// <summary>
    /// The sentence in place of the list (DQ-67), or empty when there is one. <paramref name="mostListed"/>: when there are
    /// too many files to list, the engine's bound they passed (DQ-95); 0 when the listing passed its size bound first.
    /// </summary>
    public static string ForEmpty(ChangesEmpty why, ChangesScope scope, RecordingState recording, int mostListed) => why switch
    {
        ChangesEmpty.None => string.Empty,
        ChangesEmpty.Scratchpad => "The Scratchpad has no repository, so changes aren't recorded here.",
        ChangesEmpty.NotARepository => "This folder isn't a git repository, so changes aren't recorded.",
        ChangesEmpty.GitUnavailable => "Saffron can't run git, so changes aren't recorded.",
        ChangesEmpty.NothingRecorded => recording == RecordingState.Recording ? RecordingStart : "Nothing recorded yet. Changes are recorded at the end of each turn.",
        ChangesEmpty.NoRoundYet => "Changes show when this turn ends.",
        ChangesEmpty.NoChanges => scope == ChangesScope.ThisRound ? "No changes in this round." : "No changes yet.",
        ChangesEmpty.TooLargeToList => mostListed > 0 ? string.Create(Invariant, $"More than {mostListed:N0} files changed, too many to list.") : "Too many files changed to list.",
        _ => Unreadable,
    };

    /// <summary>
    /// The one line above the file list, and whether it is drawn in the danger ink (DQ-73): a failed recording whenever
    /// the thread records at all, and a snapshot being taken beside a list or "no changes".
    /// </summary>
    public static (string Text, bool IsDanger) Status(ChangesSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        bool records = snapshot.Empty is not (ChangesEmpty.Scratchpad or ChangesEmpty.NotARepository or ChangesEmpty.GitUnavailable);
        if (records && snapshot.Recording == RecordingState.Failed)
        {
            return (NotRecorded, true);
        }

        return snapshot.Empty is ChangesEmpty.None or ChangesEmpty.NoChanges && snapshot.Recording == RecordingState.Recording
            ? (Recording, false)
            : (string.Empty, false);
    }

    /// <summary>
    /// The lines under the file list, one each, in the frame's order (DQ-73, DQ-82, DQ-84): the turn still working, the
    /// changes made outside the thread, the earlier turns folded in, what was not recorded, a late start, then My
    /// checkout's.
    /// </summary>
    public static IReadOnlyList<string> Notes(ChangesSnapshot snapshot, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ChangesNotes notes = snapshot.Notes;
        List<string> lines = [];
        if (snapshot.ThreadIsWorking && snapshot.Round > 0)
        {
            lines.Add(string.Create(Invariant, $"Working. Showing round {snapshot.Round}; round {snapshot.Round + 1} shows when it ends."));
        }

        if (notes.OutsideChanges)
        {
            lines.Add("Includes changes made outside this thread.");
        }

        if (notes.Gap)
        {
            lines.Add("Includes earlier turns whose changes couldn't be recorded on their own.");
        }

        string[] skips =
        [
            .. Skip(notes.SkippedLarge, "file too large to record.", "files too large to record."),
            .. Skip(notes.SkippedNested, "nested repository isn't recorded.", "nested repositories aren't recorded."),
            .. Skip(notes.SkippedOther, "other file couldn't be recorded.", "other files couldn't be recorded."),
        ];
        if (skips.Length > 0)
        {
            lines.Add(string.Join(' ', skips));
        }

        if (notes.RecordedFrom is { } from)
        {
            lines.Add($"Changes before {When(from, now, zone)} weren't recorded.");
        }

        if (snapshot.SharedFolder)
        {
            lines.Add("Everything that changed in this folder since the thread began.");
        }

        return lines;
    }

    /// <summary>DQ-84: "14:02" today, "5 Dec at 14:02" another day this year, "5 Dec 2025 at 14:02" another year.</summary>
    public static string When(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DateTimeOffset local = TimeZoneInfo.ConvertTime(at, zone);
        DateTimeOffset today = TimeZoneInfo.ConvertTime(now, zone);
        return local.Date == today.Date ? local.ToString("HH:mm", Invariant)
            : local.Year == today.Year ? local.ToString("d MMM 'at' HH:mm", Invariant)
            : local.ToString("d MMM yyyy 'at' HH:mm", Invariant);
    }

    /// <summary>The list's last row when it was cut at the file bound (DQ-66).</summary>
    public static string MoreFiles(int count) => string.Create(Invariant, $"and {count:N0} more {(count == 1 ? "file" : "files")}");

    /// <summary>The end of the long view when the list was cut: the files it doesn't have.</summary>
    public static string MoreFilesNotShown(int count) => $"{MoreFiles(count)} changed. {(count == 1 ? "It isn't" : "They aren't")} listed or shown here.";

    /// <summary>What a file's header says after its path; empty for one whose lines are there.</summary>
    public static string HeaderSays(ChangeKind change, DiffFileState state, bool isFolded, int? lines, bool atLeast)
    {
        string said = isFolded ? $"folded, {Folded(state, lines, atLeast)}" : state == DiffFileState.Failed ? "couldn't be read" : string.Empty;
        string all = change == ChangeKind.Deleted ? said.Length == 0 ? "deleted" : "deleted, " + said : said;
        return all.Length == 0 ? all : char.ToUpperInvariant(all[0]) + all[1..];
    }

    /// <summary>Its name for a screen reader: "Modified, src/x.ts, open", "Deleted, src/y.ts, folded, 88 lines".</summary>
    public static string HeaderName(string file, DiffFileState state, bool isFolded, int? lines, bool atLeast)
    {
        string said = isFolded ? $"folded, {Folded(state, lines, atLeast)}" : state switch
        {
            DiffFileState.Failed => "couldn't be read",
            DiffFileState.Read => "open",
            DiffFileState.Reading => "being read",
            _ => "not read yet",
        };
        return $"{file}, {said}";
    }

    /// <summary>What a copy has in place of a file's lines.</summary>
    public static string LeftOutOfCopy(DiffFileState state, bool isFolded, int? lines, bool atLeast) =>
        isFolded ? $"(Folded: {(lines is { } count ? $"{Lines(count, atLeast)} not copied" : "its lines aren't copied")}.)"
        : state == DiffFileState.Failed ? "(Couldn't be read: its lines aren't copied.)"
        : "(Not read yet: its lines aren't copied.)";

    private static string Folded(DiffFileState state, int? lines, bool atLeast) =>
        state == DiffFileState.Failed ? "couldn't be read" : lines is { } count ? count == 0 ? "no lines" : Lines(count, atLeast) : "not read yet";

    private static string Lines(int count, bool atLeast) => string.Create(Invariant, $"{(atLeast ? "more than " : string.Empty)}{count:N0} {(count == 1 ? "line" : "lines")}");

    /// <summary>
    /// A rename's two paths as git draws them (DQ-65): the folders both share at the start and the end outside the
    /// braces, <c>src/providers/{registry.ts → provider-registry.ts}</c>; with nothing shared, the two whole paths.
    /// </summary>
    public static string RenamedPath(string oldPath, string path)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(path);
        string[] before = oldPath.Split(Separator);
        string[] after = path.Split(Separator);
        int head = 0;
        while (head < before.Length - 1 && head < after.Length - 1 && before[head] == after[head])
        {
            head++;
        }

        int tail = 0;
        while (tail < before.Length - head - 1 && tail < after.Length - head - 1 && before[^(tail + 1)] == after[^(tail + 1)])
        {
            tail++;
        }

        // A last part both share is the file's name: the braces then hold the folders that differ, which may be none.
        if (tail == 0 && before[^1] == after[^1])
        {
            tail = 1;
        }

        if (head == 0 && tail == 0)
        {
            return $"{oldPath} {Arrow} {path}";
        }

        string Middle(string[] parts) => string.Join(Separator, parts[head..^tail]);
        string start = head == 0 ? string.Empty : string.Join(Separator, before[..head]) + Separator;
        string end = tail == 0 ? string.Empty : Separator + string.Join(Separator, before[^tail..]);
        return $"{start}{{{Middle(before)} {Arrow} {Middle(after)}}}{end}";
    }

    /// <summary>The lines under a file's header, from its header alone (DQ-68): none for ordinary text.</summary>
    public static IReadOnlyList<DiffLineRow> ForFile(FileDiffHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return header.Kind switch
        {
            FileDiffKind.Text => [],
            FileDiffKind.Link when header.LinkTarget is { } target => [DiffLineRow.Note([new DiffRun("A link, now to ", DiffRunKind.Text), new DiffRun(target, DiffRunKind.Code), new DiffRun(".", DiffRunKind.Text)])],
            FileDiffKind.Binary => [DiffLineRow.Note(Binary(header.OldBytes, header.NewBytes))],
            FileDiffKind.TooLarge => [DiffLineRow.Note((header.NewBytes ?? header.OldBytes) is { } bytes ? $"Too large to show: {Size(bytes)}." : "Too large to show.")],
            FileDiffKind.ModeOnly => [DiffLineRow.Note($"Only its mode changed: {Mode(header.OldMode)} {Arrow} {Mode(header.NewMode)}.")],
            FileDiffKind.NestedRepository => [DiffLineRow.Note("A nested repository. Saffron doesn't record inside it.")],
            FileDiffKind.Empty => [DiffLineRow.Note("Empty file.")],
            FileDiffKind.RenamedOnly => [DiffLineRow.Note(RenamedOnly)],
            _ => [DiffLineRow.Note(Unreadable)],
        };
    }

    /// <summary>The note lines after a file's last line: what was cut, and a change the lines cannot show.</summary>
    public static IReadOnlyList<string> ForCompleted(FileDiffCompleted completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        List<string> lines = [];
        if (completed.LineEndingsOnly)
        {
            lines.Add("Only line endings changed.");
        }

        if (completed.OmittedLines > 0)
        {
            string count = string.Create(Invariant, $"{completed.OmittedLines:N0} more {(completed.OmittedLines == 1 ? "line" : "lines")} not shown.");
            lines.Add(completed.OmittedAtLeast ? $"More than {count}" : count);
        }

        return lines;
    }

    /// <summary>"A", "M", "D" or "R": the mark at the row's left (Main.dc.html lines 198 to 200; DQ-65).</summary>
    public static string Mark(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "A",
        ChangeKind.Deleted => "D",
        ChangeKind.Renamed => "R",
        _ => "M",
    };

    /// <summary>A file row's accessible name: "Modified, src/core/session.ts"; a rename's names both paths (section 10.4).</summary>
    public static string FileName(ChangeKind kind, string path, string? oldPath = null)
    {
        string word = kind switch
        {
            ChangeKind.Added => "Added",
            ChangeKind.Deleted => "Deleted",
            ChangeKind.Renamed => "Renamed",
            _ => "Modified",
        };
        return kind == ChangeKind.Renamed && oldPath is not null ? $"{word}, {oldPath} to {path}" : $"{word}, {path}";
    }

    /// <summary>A later hunk's divider (DQ-69): "Line 214", its first line after the change.</summary>
    public static string LineDivider(int newLine) => string.Create(Invariant, $"Line {newLine}");

    /// <summary>What a copy has in that divider's place, as a diff writes one (DQ-491): "@@ line 214".</summary>
    public static string CopiedGap(int newLine) => string.Create(Invariant, $"@@ line {newLine}");

    /// <summary>A hidden character's tag (DQ-74): its code point, "U+202E".</summary>
    public static string CodePoint(int value) => string.Create(Invariant, $"U+{value:X4}");

    /// <summary>A diff line's accessible name, its kind first: "Added: provider: Provider," (section 10.4).</summary>
    public static string LineName(DiffRowKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string said = text.Trim() is { Length: > 0 } trimmed ? trimmed : "blank line";
        return kind switch
        {
            DiffRowKind.Added => $"Added: {said}",
            DiffRowKind.Removed => $"Removed: {said}",
            DiffRowKind.Context => $"Unchanged: {said}",
            _ => said,
        };
    }

    /// <summary>"300 bytes", "48 KB", "3.2 MB": binary units, written as the design writes them.</summary>
    public static string Size(long bytes) => bytes switch
    {
        1 => "1 byte",
        < Kibibyte => string.Create(Invariant, $"{bytes} bytes"),
        < Mebibyte => string.Create(Invariant, $"{(double)bytes / Kibibyte:0.#} KB"),
        _ => string.Create(Invariant, $"{(double)bytes / Mebibyte:0.#} MB"),
    };

    /// <summary>A file's permission bits as people write them: 100755 is 755.</summary>
    private static string Mode(string? mode) => mode is { Length: > ModeDigits } ? mode[^ModeDigits..] : mode ?? string.Empty;

    private static string Binary(long? oldBytes, long? newBytes) => (oldBytes, newBytes) switch
    {
        ({ } old, { } now) => $"Binary file. {Size(now)}, was {Size(old)}.",
        (null, { } now) => $"Binary file. {Size(now)}.",
        ({ } old, null) => $"Binary file. Was {Size(old)}.",
        _ => "Binary file.",
    };

    private static IEnumerable<string> Skip(int count, string one, string many) =>
        count <= 0 ? [] : [string.Create(Invariant, $"{count:N0} {(count == 1 ? one : many)}")];
}
