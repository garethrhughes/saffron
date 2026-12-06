using System.Globalization;
using Saffron.Contracts.Changes;

namespace Saffron.UI.Changes;

/// <summary>
/// Every word the Changes panel says (feature 0005, sections 8.3 and 10.2). The frame draws the title, the two scope
/// buttons and a diff; every other sentence here is PLACEHOLDER copy the design proposes (DQ-67, DQ-68, DQ-73).
/// </summary>
public static class ChangesSentences
{
    public const string Title = "Changes";
    public const string ScopeGroup = "Diff scope";
    public const string ThisRound = "This round";
    public const string WholeThread = "Whole thread";
    public const string FileList = "Changed files";
    public const string DiffList = "Diff";

    /// <summary>
    /// The thread header's Changes button (frame ThreadHeader; Diff or Changes, 2026-12-07) and its accessible name while
    /// some changes weren't recorded (DQ-72), when it carries the warn dot.
    /// </summary>
    public const string ChangesButton = "Changes";
    public const string ChangesButtonNotRecorded = "Changes, some changes weren't recorded";

    public const string LastFinishedRound = "Showing the last finished round.";
    public const string Recording = "Recording changes…";
    public const string NotRecorded = "Changes from the last turn could not be recorded.";
    public const string Unreadable = "These changes can no longer be read.";

    /// <summary>PLACEHOLDER (DQ-85): a list that is slow to arrive. Section 10.2 proposes no sentence for it.</summary>
    public const string Reading = "Reading changes\u2026";
    public const string SymbolicLink = "Symbolic link";

    private const long Kibibyte = 1024;
    private const long Mebibyte = Kibibyte * Kibibyte;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A scope button's accessible name: it says which of the two is pressed (section 10.4).</summary>
    public static string ScopeName(string label, bool selected) => selected ? $"{label}, selected" : label;

    /// <summary>The sentence in place of the list, or empty when there is one.</summary>
    public static string ForEmpty(ChangesEmpty why, ChangesScope scope, RecordingState recording) => why switch
    {
        ChangesEmpty.None => string.Empty,
        ChangesEmpty.Scratchpad => "The Scratchpad has no repository, so Saffron keeps no record of changes here.",
        ChangesEmpty.NotARepository => "This folder is not a git repository Saffron can use, so changes are not recorded.",
        ChangesEmpty.GitUnavailable => "Saffron cannot run git, so changes are not recorded. See Settings, Providers.",
        ChangesEmpty.NothingRecorded => recording == RecordingState.Recording ? "Recording the starting point…" : "Nothing has been recorded for this thread yet.",
        ChangesEmpty.NoRoundYet => "Changes appear when this turn ends.",
        ChangesEmpty.NoChanges => scope == ChangesScope.ThisRound ? "No changes in this round." : "No changes yet.",
        ChangesEmpty.TooLargeToList => "Too many files changed to list.",
        _ => Unreadable,
    };

    /// <summary>
    /// The one line above the file list, and whether it is drawn in the danger ink. A failed recording is said whenever
    /// the thread records at all; the other two only beside a list or "no changes", where they describe what is shown.
    /// </summary>
    public static (string Text, bool IsDanger) Status(ChangesSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        bool records = snapshot.Empty is not (ChangesEmpty.Scratchpad or ChangesEmpty.NotARepository or ChangesEmpty.GitUnavailable);
        if (records && snapshot.Recording == RecordingState.Failed)
        {
            return (NotRecorded, true);
        }

        if (snapshot.Empty is not (ChangesEmpty.None or ChangesEmpty.NoChanges))
        {
            return (string.Empty, false);
        }

        return snapshot.Recording == RecordingState.Recording ? (Recording, false)
            : snapshot.ThreadIsWorking ? (LastFinishedRound, false)
            : (string.Empty, false);
    }

    /// <summary>The lines under the file list, one per note, My checkout's last (section 10.2).</summary>
    public static IReadOnlyList<string> Notes(ChangesNotes notes, bool sharedFolder, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(notes);
        List<string> lines = [];
        if (notes.RecordedFrom is { } from)
        {
            lines.Add(string.Create(Invariant, $"Changes before {TimeZoneInfo.ConvertTime(from, zone):HH:mm} were not recorded."));
        }

        if (notes.OutsideChanges)
        {
            lines.Add("Includes changes made outside this thread.");
        }

        if (notes.Gap)
        {
            lines.Add("Includes earlier turns whose changes could not be recorded on their own.");
        }

        string[] skips =
        [
            .. Skip(notes.SkippedLarge, "file too large to record.", "files too large to record."),
            .. Skip(notes.SkippedNested, "nested repository is not recorded.", "nested repositories are not recorded."),
            .. Skip(notes.SkippedOther, "other file could not be recorded.", "other files could not be recorded."),
        ];
        if (skips.Length > 0)
        {
            lines.Add(string.Join(' ', skips));
        }

        if (sharedFolder)
        {
            lines.Add("Everything that changed in this folder since the thread began.");
        }

        return lines;
    }

    /// <summary>The list's last row when it was cut at the file bound (section 8.3).</summary>
    public static string MoreFiles(int count) => string.Create(Invariant, $"and {count:N0} more {(count == 1 ? "file" : "files")}");

    /// <summary>The note lines under a file's "@@ path" line, from its header alone (X2d-0-2): none for ordinary text.</summary>
    public static IReadOnlyList<string> ForFile(FileDiffHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return header.Kind switch
        {
            FileDiffKind.Text => header.IsLink ? [SymbolicLink] : [],
            FileDiffKind.Binary => [Binary(header.OldBytes, header.NewBytes)],
            FileDiffKind.TooLarge => [(header.NewBytes ?? header.OldBytes) is { } bytes ? $"Too large to show. {Size(bytes)}." : "Too large to show."],
            FileDiffKind.ModeOnly => [$"Mode changed from {header.OldMode} to {header.NewMode}"],
            FileDiffKind.NestedRepository => ["A nested repository: not shown"],
            FileDiffKind.Empty => ["Empty file"],
            _ => [Unreadable],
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

    /// <summary>"A", "M" or "D": the mark at the row's left (Main.dc.html lines 198 to 200; D is PLACEHOLDER, DQ-65).</summary>
    public static string Mark(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "A",
        ChangeKind.Deleted => "D",
        _ => "M",
    };

    /// <summary>A file row's accessible name: "Modified, src/core/session.ts" (section 10.4).</summary>
    public static string FileName(ChangeKind kind, string path)
    {
        string word = kind switch
        {
            ChangeKind.Added => "Added",
            ChangeKind.Deleted => "Deleted",
            _ => "Modified",
        };
        return $"{word}, {path}";
    }

    /// <summary>A diff line's accessible name, its kind first: "Added: provider: Provider," (section 10.4).</summary>
    public static string LineName(DiffRowKind kind, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string said = text.Trim() is { Length: > 0 } trimmed ? trimmed : "blank line";
        return kind switch
        {
            DiffRowKind.FileHeader => $"Changes in {said}",
            DiffRowKind.Hunk => $"Section: {said}",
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
