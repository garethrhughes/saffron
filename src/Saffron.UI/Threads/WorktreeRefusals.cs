using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// A worktree Saffron won't make, remove or look into, in the parts CommitMessages draws (DQ-279, DQ-285), in the designer's words as infosec settled them (feature 0047,
/// round B).
/// </summary>
public static class WorktreeRefusals
{
    private const string Kept = "Your text is kept.";

    /// <summary>Why no worktree was made for a new thread; null when the line under the chips says it (DQ-54).</summary>
    public static RefusalText? ForStart(SendBlock block, string? setting)
    {
        RefusalText? refusal = block switch
        {
            SendBlock.WorktreeHooks => new(
                "No worktree was made: a git hook could run something an agent can change.",
                $"Set it in a git settings file of yours outside the project, and keep what it runs outside too. Or choose My checkout. {Kept}",
                "The hook is set in this project's folder or its repository's own settings, or runs something in that folder. Git would run it as you, outside the sandbox."),
            SendBlock.WorktreeFilters => new(
                "No worktree was made: an agent could change what git would run.",
                $"Use a script outside the project instead (for python -m, add -P or -I). Or choose My checkout. {Kept}",
                "The filter, or the core.sshCommand or core.askPass it may use, is in a folder an agent can change, or takes its code from there. Git would run it as you, outside the sandbox."),
            SendBlock.WorktreeProgramLeftOut => new(
                "No worktree was made: git couldn't find a program it runs.",
                $"{CommitRefusals.ProgramLeftOutWayOut} {Kept}",
                CommitRefusals.ProgramLeftOutWhy),
            SendBlock.WorktreeSettings => new(
                "No worktree was made: an agent could change your git settings.",
                $"Choose My checkout for this thread, or, if the file is outside the project, write its path in full. {Kept}",
                "Your git settings file, or a file it includes, is in this project, or is named in a way Saffron can't follow (such as ~name/)."),
            _ => null,
        };
        return refusal is null || setting is null ? refusal : refusal with { Setting = CommitSentences.Visible(setting) };
    }

    /// <summary>The delete question's line for a worktree a hook keeps (issue #48).</summary>
    internal static IReadOnlyList<DialogRun> Stays(string? setting) =>
    [
        new DialogRun("Its worktree stays: a git hook could run something an agent can change. To remove it too, cancel and move "),
        setting is null ? new DialogRun("that hook") : new DialogRun(CommitSentences.Visible(setting), DialogRunStyle.Mono),
        new DialogRun(", and what it runs, outside the project first."),
    ];

    /// <summary>The delete question's line when the user's settings are in the project (owner, 2026-12-23): the folder goes without git, and the branch stays.</summary>
    internal const string WithoutGit =
        "Saffron deletes the worktree's folder without git, and its branch stays. Your git settings file, or a file it includes, is in this project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/).";

    /// <summary>A worktree kept after its merge for one of those reasons, in one line with the reason behind Why; null when the line says it whole.</summary>
    public static RefusalText? KeptAfterMerge(MergeWatchStatus status)
    {
        if (status is not (MergeWatchStatus.KeptHooksReachTree or MergeWatchStatus.KeptFiltersReachTree or MergeWatchStatus.KeptSettingsInProject))
        {
            return null;
        }

        string reason = CommitSentences.MergeWatch(new MergeWatchLine(status))[CommitSentences.MergedBut.Length..];
        return new RefusalText("Merged, but the worktree is kept", why: $"{char.ToUpperInvariant(reason[0])}{reason[1..]}.", isWarning: true);
    }
}
