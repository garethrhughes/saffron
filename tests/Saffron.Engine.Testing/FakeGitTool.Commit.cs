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

    public Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(paths);
        lock (_gate)
        {
            _calls.Add("commit");
            if (CommitRefusal is GitCommitRefused refused)
            {
                CommitRefusal = null;
                return Task.FromResult<GitCommitOutcome>(refused);
            }

            string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(message + _commits.Count)))[..40];
            _commits.Add(new FakeCommit(place, [.. paths.Select(path => Encoding.UTF8.GetString(path.Span))], message, id));
            return Task.FromResult<GitCommitOutcome>(new GitCommitMade(id, place.Branch ?? "main"));
        }
    }
}

/// <summary>A commit the fake made: where, which paths (as text) and the message.</summary>
public sealed record FakeCommit(CommitPlace Place, IReadOnlyList<string> Paths, string Message, string Commit);
