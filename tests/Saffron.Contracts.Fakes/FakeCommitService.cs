using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// A thread's commit for the fixtures and the UI's tests (feature 0020). A test sets each thread's <see cref="States"/>; a commit
/// whose tree and review match is made in memory, the thread's state becomes committed with nothing left to commit, and every
/// request is kept in <see cref="Requests"/>. <see cref="NextRefusal"/> refuses the next commit once, as git would.
/// </summary>
public sealed class FakeCommitService : ICommitService
{
    private readonly Lock _gate = new();
    private readonly Dictionary<ThreadId, CommitState> _states = [];
    private readonly List<(CommitRequest Request, bool WithoutReview)> _requests = [];
    private int _made;
    private int _reads;

    /// <summary>How many times the state was read.</summary>
    public int Reads => Volatile.Read(ref _reads);

    /// <summary>Thrown by each read in place of a state.</summary>
    public Exception? ReadFailure { get; set; }

    /// <summary>The next commit is refused with this, once.</summary>
    public CommitRefused? NextRefusal { get; set; }

    public IReadOnlyList<(CommitRequest Request, bool WithoutReview)> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Sets what <see cref="ReadStateAsync"/> returns for the state's thread.</summary>
    public void Set(CommitState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_gate)
        {
            _states[state.Thread] = state;
        }
    }

    public Task<CommitState> ReadStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        if (ReadFailure is { } failure)
        {
            return Task.FromException<CommitState>(failure);
        }

        lock (_gate)
        {
            return Task.FromResult(_states.TryGetValue(thread, out CommitState? state) ? state : CommitState.Without(thread, CommitUnavailable.NotFound));
        }
    }

    public Task<CommitResult> CommitAsync(CommitRequest request, CancellationToken cancellationToken) => Commit(request, withoutReview: false);

    public Task<CommitResult> CommitWithoutReviewAsync(CommitRequest request, CancellationToken cancellationToken) => Commit(request, withoutReview: true);

    private Task<CommitResult> Commit(CommitRequest request, bool withoutReview)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            _requests.Add((request, withoutReview));
            if (NextRefusal is CommitRefused refused)
            {
                NextRefusal = null;
                return Task.FromResult<CommitResult>(refused);
            }

            if (!_states.TryGetValue(request.Thread, out CommitState? state) || state.Unavailable != CommitUnavailable.None)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.Unavailable, Unavailable: state?.Unavailable ?? CommitUnavailable.NotFound));
            }

            string message = request.Message.Trim();
            if (message.Length == 0)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.EmptyMessage));
            }

            if (state.Tree != request.Tree)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.TreeChanged));
            }

            if (!state.HasChanges)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.NothingToCommit));
            }

            if (!withoutReview && !state.Review.Met)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.ReviewRequired));
            }

            if (state.HooksWillRun && state.Hooks == HooksAnswer.NotAsked)
            {
                return Task.FromResult<CommitResult>(new CommitRefused(CommitRefusal.HooksNotAnswered));
            }

            _made++;
            string commit = string.Concat(Enumerable.Repeat(_made.ToString("x2", System.Globalization.CultureInfo.InvariantCulture), 20));
            IReadOnlyList<ReviewRef> reviews = withoutReview ? [] : [.. state.Review.Reviewers.Select(reviewer => reviewer.Review).OfType<ReviewRef>()];
            CommitMade made = new(commit, commit[..7], "saffron/fixture", message.Split('\n', 2)[0], withoutReview, reviews, DateTimeOffset.UnixEpoch.AddDays(_made))
            {
                HooksRan = state.Hooks == HooksAnswer.Run,
            };
            _states[request.Thread] = state with { Files = [], MoreFiles = 0, LastCommit = made };
            return Task.FromResult<CommitResult>(new Committed(made));
        }
    }

    /// <summary>Keeps the answer on every state of the thread's, as the engine keeps it for the project.</summary>
    public Task<HooksAnswer> SetHooksAnswerAsync(ThreadId thread, bool runHooks, CancellationToken cancellationToken)
    {
        HooksAnswer answer = runHooks ? HooksAnswer.Run : HooksAnswer.Skip;
        lock (_gate)
        {
            if (_states.TryGetValue(thread, out CommitState? state))
            {
                _states[thread] = state with { Hooks = answer };
            }
        }

        return Task.FromResult(answer);
    }
}
