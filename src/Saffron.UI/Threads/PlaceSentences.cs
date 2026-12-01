using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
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

    /// <summary>PLACEHOLDER (DQ-57): My checkout's warning in the location list; the last sentence is Z-3's.</summary>
    public static string CheckoutWarning(ProviderWords words) =>
        $"The agent edits your files directly. Nothing is kept to undo it yet. Commands don't run here with this version of {words.Runtime}.";

    /// <summary>PLACEHOLDER (DQ-53): why New worktree is not offered, in place of the runs line.</summary>
    public static string ForUnavailable(WorktreeUnavailable reason) => reason switch
    {
        WorktreeUnavailable.NotARepository => "This folder isn't a git repository, so it runs in My checkout.",
        WorktreeUnavailable.GitMissing => "Saffron can't find git, so this project runs in My checkout.",
        WorktreeUnavailable.GitRefused => "Saffron won't run the git it found, so this project runs in My checkout.",
        WorktreeUnavailable.RepositoryUnsupported => "Saffron can't make worktrees of this repository, so it runs in My checkout.",
        WorktreeUnavailable.NoCommits => "This repository has no commits to start a worktree from, so it runs in My checkout.",
        _ => "New worktree needs the project's folder.",
    };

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

    /// <summary>In place of the composer when a project's folder is missing (DQ-51).</summary>
    public static string ProjectMissing(string displayPath) => displayPath.Length > 0
        ? $"This project's folder isn't at {displayPath} any more. Put it back, or remove the project."
        : "This project's folder isn't where it was any more. Put it back, or remove the project.";

    /// <summary>A side-panel project row's accessible name (section 9.5).</summary>
    public static string ProjectRowName(string name, bool missing) => missing ? $"{name}, folder missing" : name;

    /// <summary>The header chip's drawn text (section 9.3): the branch and "worktree" as drawn, "my checkout", or the place's label.</summary>
    public static string ChipText(ThreadLocation location) => location.Workspace switch
    {
        WorkspaceKind.Worktree => $"{location.Branch} · worktree",
        WorkspaceKind.Checkout => MyCheckoutChip,
        _ => location.Label,
    };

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
    public static DialogRequest DeleteDialog(string threadTitle, DeletionPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        DialogButton cancel = new(Cancel, DialogButtonKind.Ghost);
        return prompt.HasWorktree
            ? new DialogRequest(
                DeleteTitle,
                [new DialogRun(threadTitle, DialogRunStyle.Strong), new DialogRun(DeleteWorktreeBody)],
                DeleteWarnings(prompt),
                [cancel, new DialogButton(DeleteThreadKeepWorktree, DialogButtonKind.Raised), new DialogButton(DeleteThreadAndWorktree, DialogButtonKind.Danger)],
                FocusedButton: 0,
                CancelButton: 0,
                DialogWidth.Wide)
            : new DialogRequest(
                DeleteTitle,
                [new DialogRun(threadTitle, DialogRunStyle.Strong), new DialogRun(DeletePlainBody)],
                [],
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

        List<IReadOnlyList<DialogRun>> rows = [];
        if (!prompt.RepositoryReachable)
        {
            rows.Add([new DialogRun("The branch stays in the repository, which Saffron cannot reach.")]);
        }

        if (prompt.ChangesUnknown)
        {
            // Review F3 (X2c-I10): git was not run in the worktree. PLACEHOLDER wording (DQ-50).
            rows.Add([new DialogRun("Saffron couldn't check this worktree for changes; removing it may lose some.")]);
        }
        else if (prompt.UncommittedChanges > 0)
        {
            rows.Add([new DialogRun(prompt.UncommittedChanges == 1
                ? "The worktree has 1 change that isn't committed."
                : string.Create(CultureInfo.InvariantCulture, $"The worktree has {prompt.UncommittedChanges} changes that aren't committed."))]);
        }

        if (prompt.CommitsAhead > 0 && prompt.Branch is { } branch)
        {
            string commits = prompt.CommitsAhead == 1
                ? " has 1 commit that isn't on any other branch."
                : string.Create(CultureInfo.InvariantCulture, $" has {prompt.CommitsAhead} commits that aren't on any other branch.");
            rows.Add([new DialogRun("Branch "), new DialogRun(branch, DialogRunStyle.Mono), new DialogRun(commits)]);
        }

        return [.. rows.Take(MaxDeleteWarnings)];
    }

    private const int MaxDeleteWarnings = 2;
}
