namespace Saffron.Core.Git;

/// <summary>The commits of a branch by id, newest first, from two places (feature 0057, AC-2).</summary>
/// <param name="FromStart">Since the thread started, without those Saffron itself pushed: read so that no file of the repository's can hide one.</param>
/// <param name="FromRemote">What a push sends: those the remote doesn't have, as the repository says, which a command can change; all of them when it says nothing of the remote.</param>
public sealed record CommitsToSend(IReadOnlyList<string> FromStart, IReadOnlyList<string> FromRemote)
{
    /// <summary>Those of <see cref="FromRemote"/> that the start has already: from before the thread. None when there is more since the start than is counted, as they can't be told apart then.</summary>
    public IReadOnlyList<string> Earlier { get; init; } = [];

    /// <summary>The first parent of the oldest of <see cref="Earlier"/>; null when it has none, or there is no earlier one.</summary>
    public string? BeforeEarlier { get; init; }

    /// <summary>The most ids of each: one over it, and there are more.</summary>
    public const int Most = Contracts.Commits.OutsideCommits.MostCounted + 1;
}

/// <summary>One commit, as git holds it: nothing here is fit to draw or to log.</summary>
/// <param name="Subject">Its first paragraph as one line.</param>
/// <param name="Changes">Its files, from its first parent, or all it has when it has none. Null: not read.</param>
/// <param name="Differing">Every file that it and the tip hold otherwise, as a change from the tip to it. Null: not read.</param>
public sealed record CommitDetails(string Commit, string Subject, IReadOnlyList<ChangedEntry>? Changes, IReadOnlyList<ChangedEntry>? Differing);
