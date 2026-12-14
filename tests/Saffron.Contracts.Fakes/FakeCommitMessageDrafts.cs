using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The drafted commit message for the fixtures (feature 0020, AC-4; stream B's engine side is not built yet): <see cref="Draft"/>
/// for every thread, or a draft that could not be made when it is null. Each thread asked for is kept in <see cref="Asked"/>.
/// </summary>
public sealed class FakeCommitMessageDrafts : ICommitMessageDrafts
{
    private readonly Lock _gate = new();
    private readonly List<ThreadId> _asked = [];

    public string? Draft { get; set; } = "Add the commit panel\n\nShows the files the thread changed and commits them with review.";

    public IReadOnlyList<ThreadId> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    public Task<CommitDraft> DraftAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _asked.Add(thread);
            return Task.FromResult(new CommitDraft(Draft));
        }
    }
}
