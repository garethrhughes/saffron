namespace Saffron.Core.Git;

/// <summary>The commits a push would send, by id and newest first, counted two ways (feature 0057, AC-2): an agent without the sandbox can change what the repository says of its remote.</summary>
/// <param name="FromStart">Since the thread started, without those Saffron itself pushed.</param>
/// <param name="FromRemote">Those the remote doesn't have, as last fetched. Null: nothing is known of the remote.</param>
public sealed record CommitsToSend(IReadOnlyList<string> FromStart, IReadOnlyList<string>? FromRemote)
{
    /// <summary>The most ids of each: one over it, and there are more.</summary>
    public const int Most = Contracts.Commits.OutsideCommits.MostCounted + 1;
}

/// <summary>One commit, as git holds it: nothing here is fit to draw or to log.</summary>
/// <param name="Subject">Its first paragraph as one line.</param>
/// <param name="Changes">Its files, from its first parent, or all it has when it has none. Null: not read.</param>
/// <param name="Differing">Every file that it and the tip hold otherwise, as a change from the tip to it. Null: not read.</param>
public sealed record CommitDetails(string Commit, string Subject, IReadOnlyList<ChangedEntry>? Changes, IReadOnlyList<ChangedEntry>? Differing);
