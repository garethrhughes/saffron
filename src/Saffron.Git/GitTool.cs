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

    private const int ProbeLines = 6;
    private const string RemoteHead = "/HEAD";
    private const string LocalPrefix = "refs/heads/";
    private const string RemotePrefix = "refs/remotes/";

    private readonly GitOptions _options;
    private readonly GitRunner _runner;
    private readonly GitRuntime _runtime;
    private readonly ILogger<GitTool> _logger;

    public GitTool(GitOptions options, IFileIdentityReader files, ILogger<GitTool> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _logger = logger;
        _runner = new GitRunner(options, logger);
        _runtime = new GitRuntime(options, files, _runner, logger);
    }

    public GitAvailability Availability => _runtime.Availability;

    public Task<GitAvailability> ResolveAsync(CancellationToken cancellationToken) => _runtime.ResolveAsync(cancellationToken);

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
            return Unusable(ProbeFailure(probe, lines));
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
        string? unsupported = config.CoreWorktreeSet ? CoreWorktreeCode : config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers ? TooManyFiltersCode : null;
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
        GitRun listed = await _runner.RunAsync(git, "bases", GitCommands.Bases(repository.TopLevel), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!listed.Succeeded)
        {
            return [];
        }

        List<BaseBranch> local = [];
        List<BaseBranch> remote = [];
        foreach (string line in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string name = line.Split('\0', 2)[0];
            if (name.StartsWith(LocalPrefix, StringComparison.Ordinal))
            {
                local.Add(new BaseBranch(name[LocalPrefix.Length..], IsRemote: false));
            }
            else if (name.StartsWith(RemotePrefix, StringComparison.Ordinal) && !name.EndsWith(RemoteHead, StringComparison.Ordinal))
            {
                remote.Add(new BaseBranch(name[RemotePrefix.Length..], IsRemote: true));
            }
        }

        return [.. local, .. remote];
    }

    public async Task<WorktreeRecord> AddWorktreeAsync(RepositoryFacts repository, string threadId, string path, string branch, string baseRef, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(threadId);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(baseRef);
        if (!WorktreeBranches.IsValid(branch) || !Path.IsPathFullyQualified(path))
        {
            throw Fail("add", FailedCode);
        }

        if (Directory.Exists(path) || File.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            throw Fail("add", "path_exists");
        }

        string git = Git();
        IReadOnlyList<string> drivers = await LocalDriversAsync(git, repository.TopLevel, cancellationToken).ConfigureAwait(false);
        GitRun resolved = await _runner.RunAsync(git, "base_commit", GitCommands.BaseCommit(repository.TopLevel, baseRef), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string sha = resolved.Text.Trim();
        if (!resolved.Succeeded || !IsObjectId(sha))
        {
            throw Fail("base_commit", resolved.TimedOut ? TimedOutCode : "base_gone");
        }

        GitRun made = await _runner.RunAsync(git, "worktree_add", GitCommands.AddWorktree(repository.TopLevel, branch, path, sha), readOnly: false, drivers, _options.WorktreeTimeout, cancellationToken).ConfigureAwait(false);
        if (!made.Succeeded)
        {
            string code = made.TimedOut ? TimedOutCode
                : made.ErrorText.Contains("a branch named", StringComparison.Ordinal) && made.ErrorText.Contains("already exists", StringComparison.Ordinal) ? "branch_exists"
                : made.ErrorText.Contains("already exists", StringComparison.Ordinal) ? "path_exists"
                : FailedCode;
            if (code == TimedOutCode)
            {
                // Git may have made the branch and part of the worktree before it was killed; both are Saffron's.
                await RemoveAsync(new WorktreeRecord(threadId, repository.CommonDirectory, path, branch, sha), deleteBranch: true, CancellationToken.None).ConfigureAwait(false);
            }

            throw Fail("worktree_add", code);
        }

        return new WorktreeRecord(threadId, repository.CommonDirectory, path, branch, sha);
    }

    public async Task<RepositoryFacts> MakeCanaryRepositoryAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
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
            return new WorktreeFacts(present, HasUncommittedChanges: false, CommitsAhead: 0, RepositoryReachable: false);
        }

        bool changes = false;
        if (present)
        {
            IReadOnlyList<string> drivers = await LocalDriversAsync(git!, worktree.Path, cancellationToken).ConfigureAwait(false);
            GitRun status = await _runner.RunAsync(git!, "status", GitCommands.Status(worktree.Path), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);

            // A status that could not be read warns: the prompt then says changes may be lost.
            changes = !status.Succeeded || status.Output.Length > 0;
        }

        GitRun ahead = await _runner.RunAsync(
            git!, "commits_ahead", GitCommands.CommitsAhead(present ? worktree.Path : worktree.CommonDirectory, worktree.BaseCommit, worktree.Branch), readOnly: true, [],
            _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        int commits = ahead.Succeeded && int.TryParse(ahead.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int counted) ? counted : 0;
        return new WorktreeFacts(present, changes, commits, RepositoryReachable: true);
    }

    public async Task<GitOutcome> UnlockAsync(WorktreeRecord worktree, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(worktree);
        (string? git, _) = _runtime.Current();
        if (git is null || !Directory.Exists(worktree.CommonDirectory))
        {
            return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, UnreachableCode);
        }

        GitRun unlocked = await _runner.RunAsync(git, "worktree_unlock", GitCommands.Unlock(worktree.CommonDirectory, worktree.Path), readOnly: false, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);

        // "is not locked" is the outcome asked for.
        bool done = unlocked.Succeeded || unlocked.ErrorText.Contains("is not locked", StringComparison.Ordinal);
        return new GitOutcome(WorktreeRemoved: false, BranchDeleted: false, done ? null : Code(unlocked));
    }

    public async Task<GitOutcome> RemoveAsync(WorktreeRecord worktree, bool deleteBranch, CancellationToken cancellationToken)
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

        await UnlockAsync(worktree, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> drivers = await LocalDriversAsync(git, worktree.CommonDirectory, cancellationToken).ConfigureAwait(false);
        GitRun removed = await _runner.RunAsync(git, "worktree_remove", GitCommands.Remove(worktree.CommonDirectory, worktree.Path), readOnly: false, drivers, _options.WorktreeTimeout, cancellationToken).ConfigureAwait(false);
        bool worktreeGone = removed.Succeeded || (!Directory.Exists(worktree.Path) && removed.ErrorText.Contains("is not a working tree", StringComparison.Ordinal));
        string? code = worktreeGone ? null : Code(removed);
        bool branchDeleted = false;
        if (deleteBranch)
        {
            GitRun deleted = await _runner.RunAsync(git, "branch_delete", GitCommands.DeleteBranch(worktree.CommonDirectory, worktree.Branch), readOnly: false, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
            branchDeleted = deleted.Succeeded;
            if (!deleted.Succeeded && !deleted.ErrorText.Contains("not found", StringComparison.Ordinal))
            {
                code ??= Code(deleted);
            }
        }

        return new GitOutcome(worktreeGone, branchDeleted, code);
    }

    private static NotUsable ProbeFailure(GitRun probe, string[] lines)
    {
        string error = probe.ErrorText;
        return probe.TimedOut ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, TimedOutCode)
            : error.Contains("dubious ownership", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, DubiousOwnershipCode)
            : error.Contains("must be run in a work tree", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.RepositoryUnsupported, BareCode)
            : error.Contains("ambiguous argument 'HEAD'", StringComparison.Ordinal) && lines.Length >= ProbeLines - 1 ? new NotUsable(WorktreeUnavailable.NoCommits, NoCommitsCode)
            : error.Contains("not a git repository", StringComparison.Ordinal) ? new NotUsable(WorktreeUnavailable.NotARepository, NotARepositoryCode)
            : new NotUsable(WorktreeUnavailable.RepositoryUnsupported, FailedCode);
    }

    private static string Code(GitRun run) => run.TimedOut ? TimedOutCode : FailedCode;

    private static bool IsObjectId(string text) => text.Length is 40 or 64 && text.All(char.IsAsciiHexDigitLower);

    /// <summary>Why New worktree is not offered; Core logs it (1066) with the project's id.</summary>
    private static NotUsable Unusable(NotUsable reason) => reason;

    /// <summary>The pinned git, or a <see cref="GitOperationException"/> with why there is none.</summary>
    private string Git()
    {
        (string? git, GitAvailability availability) = _runtime.Current();
        return git ?? throw new GitOperationException(availability.Status == GitStatus.Changed ? GitRuntime.Changed : availability.Code ?? GitRuntime.Missing);
    }

    /// <summary>The filter drivers the repository at <paramref name="folder"/> defines itself; a scan that fails refuses the command.</summary>
    private async Task<IReadOnlyList<string>> LocalDriversAsync(string git, string folder, CancellationToken cancellationToken)
    {
        GitRun scan = await _runner.RunAsync(git, "config_scan", GitCommands.ConfigScan(folder), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scan.Succeeded)
        {
            throw Fail("config_scan", scan.TimedOut ? TimedOutCode : FailedCode);
        }

        ConfigFacts config = GitConfigScan.Parse(scan.Output);
        if (config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers)
        {
            throw Fail("config_scan", "repository_unsupported");
        }

        return config.LocalFilterDrivers;
    }

    private GitOperationException Fail(string verb, string code)
    {
        GitRunner.Failed(_logger, verb, code);
        return new GitOperationException(code);
    }

    [LoggerMessage(EventId = 6003, Level = LogLevel.Debug, Message = "Git config scan: {Drivers} local filter drivers neutralised; unsupported {Reason}")]
    private static partial void ConfigScanned(ILogger logger, int drivers, string reason);
}
