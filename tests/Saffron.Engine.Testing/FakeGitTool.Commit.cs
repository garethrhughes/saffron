using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// A commit in memory (feature 0020, section 3): every commit asked for is remembered with its place, paths and message, and
/// answered with a made-up id, or with <see cref="CommitRefusal"/> once when it is set.
/// </summary>
public sealed partial class FakeGitTool
{
    private readonly List<FakeCommit> _commits = [];

    /// <summary>When set, the next <see cref="CommitAsync"/> is refused with it and commits nothing.</summary>
    public GitCommitRefused? CommitRefusal { get; set; }

    /// <summary>Every commit made, in order.</summary>
    public IReadOnlyList<FakeCommit> Commits => Locked(() => (IReadOnlyList<FakeCommit>)[.. _commits]);

    /// <summary>What <see cref="ReadHooksAsync"/> answers: by default no hook, and none inside the work tree.</summary>
    public HooksFacts Hooks { get; set; } = new(WillRun: false, HooksFacts.Outside);

    public Task<HooksFacts> ReadHooksAsync(CommitPlace place, CancellationToken cancellationToken) => Task.FromResult(Locked(() => Hooks));

    /// <summary>What <see cref="ReadCommittedFileAsync"/> finds at HEAD, by path from the work tree's top (feature 0026, round 3).</summary>
    public Dictionary<string, string> CommittedFiles { get; } = new(StringComparer.Ordinal);

    /// <summary>Asked before each read of a committed file; false makes it find none.</summary>
    public Func<bool>? BeforeCommittedRead { get; set; }

    /// <summary>True: HEAD cannot be read, so no committed file is found.</summary>
    public bool HeadUnreadable { get; set; }

    public Task<CommittedFile> ReadCommittedFileAsync(SnapshotPlace place, string path, int mostBytes, CancellationToken cancellationToken) =>
        Task.FromResult(Locked(() => BeforeCommittedRead?.Invoke() is false || HeadUnreadable ? CommittedFile.NoCommit
            : new CommittedFile(HeadRead: true, CommittedFiles.TryGetValue(path, out string? text) ? Encoding.UTF8.GetBytes(text) : null)));

    /// <summary>What <see cref="ListCommittedPathsAsync"/> answers (feature 0051); by default there is no commit to list.</summary>
    public CommittedPaths CommittedPaths { get; set; } = CommittedPaths.None(CommittedPathsState.NoCommit);

    /// <summary>When set, what it answers for a repository; null for <see cref="CommittedPaths"/>.</summary>
    public Func<RepositoryFacts, CommittedPaths?>? CommittedPathsOf { get; set; }

    public Task<CommittedPaths> ListCommittedPathsAsync(RepositoryFacts repository, int mostBytes, TimeSpan limit, CancellationToken cancellationToken) =>
        Task.FromResult(Locked(() => CommittedPathsOf?.Invoke(repository) ?? CommittedPaths));

    public async Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CommitOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        if (options.StillTheTree is { } still && !await still(cancellationToken).ConfigureAwait(false))
        {
            return new GitCommitRefused(CommitCodes.TreeChanged, Reason: null);
        }

        lock (_gate)
        {
            _calls.Add("commit");
            if (CommitRefusal is GitCommitRefused refused)
            {
                CommitRefusal = null;
                return refused;
            }

            string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(message + _commits.Count)))[..40];
            _commits.Add(new FakeCommit(place, [.. paths.Select(path => Encoding.UTF8.GetString(path.Span))], message, id, options));
            return new GitCommitMade(id, place.Branch ?? "main") { HooksRan = options.RunHooks };
        }
    }
}

/// <summary>A commit the fake made: where, which paths (as text), the message and how it was asked for.</summary>
public sealed record FakeCommit(CommitPlace Place, IReadOnlyList<string> Paths, string Message, string Commit, CommitOptions Options);
