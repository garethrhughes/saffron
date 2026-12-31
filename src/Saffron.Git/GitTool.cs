using System.Globalization;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// Saffron's own git (feature 0004, section 3): every call through the pin, the fixed environment and the arguments of
/// <see cref="GitCommands"/>. Before a command that could run a filter (a checkout, <c>status</c>, a removal) the
/// repository's configuration is scanned and every filter driver it defines itself is neutralised. Git's own
/// words never leave this class: a failure is a fixed code.
/// </summary>
public sealed partial class GitTool : IGitTool
{
    public const string NotARepositoryCode = "not_a_repository";
    public const string DubiousOwnershipCode = "dubious_ownership";
    public const string BareCode = "bare";
    public const string CoreWorktreeCode = "core_worktree";
    public const string TooManyFiltersCode = "too_many_filters";
    public const string NoCommitsCode = "no_commits";
    public const string UnreachableCode = "repository_unreachable";
    public const string FailedCode = "git_failed";
    public const string TimedOutCode = "timed_out";
    public const string IncludesCode = "config_includes";
    public const string UnsupportedCode = "repository_unsupported";
    public const string BranchMovedCode = "branch_moved";

    /// <summary>The worktree's link is not the one git made (review F3): a clean removal is not tried.</summary>
    public const string LinkChangedCode = "link_changed";

    /// <summary>The worktree has a submodule's repository: a clean removal is not tried (infosec over feature 0036, M-1).</summary>
    public const string SubmodulesCode = "submodules";

    private const int ProbeLines = 6;
    private const string RemoteHead = "/HEAD";
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    private readonly GitOptions _options;

    /// <summary>Set on the tool Saffron uses, null on the canary's own.</summary>
    private readonly GitTool? _canary;
    private readonly GitRunner _runner;
    private readonly GitRuntime _runtime;
    private readonly ILogger<GitTool> _logger;

    public GitTool(GitOptions options, IFileIdentityReader files, ILogger<GitTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _files = files;
        _logger = logger;
        _runner = new GitRunner(options, logger);
        _runtime = new GitRuntime(options, files, _runner, logger);
        _canary = new GitTool(this);
    }

    /// <summary>The same git and pin, for the preflight canary's repository: it reads neither the user's configuration nor the system's.</summary>
    private GitTool(GitTool user)
    {
        _options = user._options;
        _files = user._files;
        _logger = user._logger;
        _runner = new GitRunner(user._options, user._logger, userConfiguration: false);
        _runtime = user._runtime;
    }

    public GitAvailability Availability => _runtime.Availability;

    public Task<GitAvailability> ResolveAsync(GitConsent? consent, CancellationToken cancellationToken) => _runtime.ResolveAsync(consent, cancellationToken);

    public async Task<ProbeResult> ProbeAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        (string? git, GitAvailability availability) = _runtime.Current();
        if (git is null)
        {
            return new NotUsable(availability.Status == GitStatus.Missing ? WorktreeUnavailable.GitMissing : WorktreeUnavailable.GitRefused, availability.Code ?? GitRuntime.Missing);
        }

        GitRun probe = await _runner.RunAsync(git, "probe", GitCommands.Probe(folder), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string[] lines = probe.Text.Split('\n');
        if (!probe.Succeeded)
        {
            NotUsable failure = ProbeFailure(probe, lines);
            if (failure.Reason == WorktreeUnavailable.NoCommits)
            {
                // Commands may run there all the same, so what refuses them is said first (ADR 0081, point 11).
                GitRun settings = await _runner.RunAsync(git, "config_scan", GitCommands.ConfigScan(lines[0]), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
                if (settings.Succeeded && GitConfigScan.Parse(settings.Output).ReferencesElsewhere)
                {
                    failure = new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode);
                }
            }

            return Unusable(failure);
        }

        if (lines.Length < ProbeLines || lines[3] != "false")
        {
            return Unusable(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, lines.Length >= ProbeLines && lines[3] == "true" ? BareCode : FailedCode));
        }

        string top = lines[0];
        GitRun scan = await _runner.RunAsync(git, "config_scan", GitCommands.ConfigScan(top), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scan.Succeeded)
        {
            return Unusable(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, scan.TimedOut ? TimedOutCode : FailedCode));
        }

        ConfigFacts config = GitConfigScan.Parse(scan.Output);
        string? unsupported = config.ReferencesElsewhere ? ReferenceStorage.ElsewhereCode
            : config.HasIncludes ? IncludesCode
            : config.CoreWorktreeSet ? CoreWorktreeCode
            : config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers ? TooManyFiltersCode
            : null;
        ConfigScanned(_logger, config.LocalFilterDrivers.Count, unsupported ?? "none");
        if (unsupported is not null)
        {
            return Unusable(new NotUsable(WorktreeUnavailable.RepositoryUnsupported, unsupported));
        }

        string head = lines[5];
        RepositoryFacts facts = new(
            top, lines[1], lines[2], Path.TrimEndingDirectorySeparator(lines[4]), head == "HEAD" ? null : head, GitConfigScan.HooksInsideTree(config.HooksPath, top));
        if ((await ListBasesAsync(facts, cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return Unusable(new NotUsable(WorktreeUnavailable.NoCommits, NoCommitsCode));
        }

        return new Repository(facts);
    }

    public async Task<IReadOnlyList<BaseBranch>> ListBasesAsync(RepositoryFacts repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        string git = Git();
        IReadOnlyList<string> drivers;
        try
        {
            drivers = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(repository.CommonDirectory), cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException)
        {
            return [];
        }

        GitRun listed = await _runner.RunAsync(git, "bases", GitCommands.Bases(repository.CommonDirectory), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!listed.Succeeded)
        {
            return [];
        }

        List<BaseBranch> local = [];
        List<BaseBranch> remote = [];
        foreach (string line in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split('\0', 3);
            string name = fields[0];
            DateTimeOffset? committed = CommitTimeOf(fields);
            if (name.StartsWith(LocalPrefix, StringComparison.Ordinal))
            {
                local.Add(new BaseBranch(name[LocalPrefix.Length..], IsRemote: false, committed));
            }
            else if (name.StartsWith(RemotePrefix, StringComparison.Ordinal) && !name.EndsWith(RemoteHead, StringComparison.Ordinal))
            {
                remote.Add(new BaseBranch(name[RemotePrefix.Length..], IsRemote: true, committed));
            }
        }

        return [.. local, .. remote];
    }

    /// <summary>The third field of a base's line, seconds since the epoch (DQ-48); null when git wrote none or nonsense.</summary>
    private static DateTimeOffset? CommitTimeOf(string[] fields) =>
        fields.Length > 2 && long.TryParse(fields[2].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            && seconds <= MaxUnixSeconds
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    private const long MaxUnixSeconds = 253402300799;

    public async Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(threadId);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(baseRef);
        if (threadId == CanaryRepository.WorktreeOwner && _canary is not null)
        {
            return await _canary.AddWorktreeAsync(repository, threadId, path, branch, baseRef, cancellationToken).ConfigureAwait(false);
        }

        if (!WorktreeBranches.IsValid(branch) || !Path.IsPathFullyQualified(path))
        {
            throw Fail("add", FailedCode);
        }

        if (Directory.Exists(path) || File.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            throw Fail("add", "path_exists");
        }

        // Review C: a branch by its full ref only; a short name could resolve to a tag or a local branch shadowing a remote one.
        if (!IsBranchRef(baseRef))
        {
            throw Fail("base_commit", "base_gone");
        }

        string git = Git();

        // Issue #48: before anything is made. Read for the common folder, as the removal reads it, so what is made can be removed; and for the
        // checkout's own git folder, which a conditional include may match and the common folder not (ADR 0075, amendment 7). The call below is given
        // that same folder, never left to find it: through a link git would match the path it found as well. The preflight canary's repository holds only what Saffron planted: no agent has written there.
        AgentTrees? trees = threadId == CanaryRepository.WorktreeOwner ? null : TreesOf(new WorktreeRecord(threadId, repository.CommonDirectory, path, branch, string.Empty) { Checkout = repository.TopLevel });
        IReadOnlyList<string> common = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(repository.CommonDirectory), cancellationToken, trees, CheckoutFilters).ConfigureAwait(false);
        IReadOnlyList<string> own = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(repository.GitDirectory, repository.TopLevel), cancellationToken, trees, CheckoutFilters).ConfigureAwait(false);
        IReadOnlyList<string> drivers = [.. common.Union(own, StringComparer.Ordinal)];
        GitRun resolved = await _runner.RunAsync(git, "base_commit", GitCommands.BaseCommit(repository.CommonDirectory, baseRef), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string sha = resolved.Text.Trim();
        if (!resolved.Succeeded || !IsObjectId(sha))
        {
            throw Fail("base_commit", resolved.TimedOut ? TimedOutCode : "base_gone");
        }

        GitRun made = await _runner.RunAsync(git, "worktree_add", GitCommands.AddWorktree(repository.GitDirectory, repository.TopLevel, branch, path, sha), readOnly: false, drivers, _options.WorktreeTimeout, cancellationToken, new GitCall(Trees: trees)).ConfigureAwait(false);
        if (!made.Succeeded)
        {
            string code = made.TimedOut ? TimedOutCode
                : made.ErrorText.Contains("a branch named", StringComparison.Ordinal) && made.ErrorText.Contains("already exists", StringComparison.Ordinal) ? "branch_exists"
                : made.ErrorText.Contains("already exists", StringComparison.Ordinal) ? "path_exists"
                : FailedCode;
            if (code == TimedOutCode)
            {
                // Git may have made the branch and part of the worktree before it was killed; both are Saffron's.
                await RemoveAsync(new WorktreeRecord(threadId, repository.CommonDirectory, path, branch, sha) { Checkout = repository.TopLevel }, deleteBranch: true, CancellationToken.None).ConfigureAwait(false);
            }

            throw Fail("worktree_add", code);
        }

        WorktreeRecord record = new(threadId, repository.CommonDirectory, path, branch, sha) { Checkout = repository.TopLevel };
        await CheckOutAsync(git, record, drivers, trees, cancellationToken).ConfigureAwait(false);
        return record;
    }

    /// <summary>
    /// Review A2: the worktree was made without files. Its configuration is read as git reads it there (a conditional
    /// include would show), every filter driver found is neutralised with the top level's, and only then are the files
    /// checked out. Anything refused or failed removes the worktree and its branch, both Saffron's.
    /// </summary>
    private async Task CheckOutAsync(string git, WorktreeRecord record, IReadOnlyList<string> drivers, AgentTrees? trees, CancellationToken cancellationToken)
    {
        string admin = AdministrativeFolder(record);
        string code;
        try
        {
            IReadOnlyList<string> inside = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(admin, record.Path), cancellationToken, trees, CheckoutFilters).ConfigureAwait(false);
            GitRun checkedOut = await _runner.RunAsync(git, "checkout", GitCommands.CheckOut(admin, record.Path), readOnly: false, [.. drivers.Union(inside, StringComparer.Ordinal)], _options.WorktreeTimeout, cancellationToken, new GitCall(Trees: trees)).ConfigureAwait(false);
            if (checkedOut.Succeeded && !checkedOut.ProgramLeftOut)
            {
                return;
            }

            code = checkedOut.ProgramLeftOut ? WorktreeCodes.ProgramLeftOut : Code(checkedOut);
        }
        catch (GitOperationException failure)
        {
            code = failure.Code;
        }

        await RemoveAsync(record, deleteBranch: true, looksInside: false, CancellationToken.None).ConfigureAwait(false);
        throw Fail("checkout", code);
    }

    public async Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (_canary is not null)
        {
            return await _canary.MakeCanaryRepositoryAsync(folder, cancellationToken).ConfigureAwait(false);
        }

        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder) || Directory.Exists(Path.Combine(folder, ".git")))
        {
            throw Fail("canary", FailedCode);
        }

        string git = Git();
        foreach ((string verb, IReadOnlyList<string> arguments) in new[]
        {
            ("canary_init", GitCommands.Init(folder)), ("canary_add", GitCommands.AddAll(folder)), ("canary_commit", GitCommands.CanaryCommit(folder)),
        })
        {
            // The new repository's configuration is git's own default: no driver of its own to neutralise.
            GitRun run = await _runner.RunAsync(git, verb, arguments, readOnly: false, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            if (!run.Succeeded)
            {
                throw Fail(verb, Code(run));
            }
        }

        return await ProbeAsync(folder, cancellationToken).ConfigureAwait(false) is Repository { Facts: RepositoryFacts facts } ? facts : throw Fail("canary", FailedCode);
    }

    public async Task<WorktreeFacts> InspectAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        bool present = Directory.Exists(worktree.Path);
        (string? git, _) = _runtime.Current();
        bool reachable = git is not null && Directory.Exists(worktree.CommonDirectory);
        if (!reachable)
        {
            return new WorktreeFacts(present, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: false);
        }

        IReadOnlyList<string>? drivers;
        bool removalRefused = false;
        string? refusedSetting = null;
        bool filtersReach = false;
        bool settingsInProject = false;
        AgentTrees trees = TreesOf(worktree);
        try
        {
            (ConfigFacts config, settingsInProject) = await ScanConfigAsync(git!, GitCommands.ConfigScanWithOriginsAt(worktree.CommonDirectory), trees, cancellationToken).ConfigureAwait(false);
            drivers = config.LocalFilterDrivers;

            // With the settings in the project a removal is done without git, so no hook is in its way.
            removalRefused = !settingsInProject && HooksReach(config, trees);
            refusedSetting = removalRefused ? HookAtFault(config, trees) : null;
            filtersReach = !settingsInProject && FiltersReach(config, trees, ChangeFilters);
        }
        catch (GitOperationException)
        {
            drivers = null;
        }

        // Review F3: git runs in the worktree only while its link is the one git made, never through one an agent rewrote.
        // Nor when a filter it would run, or the user's settings, is where an agent can change it: a look at the thread's worktree is no press of the user's.
        bool changesChecked = !present || (drivers is not null && !settingsInProject && !filtersReach && LinkIntact(worktree));
        int count = 0;
        int onNoBranch = 0;
        IReadOnlyList<string>? inside = null;
        if (present && changesChecked)
        {
            try
            {
                (ConfigFacts config, settingsInProject) = await ScanConfigAsync(git!, GitCommands.ConfigScanWithOriginsAt(AdministrativeFolder(worktree), worktree.Path), trees, cancellationToken).ConfigureAwait(false);
                filtersReach = !settingsInProject && FiltersReach(config, trees, ChangeFilters);
                changesChecked = !settingsInProject && !filtersReach;
                inside = config.LocalFilterDrivers;
            }
            catch (GitOperationException)
            {
                // The worktree's own configuration is refused: git is not run there either.
                changesChecked = false;
            }
        }

        if (present && changesChecked && inside is not null)
        {
            string admin = AdministrativeFolder(worktree);
            GitRun status = await _runner.RunAsync(git!, "status", GitCommands.Status(admin, worktree.Path), readOnly: true, [.. drivers!.Union(inside, StringComparer.Ordinal)], _options.CommandTimeout, cancellationToken, new GitCall(Trees: trees)).ConfigureAwait(false);

            // A status that could not be read warns: the prompt then says changes may be lost, as for one not checked.
            if (status.Succeeded && !status.ProgramLeftOut)
            {
                count = PorcelainStatus.CountChanges(status.Text);
            }
            else
            {
                changesChecked = false;
            }

            // Not told: what a removal loses is as unknown as for changes not checked.
            int? counted = await CommitsOnNoBranchAsync(git!, worktree, [.. drivers!.Union(inside, StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);
            onNoBranch = counted ?? 0;
            changesChecked &= counted is not null;
        }

        int commits = 0;
        if (drivers is not null)
        {
            GitRun ahead = await _runner.RunAsync(
                git!, "commits_ahead", GitCommands.CommitsAhead(worktree.CommonDirectory, worktree.BaseCommit, worktree.Branch), readOnly: true, drivers,
                _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            commits = ahead.Succeeded && int.TryParse(ahead.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int counted) ? counted : 0;
        }

        return new WorktreeFacts(present, count, commits, RepositoryReachable: true, changesChecked, removalRefused) { CommitsOnNoBranch = onNoBranch, FiltersReachTree = present && filtersReach, SettingsInProject = settingsInProject, RefusedSetting = refusedSetting };
    }

    /// <summary>
    /// The commits a removal of the worktree would lose with its <c>HEAD</c> (feature 0057, AC-3): none while <c>HEAD</c> names a branch, which stays or is asked about on its own. Null
    /// when it can't be told.
    /// </summary>
    private async Task<int?> CommitsOnNoBranchAsync(string git, WorktreeRecord worktree, IReadOnlyList<string> drivers, CancellationToken cancellationToken)
    {
        string admin = AdministrativeFolder(worktree);
        GitRun head = await _runner.RunAsync(git, "worktree_head", GitCommands.CurrentBranch(admin, worktree.Path), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (head.Succeeded)
        {
            return head.Text.StartsWith(LocalPrefix, StringComparison.Ordinal) ? 0 : null;
        }

        if (head is not { ExitCode: 1, TimedOut: false } || !IsObjectId(worktree.BaseCommit))
        {
            return null;
        }

        GitRun counted = await _runner.RunAsync(git, "commits_on_no_branch", GitCommands.CommitsOnNoBranch(admin, worktree.BaseCommit), readOnly: true, drivers, _options.CommandTimeout, cancellationToken, new GitCall(WholeHistory: true)).ConfigureAwait(false);
        return CountOf(counted);
    }

    /// <summary>Whether the worktree's <c>HEAD</c> is on its branch, or has no commit the branch lacks (feature 0057, AC-3). False when it can't be told.</summary>
    private async Task<bool> HeadIsInBranchAsync(string git, WorktreeRecord worktree, IReadOnlyList<string> drivers, CancellationToken cancellationToken)
    {
        string admin = AdministrativeFolder(worktree);
        string branch = LocalPrefix + worktree.Branch;
        GitRun head = await _runner.RunAsync(git, "worktree_head", GitCommands.CurrentBranch(admin, worktree.Path), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (head.Succeeded && head.Text.Trim() == branch)
        {
            return true;
        }

        GitRun beyond = await _runner.RunAsync(git, "head_beyond_branch", GitCommands.CommitsAhead(admin, branch, HeadName), readOnly: true, drivers, _options.CommandTimeout, cancellationToken, new GitCall(WholeHistory: true)).ConfigureAwait(false);
        return CountOf(beyond) == 0;
    }

    /// <summary>What <c>rev-list --count</c> said; null when it didn't.</summary>
    private static int? CountOf(GitRun run) =>
        run.Succeeded && int.TryParse(run.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : null;

    public async Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        (string? git, _) = _runtime.Current();
        if (git is null || !Directory.Exists(worktree.CommonDirectory))
        {
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, UnreachableCode);
        }

        IReadOnlyList<string> drivers;
        try
        {
            drivers = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(worktree.CommonDirectory), cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException failure)
        {
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, failure.Code);
        }

        GitRun unlocked = await _runner.RunAsync(git, "worktree_unlock", GitCommands.Unlock(worktree.CommonDirectory, worktree.Path), readOnly: false, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);

        // "is not locked" is the outcome asked for.
        bool done = unlocked.Succeeded || unlocked.ErrorText.Contains("is not locked", StringComparison.Ordinal);
        return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, done ? null : Code(unlocked));
    }

    public async Task<string?> BranchTipAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        (string? git, _) = _runtime.Current();
        if (git is null || !Directory.Exists(worktree.CommonDirectory) || !WorktreeBranches.IsValid(worktree.Branch))
        {
            return null;
        }

        IReadOnlyList<string> drivers;
        try
        {
            drivers = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(worktree.CommonDirectory), cancellationToken).ConfigureAwait(false);
        }
        catch (GitOperationException)
        {
            return null;
        }

        GitRun tip = await _runner.RunAsync(git, "branch_tip", GitCommands.BaseCommit(worktree.CommonDirectory, LocalPrefix + worktree.Branch), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string sha = tip.Text.Trim();
        return tip.Succeeded && IsObjectId(sha) ? sha : null;
    }

    public Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken) => RemoveAsync(worktree, deleteBranch, looksInside: true, cancellationToken);

    /// <param name="looksInside">False for one Saffron is still making, whose branch goes with it: these calls read the common folder's configuration alone.</param>
    private async Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, bool looksInside, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        (string? git, _) = _runtime.Current();
        if (git is null || !Directory.Exists(worktree.CommonDirectory))
        {
            // The repository cannot be reached (moved, deleted, or git refused): the folder in Saffron's data folder
            // is removed directly, and the branch stays where it is (section 4.5).
            PrivateFiles.DeleteDirectory(worktree.Path);
            return new GitOutcome(WorktreeRemoved: true, BranchDeleted: false, UnreachableCode);
        }

        IReadOnlyList<string>? drivers;
        string? refused = null;
        try
        {
            drivers = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(worktree.CommonDirectory), cancellationToken, TreesOf(worktree)).ConfigureAwait(false);
            if (looksInside && await SettingsShownInsideAsync(git, worktree, cancellationToken).ConfigureAwait(false))
            {
                throw Fail("config_scan", WorktreeCodes.SettingsInProject);
            }
        }
        catch (GitOperationException failure) when (failure.Code == WorktreeCodes.HooksReachTree)
        {
            // Issue #48: nothing touched, the folder neither: without its branch it would be half a removal.
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, failure.Code);
        }
        catch (GitOperationException failure)
        {
            drivers = null;
            refused = failure.Code == WorktreeCodes.SettingsInProject ? failure.Code : UnsupportedCode;
        }

        bool present = Directory.Exists(worktree.Path) || new FileInfo(worktree.Path).LinkTarget is not null;
        bool worktreeGone;
        string? code;
        if (drivers is null || (present && !LinkIntact(worktree)))
        {
            // Review F3: no git in a worktree whose link an agent rewrote, nor with a configuration Saffron refuses. The
            // folder is Saffron's, in its data folder: deleted without following a link; git's record of it only when it
            // names this worktree.
            RemoveDirectly(worktree);
            worktreeGone = true;
            code = refused;
            WorktreeRemovedDirectly(_logger, refused ?? "link_changed");
            if (drivers is null)
            {
                return new GitOutcome(worktreeGone, BranchDeleted: false, code);
            }
        }
        else
        {
            await UnlockAsync(worktree, cancellationToken).ConfigureAwait(false);
            GitRun removed = await _runner.RunAsync(git, "worktree_remove", GitCommands.Remove(worktree.CommonDirectory, worktree.Path), readOnly: false, drivers, _options.WorktreeTimeout, cancellationToken, new GitCall(Trees: TreesOf(worktree))).ConfigureAwait(false);
            worktreeGone = removed.Succeeded || (!Directory.Exists(worktree.Path) && removed.ErrorText.Contains("is not a working tree", StringComparison.Ordinal));
            code = worktreeGone ? null : Code(removed);
            if (!worktreeGone)
            {
                // Infosec, round 2: git's removal failed part way (an agent made a folder it cannot delete). The folder is
                // Saffron's, in its data folder: removed directly, git's record only when it names it back.
                try
                {
                    RemoveDirectly(worktree);
                    worktreeGone = !Directory.Exists(worktree.Path);
                    code = worktreeGone ? null : code;
                    WorktreeRemovedDirectly(_logger, "git_remove_failed");
                }
                catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                {
                    // Kept pending: the next start tries again.
                }
            }
        }

        if (!deleteBranch)
        {
            return new GitOutcome(worktreeGone, BranchDeleted: false, code);
        }

        (bool branchDeleted, string? branchCode) = await DeleteBranchAtTipAsync(git, worktree, drivers, cancellationToken).ConfigureAwait(false);
        return new GitOutcome(worktreeGone, branchDeleted, code ?? branchCode);
    }

    /// <summary>
    /// Whether the worktree's own configuration alone, which a conditional include may match and the common folder's not, shows the user's settings in the
    /// project: the removal then does what <see cref="InspectAsync"/>'s answer told the user it would.
    /// </summary>
    private async Task<bool> SettingsShownInsideAsync(string git, WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        if (!LinkIntact(worktree))
        {
            return false;
        }

        try
        {
            return (await ScanConfigAsync(git, GitCommands.ConfigScanWithOriginsAt(AdministrativeFolder(worktree), worktree.Path), TreesOf(worktree), cancellationToken).ConfigureAwait(false)).SettingsInTree;
        }
        catch (GitOperationException)
        {
            // Refused for another reason: the removal does not run git in the worktree's own folder.
            return false;
        }
    }

    public async Task<GitOutcome> RemoveCleanAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        (string? git, _) = _runtime.Current();
        if (git is null || !Directory.Exists(worktree.CommonDirectory))
        {
            return Refused(UnreachableCode);
        }

        // Infosec over feature 0036, M-1: nothing here deletes a file itself. Every check that fails keeps everything.
        string admin = AdministrativeFolder(worktree);
        AgentTrees trees = TreesOf(worktree);
        IReadOnlyList<string> drivers;
        try
        {
            drivers = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(worktree.CommonDirectory), cancellationToken, trees, ChangeFilters).ConfigureAwait(false);
            if (!LinkIntact(worktree))
            {
                return Refused(LinkChangedCode);
            }

            IReadOnlyList<string> inside = await ScanAsync(git, GitCommands.ConfigScanWithOriginsAt(admin, worktree.Path), cancellationToken, trees, ChangeFilters).ConfigureAwait(false);
            drivers = [.. drivers.Union(inside, StringComparer.Ordinal)];
        }
        catch (GitOperationException failure)
        {
            return Refused(failure.Code);
        }

        // A submodule's own repository: git refuses it without --force too, but it is not asked to look into one Saffron did not make.
        if (Directory.Exists(Path.Combine(admin, "modules")))
        {
            return Refused(SubmodulesCode);
        }

        // Feature 0057, AC-3: git calls a worktree clean wherever its HEAD is, and a commit on no branch goes with it.
        if (!await HeadIsInBranchAsync(git, worktree, drivers, cancellationToken).ConfigureAwait(false))
        {
            return Refused(WorktreeCodes.HeadElsewhere);
        }

        GitOutcome unlocked = await UnlockAsync(worktree, cancellationToken).ConfigureAwait(false);
        if (unlocked.Code is string notUnlocked)
        {
            return Refused(notUnlocked);
        }

        GitRun removed = await _runner.RunAsync(git, "worktree_remove_clean", GitCommands.RemoveIfClean(worktree.CommonDirectory, worktree.Path), readOnly: false, drivers, _options.WorktreeTimeout, cancellationToken, new GitCall(Trees: trees)).ConfigureAwait(false);
        if (!removed.Succeeded)
        {
            // Git refused (changes, untracked files, a submodule) or failed: the worktree keeps its lock, as Saffron made it.
            GitRun locked = await _runner.RunAsync(git, "worktree_lock", GitCommands.Lock(worktree.CommonDirectory, worktree.Path), readOnly: false, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            string code = Code(removed);
            CleanRemovalRefused(_logger, code, locked.Succeeded);
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, code);
        }

        (bool branchDeleted, string? branchCode) = await DeleteBranchAtTipAsync(git, worktree, drivers, cancellationToken).ConfigureAwait(false);
        return new GitOutcome(WorktreeRemoved: true, branchDeleted, branchCode);

        GitOutcome Refused(string code)
        {
            CleanRemovalRefused(_logger, code, true);
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, code);
        }
    }

    /// <summary>The worktree's branch deleted, only while it is at <see cref="WorktreeRecord.BranchTip"/> when one is given (review E).</summary>
    private async Task<(bool Deleted, string? Code)> DeleteBranchAtTipAsync(string git, WorktreeRecord worktree, IReadOnlyList<string> drivers, CancellationToken cancellationToken)
    {
        if (worktree.BranchTip is string chosen && await BranchTipAsync(worktree, cancellationToken).ConfigureAwait(false) is string now && now != chosen)
        {
            // Review E: the branch moved after the user chose Remove (a cut-short removal finished later): it stays.
            BranchKept(_logger, BranchMovedCode);
            return (false, BranchMovedCode);
        }

        GitRun deleted = await _runner.RunAsync(git, "branch_delete", GitCommands.DeleteBranch(worktree.CommonDirectory, worktree.Branch), readOnly: false, drivers, _options.CommandTimeout, cancellationToken, new GitCall(Trees: TreesOf(worktree))).ConfigureAwait(false);
        return (deleted.Succeeded, deleted.Succeeded || deleted.ErrorText.Contains("not found", StringComparison.Ordinal) ? null : Code(deleted));
    }

    private static NotUsable ProbeFailure(GitRun probe, string[] lines)
    {
        string error = probe.ErrorText;
        return probe.TimedOut ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, TimedOutCode)
            : StopsAtReferences(probe) ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, ReferenceStorage.ElsewhereCode)
            : error.Contains("dubious ownership", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, DubiousOwnershipCode)
            : error.Contains("must be run in a work tree", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, BareCode)
            : error.Contains("ambiguous argument 'HEAD'", StringComparison.Ordinal) && lines.Length >= ProbeLines - 1 ? new NotUsable(WorktreeUnavailable.NoCommits, NoCommitsCode)
            : error.Contains("not a git repository", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.NotARepository, NotARepositoryCode)
            : new NotUsable(WorktreeUnavailable.RepositoryUnsupported, FailedCode);
    }

    /// <summary>A git before 2.54 stops at a <c>refStorage</c> that is not a format's name, saying so.</summary>
    private static bool StopsAtReferences(GitRun run) => run.ErrorText.Contains("extensions.refstorage", StringComparison.OrdinalIgnoreCase);

    private static string Code(GitRun run) => run.TimedOut ? TimedOutCode : FailedCode;

    private static bool IsBranchRef(string reference) =>
        (reference.StartsWith(LocalPrefix, StringComparison.Ordinal) && WorktreeBranches.IsValid(reference[LocalPrefix.Length..]))
        || (reference.StartsWith(RemotePrefix, StringComparison.Ordinal) && WorktreeBranches.IsValid(reference[RemotePrefix.Length..]));

    private static bool IsObjectId(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);

    /// <summary>Why New worktree is not offered; Core logs it (1066) with the project's id.</summary>
    private static NotUsable Unusable(NotUsable reason) => reason;

    /// <summary>The pinned git, or a <see cref="GitOperationException"/> with why there is none.</summary>
    private string Git()
    {
        (string? git, GitAvailability availability) = _runtime.Current();
        return git ?? throw new GitOperationException(availability.Status == GitStatus.Changed ? GitRuntime.Changed : availability.Code ?? GitRuntime.Missing);
    }

    /// <summary>
    /// The filter drivers the configuration read by <paramref name="scan"/> defines itself. A scan that fails, an include of
    /// any kind (review A1) or too many drivers refuses the command (<see cref="GitOperationException"/>). With <paramref name="trees"/>,
    /// for a command that makes or removes a worktree or its branch, so do the user's settings in one of them (<see cref="SettingsInTree"/>), and a
    /// configuration hook that reaches into one (issue #48); and with <paramref name="filters"/>, the variables of the filters that command runs, so does such a filter.
    /// </summary>
    private async Task<IReadOnlyList<string>> ScanAsync(string git, IReadOnlyList<string> scan, CancellationToken cancellationToken, AgentTrees? trees = null, string[]? filters = null)
    {
        (ConfigFacts config, bool settingsInTree) = await ScanConfigAsync(git, scan, trees, cancellationToken).ConfigureAwait(false);
        return settingsInTree ? throw Fail("config_scan", WorktreeCodes.SettingsInProject)
            : trees is not null && HooksReach(config, trees) ? throw Fail("config_scan", WorktreeCodes.HooksReachTree, HookAtFault(config, trees))
            : trees is not null && filters is not null && FiltersReach(config, trees, filters) ? throw Fail("config_scan", WorktreeCodes.FiltersReachTree, FilterAtFault(config, trees, filters))
            : config.LocalFilterDrivers;
    }

    /// <summary>
    /// Whether a hook of the configuration, whatever its event, refuses making or removing a worktree: one the repository's own configuration
    /// sets, as its hooks and filters are switched off there and git has no such switch for this one; or one that names something in
    /// <paramref name="trees"/>, the commit's and the push's own look. Those calls run hooks from the
    /// worktree or the checkout, so a relative path is taken from both.
    /// </summary>
    private static bool HooksReach(ConfigFacts config, AgentTrees trees) =>
        config.RepositoryHasConfigHooks
        || trees.Checkouts.Prepend(trees.RunsIn).Any(folder => ConfigHooksRefused(config, runHooks: true, trees.At(folder)));

    /// <summary>The name of the hook setting <see cref="HooksReach"/> refused, to show the user; null when none can be named. It decides nothing.</summary>
    private static string? HookAtFault(ConfigFacts config, AgentTrees trees) =>
        (config.HookPrograms.FirstOrDefault(GitConfigScan.IsRepositorys)
            ?? config.HookPrograms.FirstOrDefault(entry => Reaches(entry, trees, WorkTreeReach.CommandReaches))) is { } hook ? SettingShown(hook.Key) : null;

    /// <summary>As <see cref="HookAtFault"/>, for what <see cref="FiltersReach"/> refused.</summary>
    private static string? FilterAtFault(ConfigFacts config, AgentTrees trees, string[] variables)
    {
        ConfigEntry? filter = config.FilterPrograms.FirstOrDefault(entry => Runs(entry, config, variables) && Reaches(entry, trees, WorkTreeReach.FilterReaches))
            ?? config.ServerPrograms.FirstOrDefault(entry => Reaches(entry, trees, ServerProgramReaches));
        return filter is null ? null : SettingShown(filter.Key);
    }

    /// <summary>What a checkout runs over the files it writes.</summary>
    private static readonly string[] CheckoutFilters = ["smudge", "process"];

    /// <summary>What a look for changes runs over the files it reads: <c>status</c>, and a removal that is not forced.</summary>
    private static readonly string[] ChangeFilters = ["clean", "process"];

    /// <summary>
    /// Whether a filter with one of <paramref name="variables"/> is where an agent can write, or takes its code from there (the commit's own look). A
    /// driver the repository defines itself is emptied on every such call, so it is passed over.
    /// When a checkout runs one, <c>core.sshCommand</c> and <c>core.askPass</c> are looked at too: git-lfs runs them to fetch a file it does not have.
    /// </summary>
    private static bool FiltersReach(ConfigFacts config, AgentTrees trees, string[] variables)
    {
        ConfigEntry[] run = [.. config.FilterPrograms.Where(entry => Runs(entry, config, variables))];
        return run.Any(entry => Reaches(entry, trees, WorkTreeReach.FilterReaches))
            || (run.Length > 0 && ReferenceEquals(variables, CheckoutFilters)
                && config.ServerPrograms.Any(entry => Reaches(entry, trees, ServerProgramReaches)));
    }

    private static bool ServerProgramReaches(string value, AgentTrees trees) => WorkTreeReach.ProgramReaches(value, trees) || FolderSearch.TakesCode(value);

    private static bool Reaches(ConfigEntry entry, AgentTrees trees, Func<string, AgentTrees, bool> valueReaches) =>
        trees.Checkouts.Prepend(trees.RunsIn).Any(folder => valueReaches(entry.Value!, trees.At(folder)));

    private static bool Runs(ConfigEntry entry, ConfigFacts config, string[] variables)
    {
        int last = entry.Key.LastIndexOf('.');
        string driver = entry.Key[(entry.Key.IndexOf('.', StringComparison.Ordinal) + 1)..last];
        return variables.Contains(entry.Key[(last + 1)..], StringComparer.OrdinalIgnoreCase) && !config.LocalFilterDrivers.Contains(driver, StringComparer.Ordinal);
    }

    private static AgentTrees TreesOf(WorktreeRecord worktree) => AgentTrees.Of(worktree.Path, AdministrativeFolder(worktree), worktree.CommonDirectory, worktree.Checkout);

    /// <summary>The configuration <paramref name="scan"/> reads, and with <paramref name="trees"/> whether the user's settings are in one of them (<see cref="SettingsInTree"/>).</summary>
    private async Task<(ConfigFacts Config, bool SettingsInTree)> ScanConfigAsync(string git, IReadOnlyList<string> scan, AgentTrees? trees, CancellationToken cancellationToken)
    {
        GitRun scanned = await _runner.RunAsync(git, "config_scan", scan, readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scanned.Succeeded)
        {
            throw Fail("config_scan", scanned.TimedOut ? TimedOutCode : StopsAtReferences(scanned) ? UnsupportedCode : FailedCode);
        }

        IReadOnlyList<ConfigEntry> entries = GitConfigScan.Entries(scanned.Output, withOrigins: true);
        ConfigFacts config = GitConfigScan.Parse(entries);
        if (config.HasIncludes || config.CoreWorktreeSet || config.ReferencesElsewhere || config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers)
        {
            throw Fail("config_scan", UnsupportedCode);
        }

        return (config, trees is not null && SettingsInTree(entries, trees));
    }

    /// <summary>Git names a worktree's administrative folder after the worktree's folder.</summary>
    private static string AdministrativeFolder(WorktreeRecord worktree) =>
        Path.Combine(worktree.CommonDirectory, "worktrees", Path.GetFileName(Path.TrimEndingDirectorySeparator(worktree.Path)));

    /// <summary>
    /// Review F3: the worktree is a folder, not a link; its <c>.git</c> a regular file whose one line names its own
    /// administrative folder; that folder real, and its <c>gitdir</c> naming this worktree's <c>.git</c> back.
    /// </summary>
    internal static bool LinkIntact(WorktreeRecord worktree)
    {
        string admin = AdministrativeFolder(worktree);
        string link = Path.Combine(worktree.Path, ".git");
        DirectoryInfo root = new(worktree.Path);
        FileInfo file = new(link);
        DirectoryInfo adminFolder = new(admin);
        if (!root.Exists || root.LinkTarget is not null || !file.Exists || file.LinkTarget is not null || !adminFolder.Exists || adminFolder.LinkTarget is not null)
        {
            return false;
        }

        return ReadSmall(link) is string text && text.TrimEnd('\n') == "gitdir: " + admin && NamesBack(admin, link);
    }

    /// <summary>The administrative folder's <c>gitdir</c> file names <paramref name="link"/>.</summary>
    private static bool NamesBack(string admin, string link) =>
        ReadSmall(Path.Combine(admin, "gitdir")) is string back && back.TrimEnd('\n') == link;

    private static string? ReadSmall(string path)
    {
        try
        {
            FileInfo file = new(path);
            return file.Exists && file.LinkTarget is null && file.Length <= 4096 ? File.ReadAllText(path) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Gives the owner write on every folder under <paramref name="folder"/> that is not a link, so it can be emptied; never follows a link.</summary>
    private static void MakeFoldersWritable(DirectoryInfo folder)
    {
        if (!folder.Exists || folder.LinkTarget is not null || OperatingSystem.IsWindows())
        {
            return;
        }

        folder.UnixFileMode |= UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        foreach (DirectoryInfo child in folder.EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 }))
        {
            MakeFoldersWritable(child);
        }
    }

    /// <summary>
    /// The worktree's folder deleted as it is (a link is unlinked, never followed), and git's record of it only after its
    /// <c>gitdir</c> is checked to name this worktree (review F3).
    /// </summary>
    private static void RemoveDirectly(WorktreeRecord worktree)
    {
        string admin = AdministrativeFolder(worktree);
        bool ours = new DirectoryInfo(admin) is { Exists: true, LinkTarget: null } && NamesBack(admin, Path.Combine(worktree.Path, ".git"));
        if (new FileInfo(worktree.Path).LinkTarget is not null)
        {
            File.Delete(worktree.Path);
        }
        else
        {
            MakeFoldersWritable(new DirectoryInfo(worktree.Path));
            PrivateFiles.DeleteDirectory(worktree.Path);
        }

        if (ours)
        {
            Directory.Delete(admin, recursive: true);
        }
    }

    private GitOperationException Fail(string verb, string code, string? setting = null)
    {
        GitRunner.Failed(_logger, verb, code);
        return new GitOperationException(code) { Setting = setting };
    }

    [LoggerMessage(EventId = 6023, Level = LogLevel.Information, Message = "Git worktree kept after a merge: {Reason}, lock kept {Locked}")]
    private static partial void CleanRemovalRefused(ILogger logger, string reason, bool locked);

    [LoggerMessage(EventId = 6005, Level = LogLevel.Warning, Message = "Git branch kept on removal: {Reason}")]
    private static partial void BranchKept(ILogger logger, string reason);

    [LoggerMessage(EventId = 6004, Level = LogLevel.Warning, Message = "Git worktree removed by Saffron without git: {Reason}")]
    private static partial void WorktreeRemovedDirectly(ILogger logger, string reason);

    [LoggerMessage(EventId = 6003, Level = LogLevel.Debug, Message = "Git config scan: {Drivers} local filter drivers neutralised; unsupported {Reason}")]
    private static partial void ConfigScanned(ILogger logger, int drivers, string reason);
}
