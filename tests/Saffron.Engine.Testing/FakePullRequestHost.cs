using System.Text.RegularExpressions;
using Saffron.Contracts.Common;
using Saffron.Core.Git;
using Saffron.Core.PullRequests;

namespace Saffron.Engine.Testing;

/// <summary>
/// GitHub.com in memory for the engine tests (feature 0036): it recognises a <c>github.com</c> push address as the adapter does, answers
/// each call from what a test queued (or a default), and notes every call with the token it was given. No network.
/// </summary>
public sealed partial class FakePullRequestHost : IPullRequestHost
{
    private readonly Lock _gate = new();
    private readonly List<FakeHostCall> _calls = [];
    private readonly Queue<HostResult<HostedRepository>> _repositories = new();
    private readonly Queue<HostResult<OpenedPullRequest>> _opens = new();
    private readonly Queue<HostResult<ChecksReport>> _checks = new();
    private readonly Queue<HostResult<PullRequestStatus>> _pullRequests = new();
    private readonly List<(int Count, TaskCompletionSource Reached)> _waiters = [];

    public string Host => "github.com";

    public string LinkPrefix => "https://github.com/";

    /// <summary>The number a new pull request is given.</summary>
    public int NextNumber { get; set; } = 12;

    /// <summary>The head commit a new pull request reports; null: the commit the test says the branch was pushed at is not known, so 40 <c>a</c>s.</summary>
    public string? HeadCommit { get; set; }

    private readonly Dictionary<int, string> _heads = [];

    /// <summary>The head a merge read of pull request <paramref name="number"/> reports when nothing is queued (infosec over feature 0036, L-3).</summary>
    public void SetHead(int number, string commit) => Locked(() => _heads[number] = commit);

    /// <summary>What a check or merge read answers when nothing is queued: no checks, and an open pull request.</summary>
    public ChecksReport DefaultChecks { get; set; } = new([], MoreThanRead: false);

    public PullRequestState DefaultState { get; set; } = PullRequestState.Open;

    /// <summary>When set, the next merge read throws, as a host adapter with a bug might; then it is cleared.</summary>
    public bool ThrowNextPullRequestRead { get; set; }

    /// <summary>When set, every call waits for it before answering (a test holds the host while it looks at the engine).</summary>
    public Task? Hold { get; set; }

    public IReadOnlyList<FakeHostCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    public void QueueRepository(HostResult<HostedRepository> answer) => Locked(() => _repositories.Enqueue(answer));

    public void QueueOpen(HostResult<OpenedPullRequest> answer) => Locked(() => _opens.Enqueue(answer));

    public void QueueChecks(HostResult<ChecksReport> answer) => Locked(() => _checks.Enqueue(answer));

    public void QueuePullRequest(HostResult<PullRequestStatus> answer) => Locked(() => _pullRequests.Enqueue(answer));

    /// <summary>Completes once the host has been called <paramref name="count"/> times in all.</summary>
    public Task CalledAsync(int count)
    {
        lock (_gate)
        {
            if (_calls.Count >= count)
            {
                return Task.CompletedTask;
            }

            TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((count, reached));
            return reached.Task;
        }
    }

    public AddressRecognition Recognise(PushAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!string.Equals(address.Host, Host, StringComparison.Ordinal))
        {
            return new NotThisHost();
        }

        return RepositoryPath().Match(address.Path) is { Success: true } match && address.Port is null
            ? new RepositoryRecognised(new PullRequestRepository(Host, match.Groups[1].Value, match.Groups[2].Value))
            : new NoRepository();
    }

    /// <summary>What <see cref="LinkFor"/> builds its links under; <see cref="LinkPrefix"/> unless a test gives the host a bad one.</summary>
    public string LinkBase { get; set; } = "https://github.com/";

    public Uri LinkFor(PullRequestRepository repository, int number)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return new Uri($"{LinkBase}{repository.Owner}/{repository.Name}/pull/{number}");
    }

    public async Task<HostResult<HostedRepository>> ReadRepositoryAsync(PullRequestRepository repository, SecretText token, CancellationToken cancellationToken)
    {
        await NoteAsync(new FakeHostCall("repository", Reveal(token), repository), cancellationToken).ConfigureAwait(false);
        return Locked(() => _repositories.Count > 0 ? _repositories.Dequeue() : new HostSucceeded<HostedRepository>(new HostedRepository("main")));
    }

    public async Task<HostResult<OpenedPullRequest>> OpenAsync(PullRequestRepository repository, PullRequestDraft draft, SecretText token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        await NoteAsync(new FakeHostCall("open", Reveal(token), repository) { Draft = draft }, cancellationToken).ConfigureAwait(false);
        return Locked(() => _opens.Count > 0
            ? _opens.Dequeue()
            : new HostSucceeded<OpenedPullRequest>(new OpenedPullRequest(NextNumber, draft.Draft, HeadCommit ?? new string('a', 40), AlreadyOpen: false)));
    }

    public async Task<HostResult<ChecksReport>> ReadChecksAsync(PullRequestRepository repository, string commit, SecretText token, CancellationToken cancellationToken)
    {
        await NoteAsync(new FakeHostCall("checks", Reveal(token), repository) { Commit = commit }, cancellationToken).ConfigureAwait(false);
        return Locked(() => _checks.Count > 0 ? _checks.Dequeue() : new HostSucceeded<ChecksReport>(DefaultChecks));
    }

    public async Task<HostResult<PullRequestStatus>> ReadPullRequestAsync(PullRequestRepository repository, int number, SecretText token, CancellationToken cancellationToken)
    {
        await NoteAsync(new FakeHostCall("pull_request", Reveal(token), repository) { Number = number }, cancellationToken).ConfigureAwait(false);
        bool throws;
        lock (_gate)
        {
            throws = ThrowNextPullRequestRead;
            ThrowNextPullRequestRead = false;
        }

        if (throws)
        {
            throw new InvalidOperationException("The fake host's merge read failed.");
        }

        return Locked(() => _pullRequests.Count > 0
            ? _pullRequests.Dequeue()
            : new HostSucceeded<PullRequestStatus>(new PullRequestStatus(number, DefaultState, _heads.TryGetValue(number, out string? head) ? head : HeadCommit ?? new string('a', 40))));
    }

    /// <summary>The token's value as a new string, so the fake never holds the engine's <see cref="SecretText"/> or its string.</summary>
    private static string Reveal(SecretText token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return new string(token.Reveal().AsSpan());
    }

    private async Task NoteAsync(FakeHostCall call, CancellationToken cancellationToken)
    {
        List<TaskCompletionSource> reached = [];
        Task? hold;
        lock (_gate)
        {
            _calls.Add(call);
            hold = Hold;
            foreach ((int count, TaskCompletionSource waiter) in _waiters.Where(waiter => _calls.Count >= waiter.Count).ToList())
            {
                _waiters.Remove((count, waiter));
                reached.Add(waiter);
            }
        }

        foreach (TaskCompletionSource waiter in reached)
        {
            waiter.TrySetResult();
        }

        if (hold is not null)
        {
            await hold.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private T Locked<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }

    private void Locked(Action act)
    {
        lock (_gate)
        {
            act();
        }
    }

    [GeneratedRegex(@"^([A-Za-z0-9-]+)/([A-Za-z0-9._-]+?)(?:\.git)?/?$")]
    private static partial Regex RepositoryPath();
}

/// <summary>A call the fake host answered: which, the token it was given, and what it was asked about.</summary>
public sealed record FakeHostCall(string Method, string Token, PullRequestRepository Repository)
{
    public PullRequestDraft? Draft { get; init; }

    public string? Commit { get; init; }

    public int? Number { get; init; }
}
