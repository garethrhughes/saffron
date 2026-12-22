using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The drafted commit message for the fixtures (feature 0020, AC-4; stream B's engine side is not built yet): <see cref="Draft"/>
/// for every thread, or a draft that could not be made when it is null. Each thread asked for is kept in <see cref="Asked"/>.
/// <see cref="Hold"/> keeps the answer until the test completes it; <see cref="Failure"/> is thrown in place of an answer.
/// </summary>
public sealed class FakeCommitMessageDrafts : ICommitMessageDrafts
{
    private readonly Lock _gate = new();
    private readonly List<ThreadId> _asked = [];

    public string? Draft { get; set; } = "Add the commit panel\n\nShows the files the thread changed and commits them with review.";

    /// <summary>While set, each draft waits for it before answering.</summary>
    public TaskCompletionSource? Hold { get; set; }

    /// <summary>A held draft answers even when its token is cancelled: its reply was in already when the cancel came. False: it ends then.</summary>
    public bool AnswersWhenCancelled { get; set; }

    /// <summary>Thrown by the next drafts in place of an answer.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Completes when a draft is first asked for.</summary>
    public TaskCompletionSource FirstAsked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The token the last draft was asked with.</summary>
    public CancellationToken LastToken { get; private set; }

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

    public async Task<CommitDraft> DraftAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        TaskCompletionSource? hold;
        lock (_gate)
        {
            _asked.Add(thread);
            LastToken = cancellationToken;
            hold = Hold;
        }

        FirstAsked.TrySetResult();

        if (hold is not null)
        {
            await hold.Task.WaitAsync(AnswersWhenCancelled ? CancellationToken.None : cancellationToken).ConfigureAwait(false);
        }

        return Failure is { } failure ? throw failure : new CommitDraft(Draft);
    }
}
