using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Commits;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// Every sentence the UI writes about where a thread runs: projects, the location and base chips, the header's
/// chip and the delete prompt (feature 0004, section 9). The engine sends codes; the words are here. Each one with
/// no frame is a PLACEHOLDER for the designer question named beside it.
/// </summary>
public static class PlaceSentences
{
    public const string NewWorktree = "New worktree";
    public const string MyCheckout = "My checkout";
    public const string Scratchpad = "Scratchpad";
    public const string InA = "in a";
    public const string From = "from";
    public const string OpenFolder = "Open folder…";

    /// <summary>Under an empty Scratchpad (DQ-19).</summary>
    public const string NoThreadsYet = "No threads yet";

    /// <summary>The ghost button in place of a missing project's composer (DQ-51).</summary>
    public const string RemoveProject = "Remove project";
    public const string RemoveFromList = "Remove from list";

    /// <summary>The label after a missing project's name in the side panel (DQ-51): 10px, upper case, warn.</summary>
    public const string Missing = "Missing";

    /// <summary>Under the composer while a New worktree thread's worktree is being made (DQ-54).</summary>
    public const string MakingWorktree = "Making a worktree…";

    /// <summary>Added to <see cref="MakingWorktree"/> after five seconds (DQ-54).</summary>
    public const string LargeCheckouts = "Large checkouts can take a minute.";

    /// <summary>The spinning Start thread's accessible name (DQ-54; Projects.dc.html).</summary>
    public const string MakingWorktreeName = "Making a worktree";

    /// <summary>The location chip when the agent can only work in the project folder (DQ-53).</summary>
    public const string InThisFolder = "In this folder";

    /// <summary>The project list's last row (DQ-8, DQ-48).</summary>
    public const string OpenFolderChoice = "Open folder…";

    /// <summary>The popovers' names and section labels (DQ-48; Projects.dc.html).</summary>
    public const string ProjectsList = "Projects";
    public const string LocationList = "Where it runs";
    public const string BaseList = "Base branch";
    public const string LocalSection = "Local";
    public const string RemoteSection = "Remote";

    /// <summary>The second lines of the lists (DQ-48; Projects.dc.html).</summary>
    public const string ScratchpadDetail = "A folder of its own, no git";
    public const string NewWorktreeDetail = "Its own branch from the base. Your checkout isn't touched.";

    /// <summary>The header chip's text for a My checkout thread, as the frames write chip text in lower case (section 9.3).</summary>
    public const string MyCheckoutChip = "my checkout";

    /// <summary>The delete dialog's buttons for a worktree thread (frame Dialogs, DQ-50).</summary>
    public const string DeleteThreadAndWorktree = "Delete thread and worktree";
    public const string DeleteThreadKeepWorktree = "Delete thread, keep worktree";

    /// <summary>The delete dialog's title, its other two buttons, and the menu item that opens it (frame Dialogs, DQ-23).</summary>
    public const string DeleteTitle = "Delete this thread?";
    public const string Delete = "Delete";
    public const string Cancel = "Cancel";
    public const string DeleteThreadItem = "Delete thread…";

    /// <summary>After the thread's title in the dialog for a thread with no worktree (DQ-23).</summary>
    public const string DeletePlainBody = ". Its messages and the files Saffron kept for it go. This can't be undone.";

    /// <summary>After the thread's title in the dialog for a worktree thread (DQ-50).</summary>
    public const string DeleteWorktreeBody = " runs in its own worktree. Your project's folder isn't touched either way.";

    /// <summary>The location chip's choice in words.</summary>
    public static string LocationLabel(WorkspaceKind kind) => kind == WorkspaceKind.Worktree ? NewWorktree : MyCheckout;

    /// <summary>DQ-57: My checkout's warning in the location list, with the warn triangle; the last sentence goes when Z-3 is fixed.</summary>
    public static string CheckoutWarning(ProviderWords words) =>
        $"Edits your files directly, with nothing kept to undo them. Commands don't run here with this {words.Runtime} version.";

    /// <summary>
    /// Why New worktree is not offered: one line under the chips (DQ-53, and its three further reasons in the delta of
    /// 2026-12-07). A missing project says DQ-51's sentence, with where its folder was when known.
    /// </summary>
    public static string ForUnavailable(WorktreeUnavailable reason, string projectPath = "") => reason switch
    {
        WorktreeUnavailable.NotARepository => "Not a git repository, so the agent works in this folder directly.",
        WorktreeUnavailable.GitMissing => $"Git wasn't found, so the agent works in this folder directly. Install git {GitRequirements.Floor} or later.",
        WorktreeUnavailable.GitRefused => "Saffron won't run the git it found. See Providers.",
        WorktreeUnavailable.RepositoryUnsupported => "Saffron can't make worktrees in this kind of repository, so the agent works in this folder directly.",
        WorktreeUnavailable.NoCommits => "This repository has no commits yet, so there's nothing to make a worktree from. Make a first commit, or work in this folder.",
        _ => ProjectMissingSentence(projectPath),
    };

    private static string ProjectMissingSentence(string projectPath)
    {
        (string lead, string path, string tail) = ProjectMissingRuns(projectPath, inThread: false);
        return lead + path + tail;
    }

    /// <summary>Why a folder was not opened as a project, under Open folder (DQ-55, DQ-60).</summary>
    /// <param name="openAs">For a folder already open: its project's name.</param>
    public static string ForRefusal(ProjectRefusal refusal, string? openAs = null) => refusal switch
    {
        ProjectRefusal.NotAFolder => "Saffron couldn't read that folder.",
        ProjectRefusal.NotYours => "That folder isn't yours, so Saffron won't open it.",
        ProjectRefusal.TooBroad => "That's too broad a folder. Pick a project folder inside it.",
        ProjectRefusal.SaffronData => "That's Saffron's own data folder.",
        _ when openAs is not null => $"That folder is already open as {openAs}.",
        _ => "That folder is already open.",
    };

    /// <summary>The danger button in place of the composer in a thread whose project's folder is missing (delta 2026-12-07, Projects).</summary>
    public const string DeleteThisThread = "Delete this thread…";

    /// <summary>
    /// In place of the composer when a project's folder is missing (DQ-51), in three runs: the path is drawn in Geist
    /// Mono. In a thread it ends "Put it back to carry on, or delete this thread." (delta 2026-12-07, Projects); in the
    /// new-thread form, where the project can be removed, "Put it back, or remove the project.".
    /// </summary>
    public static (string Lead, string Path, string Tail) ProjectMissingRuns(string displayPath, bool inThread)
    {
        string end = inThread ? "Put it back to carry on, or delete this thread." : "Put it back, or remove the project.";
        return displayPath.Length > 0
            ? ("This project's folder isn't at ", displayPath, $" any more. {end}")
            : ($"This project's folder isn't where it was any more. {end}", string.Empty, string.Empty);
    }

    /// <summary>
    /// A base branch's age in the base list (DQ-48; delta 2026-12-07, popover and menus): "now" under a minute, then
    /// "12 min", "3 h", "2 d", "5 w", and from eight weeks the date in <paramref name="zone"/> ("12 Oct"), with the year
    /// when it is another year's ("12 Oct 2025", as DQ-84 writes a date). Empty when unknown.
    /// </summary>
    public static string Age(DateTimeOffset? committed, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (committed is not { } at)
        {
            return string.Empty;
        }

        TimeSpan age = now - at;
        return age switch
        {
            { TotalMinutes: < 1 } => "now",
            { TotalHours: < 1 } => Unit((int)age.TotalMinutes, "min"),
            { TotalDays: < 1 } => Unit((int)age.TotalHours, "h"),
            { TotalDays: < DaysPerWeek } => Unit((int)age.TotalDays, "d"),
            { TotalDays: < WeeksShown * DaysPerWeek } => Unit((int)(age.TotalDays / DaysPerWeek), "w"),
            _ => Date(TimeZoneInfo.ConvertTime(at, zone), TimeZoneInfo.ConvertTime(now, zone)),
        };
    }

    private const int DaysPerWeek = 7;

    /// <summary>Weeks are counted below eight, up to "7 w"; from eight weeks, the date (DQ-103).</summary>
    private const int WeeksShown = 8;

    private static string Date(DateTimeOffset at, DateTimeOffset now) => at.ToString(
        at.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Unit(int count, string unit) => string.Create(CultureInfo.InvariantCulture, $"{count} {unit}");

    /// <summary>A side-panel project row's accessible name (section 9.5).</summary>
    public static string ProjectRowName(string name, bool missing) => missing ? $"{name}, folder missing" : name;

    /// <summary>The longest branch the header chip draws whole (DQ-80, frame ThreadHeader).</summary>
    public const int ChipBranchLength = 24;

    /// <summary>The id at the end of a branch Saffron names, which a cut keeps (frame ThreadHeader: "…-3fa2c1").</summary>
    private const int BranchIdLength = 6;

    private const string Ellipsis = "\u2026";
    private const string WorktreeSuffix = "· worktree";

    /// <summary>
    /// The header chip's drawn text (section 9.3; DQ-80): a worktree's branch, cut in the middle to
    /// <see cref="ChipBranchLength"/>, "my checkout", or the place's label. A worktree's "· worktree" is
    /// <see cref="ChipSuffix"/>, drawn after it in the secondary ink.
    /// </summary>
    public static string ChipText(ThreadLocation location) => location.Workspace switch
    {
        WorkspaceKind.Worktree => CutBranch(location.Branch ?? string.Empty),
        WorkspaceKind.Checkout => MyCheckoutChip,
        _ => location.Label,
    };

    /// <summary>"· worktree" after a worktree's branch (frame ThreadHeader); empty for any other place.</summary>
    public static string ChipSuffix(ThreadLocation location) => location.Workspace == WorkspaceKind.Worktree ? WorktreeSuffix : string.Empty;

    /// <summary>
    /// The chip's tooltip (DQ-80): the whole branch and its base, then the folder's path, which the header no longer
    /// draws. A Scratchpad thread's is its label.
    /// </summary>
    public static string ChipTooltip(ThreadLocation location)
    {
        string place = location.Workspace switch
        {
            WorkspaceKind.Worktree when location.BaseBranch is { } baseBranch => $"{location.Branch} {WorktreeSuffix}, {From} {baseBranch}",
            WorkspaceKind.Worktree => $"{location.Branch} {WorktreeSuffix}",
            WorkspaceKind.Checkout => MyCheckoutChip,
            _ => location.Label,
        };
        return location.DisplayPath is { Length: > 0 } path ? $"{place}\n{path}" : place;
    }

    /// <summary>
    /// A branch cut in the middle to <see cref="ChipBranchLength"/> characters (DQ-80): its start, cut back to the last
    /// separator, an ellipsis, and its 6-character id with the separator before it. A shorter branch is whole.
    /// </summary>
    public static string CutBranch(string branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (branch.Length <= ChipBranchLength)
        {
            return branch;
        }

        int tailLength = IsSeparator(branch[^(BranchIdLength + 1)]) ? BranchIdLength + 1 : BranchIdLength;
        string head = branch[..(ChipBranchLength - Ellipsis.Length - tailLength)];
        int separator = head.LastIndexOfAny(['-', '/', '_', '.']);
        if (separator > 0)
        {
            head = head[..(separator + 1)];
        }

        return head + Ellipsis + branch[^tailLength..];
    }

    private static bool IsSeparator(char character) => character is '-' or '/' or '_' or '.';

    /// <summary>The header chip's accessible name: the place in words, with a worktree's base (O-12).</summary>
    public static string ChipName(ThreadLocation location) => location.Workspace switch
    {
        WorkspaceKind.Worktree when location.BaseBranch is { } baseBranch => $"Worktree on branch {location.Branch} from {baseBranch}",
        WorkspaceKind.Worktree => $"Worktree on branch {location.Branch}",
        WorkspaceKind.Checkout => $"My checkout: the agent works in {location.Label}'s own folder",
        _ => location.Label,
    };

    /// <summary>
    /// The dialog deleting a thread asks (frame Dialogs). It always asks; focus starts on Cancel, which Escape also
    /// answers. A worktree thread's offers three answers and its warnings, in the frame's wider dialog (DQ-50, DQ-62);
    /// any other thread's offers Delete (DQ-23). The buttons are in the order drawn, the most destructive at the right.
    /// </summary>
    /// <param name="shells">What runs in the thread's shells, which is ended with it (feature 0045, AC-5); empty for nothing.</param>
    public static DialogRequest DeleteDialog(string threadTitle, DeletionPrompt prompt, string shells = "")
    {
        IReadOnlyList<DialogRun>[] running = string.IsNullOrEmpty(shells) ? [] : [[new DialogRun(shells)]];
        ArgumentNullException.ThrowIfNull(prompt);
        DialogButton cancel = new(Cancel, DialogButtonKind.Ghost);
        return prompt.HasWorktree
            ? new DialogRequest(
                DeleteTitle,
                [new DialogRun(threadTitle, DialogRunStyle.Strong), new DialogRun(DeleteWorktreeBody)],
                [.. running, .. DeleteWarnings(prompt)],
                prompt.RemovalRefused
                    ? [cancel, new DialogButton(DeleteThreadKeepWorktree, DialogButtonKind.Danger)]
                    : [cancel, new DialogButton(DeleteThreadKeepWorktree, DialogButtonKind.Raised), new DialogButton(DeleteThreadAndWorktree, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0,
                prompt.RemovalRefused ? DialogWidth.Medium : DialogWidth.Wide)
            : new DialogRequest(
                DeleteTitle,
                [new DialogRun(threadTitle, DialogRunStyle.Strong), new DialogRun(DeletePlainBody)],
                running,
                [cancel, new DialogButton(Delete, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0);
    }

    /// <summary>
    /// At most two warning rows in a worktree thread's delete dialog, most serious first (DQ-50, DQ-62). The commits are
    /// counted ahead of the worktree's base, not "on no other branch" as the frame words it: that is another git query
    /// (build review, decisions taken). The repository out of reach and the changes not checked keep slice 2c's words.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<DialogRun>> DeleteWarnings(DeletionPrompt? prompt)
    {
        if (prompt is not { HasWorktree: true })
        {
            return [];
        }

        if (prompt.RemovalRefused)
        {
            // Issue #48 (DQ-279). The worktree stays, so nothing in it can be lost and no other row is needed.
            return [WorktreeRefusals.Stays(prompt.RefusedSetting)];
        }

        List<IReadOnlyList<DialogRun>> rows = [];
        if (!prompt.RepositoryReachable)
        {
            rows.Add([new DialogRun("The branch stays in the repository, which Saffron cannot reach.")]);
        }

        if (prompt.SettingsInProject)
        {
            // Owner, 2026-12-23 (DQ-285). The branch stays, so its commits are not lost and need no row.
            rows.Add([new DialogRun(WorktreeRefusals.WithoutGit)]);
        }

        if (prompt.ChangesUnknown)
        {
            // Review F3 (X2c-I10): git was not run in the worktree. PLACEHOLDER wording (DQ-50).
            rows.Add([new DialogRun("Saffron couldn't check this worktree for changes; removing it may lose some.")]);
        }
        else if (LostWithTheWorktree(prompt.UncommittedChanges, prompt.CommitsOnNoBranch) is { Length: > 0 } lost)
        {
            rows.Add([new DialogRun($"The worktree has {lost}.")]);
        }

        if (!prompt.SettingsInProject && prompt.CommitsAheadUnknown && prompt.Branch is { } uncounted)
        {
            // Provisional (DQ-608).
            rows.Add([new DialogRun("Saffron couldn't count the commits on branch "), new DialogRun(uncounted, DialogRunStyle.Mono), new DialogRun("; deleting it may lose some.")]);
        }
        else if (!prompt.SettingsInProject && prompt.CommitsAhead > 0 && prompt.Branch is { } branch)
        {
            string commits = prompt.CommitsAhead == 1
                ? " has 1 commit that isn't on any other branch."
                : string.Create(CultureInfo.InvariantCulture, $" has {prompt.CommitsAhead} commits that aren't on any other branch.");
            rows.Add([new DialogRun("Branch "), new DialogRun(branch, DialogRunStyle.Mono), new DialogRun(commits)]);
        }

        return [.. rows.Take(MaxDeleteWarnings)];
    }

    /// <summary>One row for both, as a second would take the branch's place. The commits' words are provisional (DQ-594).</summary>
    private static string LostWithTheWorktree(int changes, int commits) => string.Join(", and ", new[]
    {
        changes == 1 ? "1 change that isn't committed" : changes > 1 ? string.Create(CultureInfo.InvariantCulture, $"{changes} changes that aren't committed") : string.Empty,
        commits == 1 ? "1 commit that isn't on any branch" : commits > 1 ? string.Create(CultureInfo.InvariantCulture, $"{commits} commits that aren't on any branch") : string.Empty,
    }.Where(part => part.Length > 0));

    private const int MaxDeleteWarnings = 2;
}
