using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The isolation canary's repository and worktree (feature 0004, section 7.1; X2c-A3, X2c-B7), as the delegate the heads
/// give the adapter (<c>ClaudeCodeOptions.MakeCanaryRepository</c>): the repository made from what is planted in its folder,
/// one commit with Saffron's fixed identity, then a linked worktree on the given branch from that commit. Everything is in
/// Saffron's own preflight folder; never a user's repository.
/// </summary>
public static class CanaryRepository
{
    /// <summary>The record's name for the canary's worktree: it is no thread's.</summary>
    internal const string WorktreeOwner = "canary";

    /// <summary>
    /// Arguments: the repository's folder (planted, with no <c>.git</c>), the worktree's folder (absent), the branch, the
    /// token. True when both were made; false when git is missing or refused one of the steps. Whatever is half made is the
    /// adapter's to delete with the canary's folder.
    /// </summary>
    public static Func<string, string, string, CancellationToken, Task<bool>> Maker(IGitTool git)
    {
        ArgumentNullException.ThrowIfNull(git);
        return async (repository, worktree, branch, cancellationToken) =>
        {
            try
            {
                RepositoryFacts facts = await git.MakeCanaryRepositoryAsync(repository, cancellationToken).ConfigureAwait(false);
                await git.AddWorktreeAsync(facts, WorktreeOwner, worktree, branch, "refs/heads/" + (facts.CurrentBranch ?? GitCommands.CanaryBranch), cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (GitOperationException)
            {
                return false;
            }
        };
    }
}
