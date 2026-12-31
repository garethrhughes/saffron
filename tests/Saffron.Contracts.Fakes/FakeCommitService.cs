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
    private readonly List<PushRequest> _pushes = [];
    private readonly List<(ThreadId Thread, string Answer)> _publishAnswers = [];
    private int _made;
    private int _reads;

    /// <summary>The next push is refused with this, once (feature 0035).</summary>
    public PushRefused? NextPushRefusal { get; set; }

    /// <summary>Every push asked for, alone or after a commit, in order.</summary>
    public IReadOnlyList<PushRequest> Pushes
    {
        get
        {
            lock (_gate)
            {
                return [.. _pushes];
            }
        }
    }

    /// <summary>Every answer given at a publish stop: <c>finish</c> or <c>stop</c>, in order.</summary>
    public IReadOnlyList<(ThreadId Thread, string Answer)> PublishAnswers
    {
        get
        {
            lock (_gate)
            {
                return [.. _publishAnswers];
            }
        }
    }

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

    /// <summary>
    /// Holds the next read, once: it takes the state as it is then, and gives it back only when this completes, as a read that git makes
    /// slow does (issue #53). <see cref="ReadHeld"/> says when the state was taken.
    /// </summary>
    public TaskCompletionSource? ReadHold { get; set; }

    /// <summary>Completed when a held read has taken its state.</summary>
    public TaskCompletionSource ReadHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<CommitState> ReadStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        if (ReadFailure is { } failure)
        {
            throw failure;
        }

        CommitState read;
        TaskCompletionSource? hold;
        lock (_gate)
        {
            read = _states.TryGetValue(thread, out CommitState? state) ? state : CommitState.Without(thread, CommitUnavailable.NotFound);
            hold = ReadHold;
            ReadHold = null;
        }

        if (hold is not null)
        {
            ReadHeld.TrySetResult();
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return read;
    }

    /// <summary>The thread's pull request, joined as the engine joins them (feature 0036): a push with a pull request asked for opens it.</summary>
    internal FakePullRequestService? PullRequests { get; set; }

    /// <summary>Changes the thread's state, if it has one, as an engine answer would.</summary>
    public void Change(ThreadId thread, Func<CommitState, CommitState> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            if (_states.TryGetValue(thread, out CommitState? state))
            {
                _states[thread] = change(state);
            }
        }
    }

    public Task<CommitResult> CommitAsync(CommitRequest request, CancellationToken cancellationToken) => WithPullRequest(Commit(request, withoutReview: false), request.Thread, request.PullRequest);

    public Task<CommitResult> CommitWithoutReviewAsync(CommitRequest request, CancellationToken cancellationToken) => Commit(request, withoutReview: true);

    /// <summary>"Commit, push and open PR" (feature 0036, AC-7): once pushed, the pull request is opened from exactly the editor's text.</summary>
    private async Task<CommitResult> WithPullRequest(Task<CommitResult> committing, ThreadId thread, PullRequestEdit? edit)
    {
        CommitResult result = await committing.ConfigureAwait(false);
        return result is Committed { Push: BranchPushed } committed && edit is not null && PullRequests is { } pullRequests
            ? committed with { PullRequest = pullRequests.Open(new OpenPullRequestRequest(thread, edit)) }
            : result;
    }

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

            if (state.Tree != request.Tree || state.Listed != request.Listed)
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
                HooksRan = state.Hooks == HooksAnswer.Run && !request.WithoutHooks,
                WithoutHooks = request.WithoutHooks,
            };
            _states[request.Thread] = state with { Files = [], MoreFiles = 0, LastCommit = made };
            if (!request.Push)
            {
                // As the engine: a commit at a publish stop ends the step, but not with a commit there that Saffron didn't make (feature 0057, AC-2).
                _states[request.Thread] = _states[request.Thread] with { PublishStep = state.Push.Outside is not { NeedsItsOwnPress: true } || withoutReview ? null : state.PublishStep };
                return Task.FromResult<CommitResult>(new Committed(made));
            }

            if (request.WithoutHooks)
            {
                // As the engine: it never pushes, and at a publish stop the step waits for the push.
                _states[request.Thread] = _states[request.Thread] with { Push = state.Push with { Commit = commit, SomethingToPush = true } };
                return Task.FromResult<CommitResult>(new Committed(made));
            }

            if (state.Push.Outside is { NeedsItsOwnPress: true })
            {
                return Task.FromResult<CommitResult>(new Committed(made) { Push = new PushRefused(PushRefusal.CommitsNotMadeBySaffron) });
            }

            // A refused push after the commit leaves the stop where it is; a push made ends it (Push does).
            _states[request.Thread] = _states[request.Thread] with { Push = state.Push with { Commit = commit, SomethingToPush = true } };
            return Task.FromResult<CommitResult>(new Committed(made) { Push = Push(new PushRequest(request.Thread, commit)) });
        }
    }

    /// <summary>
    /// Holds the next push (the Push offer's, alone) until it is completed or the push's token is cancelled, which refuses it
    /// with <see cref="PushRefusal.Cancelled"/>, as git killed would (feature 0035, AC-6).
    /// </summary>
    public TaskCompletionSource? PushHold { get; set; }

    /// <summary>
    /// The longest a held push waits (ADR 0056; review of stream C, Major 3): a test that never releases or cancels it fails with a
    /// <see cref="TimeoutException"/> rather than hanging.
    /// </summary>
    public static readonly TimeSpan PushHoldPatience = TimeSpan.FromSeconds(10);

    /// <summary>Completed when a held push has started, with the token it was given.</summary>
    public TaskCompletionSource<CancellationToken> PushStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Every push switch the panel set, in order.</summary>
    public IReadOnlyList<bool> PushSwitches
    {
        get
        {
            lock (_gate)
            {
                return [.. _pushSwitches];
            }
        }
    }

    private readonly List<bool> _pushSwitches = [];

    public async Task<PushResult> PushAsync(PushRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (PushHold is TaskCompletionSource hold)
        {
            PushHold = null;
            PushStarted.TrySetResult(cancellationToken);
            try
            {
                await hold.Task.WaitAsync(PushHoldPatience, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    _pushes.Add(request);
                }

                return new PushRefused(PushRefusal.Cancelled);
            }
        }

        PushResult result;
        lock (_gate)
        {
            result = Push(request);
        }

        // "Push and open PR" (feature 0036, AC-7): opened once pushed, from exactly the editor's text.
        return result is BranchPushed pushed && request.PullRequest is { } edit && PullRequests is { } pullRequests
            ? pushed with { PullRequest = pullRequests.Open(new OpenPullRequestRequest(request.Thread, edit)) }
            : result;
    }

    /// <summary>A push in memory, under the lock: refused as the engine refuses it, else the state has nothing left to push.</summary>
    private PushResult Push(PushRequest request)
    {
        _pushes.Add(request);
        if (NextPushRefusal is PushRefused refused)
        {
            NextPushRefusal = null;
            return refused;
        }

        if (!_states.TryGetValue(request.Thread, out CommitState? state) || state.Push.Unavailable != PushUnavailable.None)
        {
            return new PushRefused(PushRefusal.Unavailable, Unavailable: state?.Push.Unavailable ?? PushUnavailable.NoCommitPlace);
        }

        if (state.Push.Commit != request.Commit)
        {
            return new PushRefused(PushRefusal.BranchMoved);
        }

        if (!state.Push.SomethingToPush)
        {
            return new PushRefused(PushRefusal.NothingToPush);
        }

        if (state.Push.PrePushHookWillRun && state.Hooks == HooksAnswer.NotAsked)
        {
            return new PushRefused(PushRefusal.HooksNotAnswered);
        }

        PushFacts facts = state.Push;
        _states[request.Thread] = state with { Push = facts with { SomethingToPush = false, UpstreamSet = true }, PushedWithoutHooks = request.WithoutHooks, PublishStep = null };
        return new BranchPushed(new PushMade(
            facts.Remote!, facts.Branch!, facts.DestinationBranch!, request.Commit, request.Commit[..Math.Min(7, request.Commit.Length)],
            state.Hooks == HooksAnswer.Run && !request.WithoutHooks, SetUpstream: !facts.UpstreamSet, DateTimeOffset.UnixEpoch.AddDays(_pushes.Count))
        {
            WithoutHooks = request.WithoutHooks,
        });
    }

    /// <summary>Holds the next push switch before it is kept, once, until it completes (issue #64).</summary>
    public TaskCompletionSource? SwitchHold { get; set; }

    /// <summary>Completed when a held push switch has been asked for.</summary>
    public TaskCompletionSource SwitchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Thrown by the next push switch in place of keeping it, once.</summary>
    public Exception? NextSwitchFailure { get; set; }

    /// <summary>Keeps the switch on every state of the thread's, as the engine keeps it for the project.</summary>
    public async Task<bool> SetPushSwitchAsync(ThreadId thread, bool pushOn, CancellationToken cancellationToken)
    {
        if (SwitchHold is { } hold)
        {
            SwitchHold = null;
            SwitchStarted.TrySetResult();
            await hold.Task.WaitAsync(PushHoldPatience, cancellationToken).ConfigureAwait(false);
        }

        if (NextSwitchFailure is { } failure)
        {
            NextSwitchFailure = null;
            throw failure;
        }

        lock (_gate)
        {
            _pushSwitches.Add(pushOn);
            if (_states.TryGetValue(thread, out CommitState? state))
            {
                _states[thread] = state with { PushOn = pushOn };
            }
        }

        return pushOn;
    }

    public Task<SendBlock> FinishWithoutPublishingAsync(ThreadId thread, CancellationToken cancellationToken) => AnswerPublish(thread, "finish");

    public Task<SendBlock> StopAtPublishAsync(ThreadId thread, CancellationToken cancellationToken) => AnswerPublish(thread, "stop");

    /// <summary>Recorded; the stop goes from the thread's state. ThreadBusy when the state set names no publish step.</summary>
    private Task<SendBlock> AnswerPublish(ThreadId thread, string answer)
    {
        lock (_gate)
        {
            _publishAnswers.Add((thread, answer));
            if (!_states.TryGetValue(thread, out CommitState? state) || state.PublishStep is null)
            {
                return Task.FromResult(SendBlock.ThreadBusy);
            }

            _states[thread] = state with { PublishStep = null };
            return Task.FromResult(SendBlock.None);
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
