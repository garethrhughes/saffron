using System.Security.Cryptography;
using System.Text;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;

namespace Saffron.Engine.Testing;

/// <summary>
/// Git in memory for the engine tests (feature 0004, section 8.3): repositories the test names, their bases, the
/// worktrees and branches made, and every call by verb. It fails with git's fixed codes where the engine relies on
/// them (<c>base_gone</c>, <c>branch_exists</c>); <see cref="AddFailure"/> makes the next add fail with any code.
/// </summary>
public sealed partial class FakeGitTool : IGitTool
{
    private const string MissingCode = "git_missing";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (RepositoryFacts Facts, IReadOnlyList<BaseBranch> Bases)> _repositories = new(StringComparer.Ordinal);
    private readonly List<string> _calls = [];
    private readonly List<WorktreeRecord> _worktrees = [];
    private readonly List<string> _branches = [];
    private readonly Dictionary<string, string> _tips = new(StringComparer.Ordinal);
    private readonly List<string> _unlocked = [];
    private readonly Dictionary<string, WorktreeFacts> _facts = new(StringComparer.Ordinal);

    /// <summary>False: git is missing, so every probe says so and nothing can be made.</summary>
    public bool Available { get; set; } = true;

    /// <summary>True: a worktree's folder is made on disk when it is added and deleted when it is removed, as git does.</summary>
    public bool MakesFolders { get; set; }

    /// <summary>Every base ref an add was given, as given.</summary>
    public List<string> BaseRefs { get; } = [];

    /// <summary>When set, every <see cref="RemoveAsync"/> and <see cref="UnlockAsync"/> throws it (review, reviewer 4).</summary>
    public Exception? RemoveThrows { get; set; }

    /// <summary>When set, the next <see cref="AddWorktreeAsync"/> fails with this code and makes nothing.</summary>
    public string? AddFailure { get; set; }

    /// <summary>With <see cref="AddFailure"/>: the git setting it names.</summary>
    public string? AddFailureSetting { get; set; }

    /// <summary>With <see cref="AddFailure"/>: the folder was made and could not be removed again, as when a hook refuses that too.</summary>
    public bool AddLeavesItsFolder { get; set; }

    /// <summary>When set, completed as an add begins (DQ-54: the test cancels while git works).</summary>
    public TaskCompletionSource? AddStarted { get; set; }

    /// <summary>When set, an add makes its worktree only once this completes, whatever its token says, as git is not stopped half way.</summary>
    public Task? AddWaitsFor { get; set; }

    /// <summary>
    /// Every call, by verb: <c>resolve</c>, <c>probe</c>, <c>bases</c>, <c>add</c>, <c>inspect</c>, <c>unlock</c>, <c>remove</c>, and for
    /// snapshots (feature 0005) <c>capture</c>, <c>snapshot</c>, <c>prune</c>, <c>changes</c>, <c>patch</c>.
    /// </summary>
    public IReadOnlyList<string> Calls => Locked(() => (IReadOnlyList<string>)[.. _calls]);

    public IReadOnlyList<WorktreeRecord> Worktrees => Locked(() => (IReadOnlyList<WorktreeRecord>)[.. _worktrees]);

    /// <summary>The branches this fake made that still exist.</summary>
    public IReadOnlyList<string> Branches => Locked(() => (IReadOnlyList<string>)[.. _branches]);

    /// <summary>When set, what <see cref="Availability"/> and <see cref="ResolveAsync"/> answer instead of <see cref="Available"/>'s.</summary>
    public GitAvailability? Found { get; set; }

    public GitAvailability Availability => Found ?? (Available ? new GitAvailability(GitStatus.Found, "2.53.0", null) : new GitAvailability(GitStatus.Missing, null, MissingCode));

    /// <summary>The commit a base resolves to: 40 hex characters made from its name, as a sha-1 commit id looks.</summary>
    public static string CommitOf(string baseRef) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(baseRef)))[..40];

    /// <summary>Makes <paramref name="folder"/> a repository with these facts and bases.</summary>
    public void AddRepository(string folder, RepositoryFacts facts, IReadOnlyList<BaseBranch> bases)
    {
        lock (_gate)
        {
            _repositories[folder] = (facts, bases);
        }
    }

    /// <summary>What the probe says of a folder that is no usable repository, when not that it is none.</summary>
    public Dictionary<string, NotUsable> NotUsable { get; } = new(StringComparer.Ordinal);

    /// <summary>What <see cref="InspectAsync"/> says about the worktree at <paramref name="path"/> while it exists.</summary>
    public void SetFacts(string path, WorktreeFacts facts)
    {
        lock (_gate)
        {
            _facts[path] = facts;
        }
    }

    /// <summary>The say-so the last resolve was given (R-051).</summary>
    public GitConsent? LastConsent { get; private set; }

    /// <summary>
    /// An unconfirmed git given the say-so for it is found, chosen anyway, as the real tool answers; resolved again without
    /// one (DQ-105, Stop using it), it is the unconfirmed git it was.
    /// </summary>
    public async Task<GitAvailability> ResolveAsync(GitConsent? consent, CancellationToken cancellationToken)
    {
        Record("resolve");
        LastConsent = consent;
        TaskCompletionSource? started = ResolveStarted;
        Task? waitFor = ResolveWaitsFor;
        ResolveStarted = null;
        ResolveWaitsFor = null;
        started?.TrySetResult();
        if (waitFor is not null)
        {
            // A slow resolve: the answer is worked out once the test lets it go on, from what the fake holds then.
            await waitFor.ConfigureAwait(false);
        }

        return Answer(consent);
    }

    /// <summary>When set, the next resolve completes it as it begins (infosec review of the third round, L-1).</summary>
    public TaskCompletionSource? ResolveStarted { get; set; }

    /// <summary>When set, the next resolve answers only once this completes: a slow <c>--version</c> and hash.</summary>
    public Task? ResolveWaitsFor { get; set; }

    private GitAvailability Answer(GitConsent? consent)
    {
        GitAvailability now = Availability;
        if (now is { Status: GitStatus.Unconfirmed, FoundPath: { } found, Sha256: { } digest } && consent == new GitConsent(found, now.Version, digest))
        {
            _waitingForSaySo = now;
            Found = new GitAvailability(GitStatus.Found, now.Version, null, found, ChosenAnyway: true);
        }
        else if (consent is null && now is { ChosenAnyway: true } && _waitingForSaySo is { } waiting)
        {
            Found = waiting;
        }

        return Availability;
    }

    private GitAvailability? _waitingForSaySo;

    public Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken)
    {
        Record("probe");
        lock (_gate)
        {
            ProbeResult result = !Available
                ? new NotUsable(WorktreeUnavailable.GitMissing, MissingCode)
                : _repositories.TryGetValue(folder, out (RepositoryFacts Facts, IReadOnlyList<BaseBranch> Bases) repository)
                    ? new Repository(repository.Facts)
                    : NotUsable.GetValueOrDefault(folder) ?? new NotUsable(WorktreeUnavailable.NotARepository, "not_a_repository");
            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken)
    {
        Record("bases");
        lock (_gate)
        {
            return Task.FromResult(BasesOf(repository));
        }
    }

    public async Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken)
    {
        Record("add");
        AddStarted?.TrySetResult();
        if (AddWaitsFor is { } wait)
        {
            await wait.ConfigureAwait(false);
        }

        return await AddNowAsync(repository, threadId, path, branch, baseRef).ConfigureAwait(false);
    }

    private Task<WorktreeRecord> AddNowAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef)
    {
        lock (_gate)
        {
            // As Saffron's git (review C): a base by its full ref only, local or remote-tracking.
            BaseBranch? listedBase = BasesOf(repository).FirstOrDefault(listed => (listed.IsRemote ? "refs/remotes/" : "refs/heads/") + listed.Name == baseRef);
            BaseRefs.Add(baseRef);
            string? code = !Available ? MissingCode
                : AddFailure is string failure ? failure
                : listedBase is null ? "base_gone"
                : _branches.Contains(branch) ? "branch_exists"
                : _worktrees.Any(made => made.Path == path) ? "path_exists"
                : null;
            AddFailure = null;
            if (code is not null)
            {
                if (AddLeavesItsFolder)
                {
                    Directory.CreateDirectory(path);
                }

                return Task.FromException<WorktreeRecord>(new GitOperationException(code) { Setting = AddFailureSetting });
            }

            WorktreeRecord made = new(threadId, repository.CommonDirectory, path, branch, CommitOf(listedBase!.Name));
            if (MakesFolders)
            {
                // As git makes one: its .git file names its own folder under the repository's.
                Directory.CreateDirectory(path);
                File.WriteAllText(Path.Combine(path, ".git"), "gitdir: " + Path.Combine(repository.CommonDirectory, "worktrees", Path.GetFileName(path)) + "\n");
            }

            _worktrees.Add(made);
            _branches.Add(branch);
            _tips[branch] = made.BaseCommit;
            return Task.FromResult(made);
        }
    }

    public Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        Record("inspect");
        lock (_gate)
        {
            bool present = _worktrees.Any(made => made.Path == worktree.Path);
            WorktreeFacts facts = !present ? new WorktreeFacts(Present: false, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: Available)
                : _facts.TryGetValue(worktree.Path, out WorktreeFacts? set) ? set
                : new WorktreeFacts(Present: true, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true);
            return Task.FromResult(facts);
        }
    }

    /// <summary>Makes <paramref name="folder"/> a repository with one base, <c>main</c>.</summary>
    public Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken)
    {
        Record("canary");
        if (!Available)
        {
            return Task.FromException<RepositoryFacts>(new GitOperationException(MissingCode));
        }

        string common = Path.Combine(folder, ".git");
        RepositoryFacts facts = new(folder, common, common, string.Empty, "main", null);
        AddRepository(folder, facts, [new BaseBranch("main", IsRemote: false)]);
        return Task.FromResult(facts);
    }

    /// <summary>Worktrees unlocked and kept (Keep).</summary>
    public IReadOnlyList<string> Unlocked => Locked(() => (IReadOnlyList<string>)[.. _unlocked]);

    private TaskCompletionSource? _heldUnlock;

    /// <summary>
    /// The next unlock never does anything, so a test can kill the app there, mid-deletion. Returns what completes once an
    /// unlock has taken the hold. The hold is for whichever unlock comes first, so the test waits for that before it starts
    /// another engine, whose sweep unlocks too and would otherwise be the one held, for ever (issue #82).
    /// </summary>
    public Task HoldNextUnlock()
    {
        TaskCompletionSource taken = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _heldUnlock, taken);
        return taken.Task;
    }

    public async Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _heldUnlock, null) is { } taken)
        {
            taken.TrySetResult();
            await new TaskCompletionSource().Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await UnlockNowAsync(worktree).ConfigureAwait(false);
    }

    private Task<GitOutcome> UnlockNowAsync(WorktreeRecord worktree)
    {
        Record("unlock");
        lock (_gate)
        {
            DyingAtSettle.Add(Dying);
        }

        if (RemoveThrows is Exception thrown)
        {
            return Task.FromException<GitOutcome>(thrown);
        }

        lock (_gate)
        {
            if (!Available)
            {
                return Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, MissingCode));
            }

            _unlocked.Add(worktree.Path);
            return Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, null));
        }
    }

    public Task<string?> BranchTipAsync(WorktreeRecord worktree, CancellationToken cancellationToken) =>
        Task.FromResult(Locked(() => _tips.TryGetValue(worktree.Branch, out string? tip) ? tip : null));

    /// <summary>A commit on <paramref name="branch"/> after the user chose: its tip moves.</summary>
    public void MoveBranch(string branch) => Locked(() => _tips[branch] = CommitOf(branch + "-moved"));

    public Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken)
    {
        Record("remove");
        lock (_gate)
        {
            DyingAtSettle.Add(Dying);
        }

        if (RemoveThrows is Exception thrown)
        {
            return Task.FromException<GitOutcome>(thrown);
        }

        lock (_gate)
        {
            if (!Available)
            {
                return Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, MissingCode));
            }

            bool removed = _worktrees.RemoveAll(made => made.Path == worktree.Path) > 0;
            if (MakesFolders && Directory.Exists(worktree.Path))
            {
                Directory.Delete(worktree.Path, recursive: true);
            }

            bool moved = worktree.BranchTip is string chosen && _tips.TryGetValue(worktree.Branch, out string? now) && now != chosen;
            bool deleted = deleteBranch && !moved && _branches.Remove(worktree.Branch);
            return Task.FromResult(new GitOutcome(removed, deleted, moved && deleteBranch ? "branch_moved" : null));
        }
    }

    /// <summary>When set, the next <see cref="RemoveCleanAsync"/> refuses with this code and removes nothing; then it is cleared.</summary>
    public string? RemoveCleanRefuses { get; set; }

    public Task<GitOutcome> RemoveCleanAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        Record("remove_clean");
        string? refusal;
        lock (_gate)
        {
            refusal = RemoveCleanRefuses;
            RemoveCleanRefuses = null;
        }

        return refusal is null ? RemoveAsync(worktree, deleteBranch: true, cancellationToken) : Task.FromResult(new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, refusal));
    }

    private IReadOnlyList<BaseBranch> BasesOf(RepositoryFacts repository) =>
        _repositories.Values.FirstOrDefault(listed => listed.Facts == repository).Bases ?? [];

    private void Record(string verb)
    {
        lock (_gate)
        {
            _calls.Add(verb);
        }

        NotifyCalled();
    }

    private readonly List<(string Verb, int Times, TaskCompletionSource Done)> _callWaiters = [];

    /// <summary>
    /// Completes once <paramref name="verb"/> has been called <paramref name="times"/> times in all (feature 0014): a
    /// definite moment, for git the engine runs on its own. A <c>capture</c> or a <c>patch</c> counts once it has taken the
    /// hold set for it (<see cref="CaptureWaitsFor"/>, <see cref="PatchWaitsFor"/>), so a test that cancels next cancels the wait.
    /// </summary>
    public Task CalledAsync(string verb, int times = 1)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_calls.Count(call => call == verb) >= times)
            {
                return Task.CompletedTask;
            }

            _callWaiters.Add((verb, times, done));
        }

        return done.Task;
    }

    private void NotifyCalled()
    {
        List<TaskCompletionSource> met = [];
        lock (_gate)
        {
            for (int index = _callWaiters.Count - 1; index >= 0; index--)
            {
                (string verb, int times, TaskCompletionSource done) = _callWaiters[index];
                if (_calls.Count(call => call == verb) >= times)
                {
                    met.Add(done);
                    _callWaiters.RemoveAt(index);
                }
            }
        }

        foreach (TaskCompletionSource done in met)
        {
            done.TrySetResult();
        }
    }

    private T Locked<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }
}
