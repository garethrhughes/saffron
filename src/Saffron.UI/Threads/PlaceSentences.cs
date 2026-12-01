using System.Globalization;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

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

    /// <summary>The delete prompt's buttons for a worktree thread (section 4.5).</summary>
    public const string DeleteThreadAndWorktree = "Delete thread and worktree";
    public const string DeleteThreadKeepWorktree = "Delete thread, keep worktree";

    /// <summary>The delete prompt's question for a thread with no worktree (as slice 1 wrote it).</summary>
    public const string DeleteThreadQuestion = "Delete this thread and everything it stored?";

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

    /// <summary>The delete prompt's question (section 4.5).</summary>
    public static string DeleteQuestion(DeletionPrompt? prompt) => prompt is { HasWorktree: true }
        ? $"Delete this thread? Its worktree and the branch {prompt.Branch} can go too."
        : DeleteThreadQuestion;

    /// <summary>PLACEHOLDER (DQ-50): at most two warning lines under a worktree thread's delete prompt, most serious first.</summary>
    public static IReadOnlyList<string> DeleteWarnings(DeletionPrompt? prompt)
    {
        if (prompt is not { HasWorktree: true })
        {
            return [];
        }

        List<string> lines = [];
        if (!prompt.RepositoryReachable)
        {
            lines.Add("The branch stays in the repository, which Saffron cannot reach.");
        }

        if (prompt.ChangesUnknown)
        {
            // Review F3 (X2c-I10): git was not run in the worktree. PLACEHOLDER wording (DQ-50).
            lines.Add("Saffron couldn't check this worktree for changes; removing it may lose some.");
        }
        else if (prompt.HasUncommittedChanges)
        {
            lines.Add("The worktree has changes that are not committed; removing it loses them.");
        }

        if (prompt.CommitsAhead > 0)
        {
            string commits = prompt.CommitsAhead == 1 ? "1 commit" : string.Create(CultureInfo.InvariantCulture, $"{prompt.CommitsAhead} commits");
            string verb = prompt.CommitsAhead == 1 ? "is" : "are";
            lines.Add(prompt.BaseBranch is { } baseBranch
                ? $"The branch has {commits} that {verb} not on {baseBranch}."
                : $"The branch has {commits} that {verb} not on its base.");
        }

        return [.. lines.Take(MaxDeleteWarnings)];
    }

    private const int MaxDeleteWarnings = 2;
}
