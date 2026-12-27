using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.UI.Commits;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// A worktree Saffron won't make, remove or look into, in the parts CommitMessages draws (DQ-279, DQ-285). The sentences carry security facts, so they are written twice:
/// as built, whole, and as the frame (<see cref="SecurityWords.Worktrees"/> says which is shown).
/// </summary>
public static class WorktreeRefusals
{
    private const string Kept = "Your text is kept.";

    // Where a built sentence says what happened, its first part ends.
    private static readonly string[] Ends = ["Saffron made no worktree. ", "No worktree was made. "];

    /// <summary>Why no worktree was made for a new thread; null when the line under the chips says it (DQ-54).</summary>
    public static RefusalText? ForStart(SendBlock block, string? setting, ProviderWords words) => ForStart(block, setting, words, SecurityWords.Worktrees);

    internal static RefusalText? ForStart(SendBlock block, string? setting, ProviderWords words, bool framesWords)
    {
        RefusalText? refusal = block switch
        {
            SendBlock.WorktreeHooks when framesWords => new(
                "No worktree was made: an agent could change a git hook of yours.",
                $"Set it in a git settings file of yours outside the project, and keep what it runs outside too. Or choose My checkout. {Kept}",
                "The hook is set in this project's folder or its repository's own settings, or runs something in that folder. Git would run it as you, outside the sandbox."),
            SendBlock.WorktreeFilters when framesWords => new(
                "No worktree was made: an agent could change a filter git runs.",
                $"Use a script outside the project instead (for python -m, add -P or -I). Or choose My checkout. {Kept}",
                "The filter, or the core.sshCommand or core.askPass it may use, is in a folder an agent can change, or takes its code from there. Git would run it as you, outside the sandbox."),
            SendBlock.WorktreeProgramLeftOut when framesWords => new(
                "No worktree was made: git couldn't find a program it runs.",
                $"Install it outside the project, or give the full path of one that is. {Kept}",
                CommitRefusals.ProgramLeftOutWhy),
            SendBlock.WorktreeSettings when framesWords => new(
                "No worktree was made: an agent could change your git settings.",
                $"Choose My checkout for this thread, or, if the file is outside the project, write its path in full. {Kept}",
                "Your git settings file, or a file it includes, is in this project, or is named in a way Saffron can't follow (such as ~name/)."),
            SendBlock.WorktreeHooks or SendBlock.WorktreeFilters or SendBlock.WorktreeProgramLeftOut or SendBlock.WorktreeSettings => AsBuilt(RunSentences.ForBlock(block, words)!),
            _ => null,
        };
        return refusal is null || setting is null ? refusal : refusal with { Setting = CommitSentences.Visible(setting) };
    }

    /// <summary>The delete question's line for a worktree a hook keeps (issue #48).</summary>
    internal static IReadOnlyList<DialogRun> Stays(string? setting, bool framesWords) => !framesWords
        ? [new DialogRun("Saffron can't remove this worktree: a git hook (hook.<name>.command) is set in the project's folder or its repository's own settings, or runs something in the project's folder or the worktree. To remove the worktree too, cancel and change that hook first.")]
        : setting is null
            ? [new DialogRun("Its worktree stays: an agent could change a git hook of yours that would run. To remove it too, cancel and change that hook first.")]
            :
            [
                new DialogRun("Its worktree stays: an agent could change a git hook of yours that would run. To remove it too, cancel and change "),
                new DialogRun(CommitSentences.Visible(setting), DialogRunStyle.Mono),
                new DialogRun(" first."),
            ];

    /// <summary>The delete question's line when the user's settings are in the project (owner, 2026-12-23): the folder goes without git, and the branch stays.</summary>
    internal static string WithoutGit(bool framesWords) => framesWords
        ? "Saffron deletes the worktree's folder without git, and its branch stays. Your git settings file, or a file it includes, is in this project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/)."
        : "Your git settings file, or a file it includes, is in this project, where an agent could change it, or is named in a way Saffron can't follow (such as ~name/). So Saffron deletes the worktree's folder without git, and its branch stays.";

    /// <summary>A worktree kept after its merge for one of those reasons, in one line with the reason behind Why; null when the line says it whole.</summary>
    public static RefusalText? KeptAfterMerge(MergeWatchStatus status) => KeptAfterMerge(status, SecurityWords.Worktrees);

    internal static RefusalText? KeptAfterMerge(MergeWatchStatus status, bool framesWords)
    {
        if (!framesWords || status is not (MergeWatchStatus.KeptHooksReachTree or MergeWatchStatus.KeptFiltersReachTree or MergeWatchStatus.KeptSettingsInProject))
        {
            return null;
        }

        string reason = CommitSentences.MergeWatch(new MergeWatchLine(status))[CommitSentences.MergedBut.Length..];
        return new RefusalText("Merged, but the worktree is kept", why: $"{char.ToUpperInvariant(reason[0])}{reason[1..]}.", isWarning: true);
    }

    private static RefusalText AsBuilt(string sentence)
    {
        string end = Ends.First(marker => sentence.Contains(marker, StringComparison.Ordinal));
        int first = sentence.IndexOf(end, StringComparison.Ordinal) + end.Length;
        return new RefusalText(sentence[..(first - 1)], sentence[first..]);
    }
}
