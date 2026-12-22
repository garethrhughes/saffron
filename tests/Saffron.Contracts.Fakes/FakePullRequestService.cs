using Saffron.Contracts.Commits;
using Saffron.Contracts.Common;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// A thread's pull request for the fixtures and the UI's tests (feature 0036). Joined to <see cref="FakeCommitService"/> as the engine
/// joins them: an opening, a switch or a token answer changes the thread's <see cref="CommitState.PullRequest"/> there. Each request is
/// kept; <see cref="NextOpen"/> answers the next opening once; <see cref="OpenHold"/> holds the next until a test releases or cancels it.
/// </summary>
public sealed class FakePullRequestService(FakeCommitService commits) : IPullRequestService
{
    /// <summary>The number every opening in memory gives.</summary>
    public const int OpenedNumber = 12;

    /// <summary>The longest a held opening waits (ADR 0056): a test that never releases it fails rather than hangs.</summary>
    public static readonly TimeSpan HoldPatience = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly List<(ThreadId Thread, string? Message)> _drafts = [];
    private readonly List<OpenPullRequestRequest> _opens = [];
    private readonly List<bool> _pullRequestSwitches = [];
    private readonly List<bool> _draftSwitches = [];
    private readonly List<bool> _removeSwitches = [];
    private readonly List<string> _savedTokens = [];
    private readonly Queue<TokenSaveResult> _saveAnswers = new();
    private int _waits;
    private int _links;
    private int _removes;

    /// <summary>What <see cref="DraftAsync"/> gives; null: drafted from the message as the engine drafts it.</summary>
    public PullRequestText? Draft { get; set; }

    /// <summary>Holds every draft until it is completed (review of stream C, Major 3).</summary>
    public TaskCompletionSource? DraftHold { get; set; }

    /// <summary>Completed when a held draft has started.</summary>
    public TaskCompletionSource DraftStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The next opening, alone or after a push, is answered with this, once.</summary>
    public PullRequestResult? NextOpen { get; set; }

    /// <summary>Holds the next opening until it is completed or its token is cancelled (refused as <see cref="PullRequestRefusal.Cancelled"/>).</summary>
    public TaskCompletionSource? OpenHold { get; set; }

    /// <summary>Completed when a held opening has started.</summary>
    public TaskCompletionSource OpenStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The message of the branch's commits, which a draft asked for with no commit message is drafted from.</summary>
    public string BranchMessage { get; set; } = "Put model calls behind a Provider\n\nCore asks the provider for its models.";

    /// <summary>Whether a pasted token is saved.</summary>
    public HostTokenState TokenState { get; set; } = HostTokenState.None;

    /// <summary>What the link's click comes to.</summary>
    public LinkOpening Link { get; set; } = LinkOpening.Opened;

    public IReadOnlyList<(ThreadId Thread, string? Message)> Drafts { get { lock (_gate) { return [.. _drafts]; } } }

    public IReadOnlyList<OpenPullRequestRequest> Opens { get { lock (_gate) { return [.. _opens]; } } }

    public IReadOnlyList<bool> PullRequestSwitches { get { lock (_gate) { return [.. _pullRequestSwitches]; } } }

    public IReadOnlyList<bool> DraftSwitches { get { lock (_gate) { return [.. _draftSwitches]; } } }

    public IReadOnlyList<bool> RemoveSwitches { get { lock (_gate) { return [.. _removeSwitches]; } } }

    /// <summary>Every token Save was given, as revealed: only the fake keeps them, for a test to compare.</summary>
    public IReadOnlyList<string> SavedTokens { get { lock (_gate) { return [.. _savedTokens]; } } }

    public int Waits => Volatile.Read(ref _waits);

    public int LinksOpened => Volatile.Read(ref _links);

    public int TokenRemovals => Volatile.Read(ref _removes);

    /// <summary>Answers the next Saves in order; with none queued a Save is <see cref="TokenSaveResult.Saved"/>.</summary>
    public void AnswerSaves(params TokenSaveResult[] answers)
    {
        lock (_gate)
        {
            foreach (TokenSaveResult answer in answers)
            {
                _saveAnswers.Enqueue(answer);
            }
        }
    }

    public async Task<PullRequestText> DraftAsync(ThreadId thread, string? commitMessage, CancellationToken cancellationToken)
    {
        TaskCompletionSource? hold;
        lock (_gate)
        {
            _drafts.Add((thread, commitMessage));
            hold = DraftHold;
        }

        if (hold is not null)
        {
            DraftStarted.TrySetResult();
            await hold.Task.WaitAsync(HoldPatience, cancellationToken).ConfigureAwait(false);
        }

        if (Draft is { } draft)
        {
            return draft;
        }

        // With no message in the box, the engine drafts from the branch's own commits: here, their message.
        string[] parts = (commitMessage ?? BranchMessage).Split('\n', 2);
        return new PullRequestText(parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : string.Empty);
    }

    public async Task<PullRequestResult> OpenAsync(OpenPullRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (OpenHold is TaskCompletionSource hold)
        {
            OpenHold = null;
            OpenStarted.TrySetResult();
            try
            {
                await hold.Task.WaitAsync(HoldPatience, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    _opens.Add(request);
                }

                return new PullRequestRefused(PullRequestRefusal.Cancelled);
            }
        }

        return Open(request);
    }

    /// <summary>An opening in memory: the answer queued, else the thread's pull request, opened now as #12.</summary>
    internal PullRequestResult Open(OpenPullRequestRequest request)
    {
        PullRequestResult? next;
        lock (_gate)
        {
            _opens.Add(request);
            next = NextOpen;
            NextOpen = null;
        }

        if (next is not null)
        {
            if (next is PullRequestOpened given)
            {
                commits.Change(request.Thread, state => state with { PullRequest = state.PullRequest with { Opened = given.PullRequest } });
            }

            return next;
        }

        PullRequestView view = new(OpenedNumber, "github.com", request.Edit.Draft, AlreadyOpen: false, ChecksLine.Waiting, MergeWatchLine.Off);
        commits.Change(request.Thread, state => state with { PullRequest = state.PullRequest with { Opened = view with { RemoveWhenMerged = state.PullRequest.RemoveWhenMerged } } });
        return new PullRequestOpened(view);
    }

    public async Task<bool> SetPullRequestSwitchAsync(ThreadId thread, bool pullRequestOn, CancellationToken cancellationToken)
    {
        await HeldSwitchAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _pullRequestSwitches.Add(pullRequestOn);
        }

        commits.Change(thread, state => state with { PullRequest = state.PullRequest with { On = pullRequestOn } });
        return pullRequestOn;
    }

    public async Task<bool> SetDraftSwitchAsync(ThreadId thread, bool draft, CancellationToken cancellationToken)
    {
        await HeldSwitchAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _draftSwitches.Add(draft);
        }

        commits.Change(thread, state => state with { PullRequest = state.PullRequest with { Draft = draft } });
        return draft;
    }

    /// <summary>Holds the next switch before it is kept, once, until it completes (issue #64): the user has turned it and it is not saved yet.</summary>
    public TaskCompletionSource? SwitchHold { get; set; }

    /// <summary>Completed when a held switch has been asked for.</summary>
    public TaskCompletionSource SwitchStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Thrown by the next switch in place of keeping it, once.</summary>
    public Exception? NextSwitchFailure { get; set; }

    private async Task HeldSwitchAsync(CancellationToken cancellationToken)
    {
        if (SwitchHold is { } hold)
        {
            SwitchHold = null;
            SwitchStarted.TrySetResult();
            await hold.Task.WaitAsync(HoldPatience, cancellationToken).ConfigureAwait(false);
        }

        if (NextSwitchFailure is { } failure)
        {
            NextSwitchFailure = null;
            throw failure;
        }
    }

    /// <summary>The remove switch answers off though it is still held on, as the engine does when the store refused to turn it off.</summary>
    public bool RemoveAnswersOffAndKeepsOn { get; set; }

    public async Task<bool> SetRemoveWhenMergedAsync(ThreadId thread, bool removeOn, CancellationToken cancellationToken)
    {
        await HeldSwitchAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _removeSwitches.Add(removeOn);
        }

        if (RemoveAnswersOffAndKeepsOn)
        {
            return false;
        }

        bool held = false;
        commits.Change(thread, state =>
        {
            held = removeOn && state.PullRequest.RemoveWhenMergedOffered;
            PullRequestView? opened = state.PullRequest.Opened is { } view
                ? view with { RemoveWhenMerged = held, Watch = held ? new MergeWatchLine(MergeWatchStatus.Watching) : MergeWatchLine.Off }
                : null;
            return state with { PullRequest = state.PullRequest with { RemoveWhenMerged = held, Opened = opened } };
        });
        return held;
    }

    public Task<bool> WaitForChecksAgainAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _waits);
        return Task.FromResult(true);
    }

    public Task<LinkOpening> OpenLinkAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _links);
        return Task.FromResult(Link);
    }

    /// <summary>Holds the next read of the token's state, once, after it has looked (issue #64).</summary>
    public TaskCompletionSource? TokenReadHold { get; set; }

    /// <summary>Completed when a held read of the token's state has looked.</summary>
    public TaskCompletionSource TokenReadHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<HostTokenState> ReadTokenStateAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        HostTokenState read = TokenState;
        if (TokenReadHold is { } hold)
        {
            TokenReadHold = null;
            TokenReadHeld.TrySetResult();
            await hold.Task.WaitAsync(HoldPatience, cancellationToken).ConfigureAwait(false);
        }

        return read;
    }

    public Task<TokenSaveResult> SaveTokenAsync(ThreadId thread, SecretText token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        lock (_gate)
        {
            _savedTokens.Add(token.Reveal());
            TokenSaveResult answer = _saveAnswers.Count > 0 ? _saveAnswers.Dequeue() : TokenSaveResult.Saved;
            if (answer == TokenSaveResult.Saved)
            {
                TokenState = HostTokenState.Saved;
            }

            return Task.FromResult(answer);
        }
    }

    public Task<TokenSaveResult> RemoveTokenAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _removes);
        TokenState = HostTokenState.None;
        return Task.FromResult(TokenSaveResult.Removed);
    }
}
