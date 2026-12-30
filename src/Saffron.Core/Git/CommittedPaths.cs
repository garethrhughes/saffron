namespace Saffron.Core.Git;

/// <summary>How the listing of the last commit's files went (feature 0051, AC-3).</summary>
public enum CommittedPathsState
{
    /// <summary>The whole list.</summary>
    Listed,

    /// <summary>There is no commit to list: git can't be run, or <c>HEAD</c> names none.</summary>
    NoCommit,

    /// <summary>The list is over the most bytes.</summary>
    Cut,

    /// <summary>Git did not end in time.</summary>
    Late,

    /// <summary>Git failed: a tree that is missing in a partial clone, a folder the commit doesn't hold.</summary>
    Failed,
}

/// <summary>The names the last commit holds in the opened folder, or why there are none: a list is whole or it is not used.</summary>
/// <param name="Paths">Relative to the opened folder, '/'-separated, as git ordered them.</param>
/// <param name="NotText">How many names were dropped because they aren't valid UTF-8.</param>
public sealed record CommittedPaths(CommittedPathsState State, IReadOnlyList<string> Paths, int NotText)
{
    public static CommittedPaths None(CommittedPathsState state) => new(state, [], NotText: 0);

    /// <summary>From a walk of the disk where there is no commit: folders that couldn't be listed. Always 0 for a commit's list.</summary>
    public int Unlisted { get; init; }

    /// <summary>From a walk: of <see cref="NotText"/>, those that are folders. Always 0 for a commit's list, which has files only.</summary>
    public int FoldersNotText { get; init; }
}
