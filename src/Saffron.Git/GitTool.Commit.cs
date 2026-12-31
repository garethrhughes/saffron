using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Commits;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The user's commit (feature 0020, section 3; ADR 0063, points 2 and 9): Saffron's git stages exactly the listed paths and commits
/// them with the message on standard input, in the thread's work tree and on its branch. Unlike every other command here the
/// user's own configuration decides their identity, their signing and their filters. Their hooks run only when they said so for
/// the project; otherwise <c>--no-verify</c> and the runner's own <c>core.hooksPath=/dev/null</c>, so none runs. What stays from
/// Saffron's runner: the pin, the environment built from nothing, the push's configuration scan (an include or <c>core.worktree</c>
/// refuses, and so does a program or a configuration file inside the work tree, issue #47), the worktree's link checked, and no network or credential helper. A hooks folder an
/// agent can write (<see cref="AgentTrees"/>) runs only while it is as it was when the thread started; one that is the tree's root is refused.
/// <para>
/// Git's reason for a refusal is handed back, one line, for the panel to show (AC-6). It is never logged: it can name paths,
/// and a hook can print anything.
/// </para>
/// </summary>
public sealed partial class GitTool
{
    private const string HeadsPrefix = "refs/heads/";

    public async Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CommitOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        Stopwatch watch = Stopwatch.StartNew();
        GitCommitOutcome outcome = await CommitCoreAsync(place, paths, message, options, cancellationToken).ConfigureAwait(false);
        if (outcome is GitCommitRefused refused)
        {
            CommitRefusedLog(_logger, refused.Code, watch.ElapsedMilliseconds);
        }
        else
        {
            CommitMadeLog(_logger, paths.Count, watch.ElapsedMilliseconds);
        }

        return outcome;
    }

    private async Task<GitCommitOutcome> CommitCoreAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CommitOptions options, CancellationToken cancellationToken)
    {
        if (!IsUsable(place) || paths.Count == 0 || paths.Any(path => path.Length == 0 || path.Span.Contains((byte)0)) || string.IsNullOrWhiteSpace(message) || message.Contains('\0', StringComparison.Ordinal))
        {
            return Refused(CommitCodes.Invalid);
        }

        (string? git, _) = _runtime.Current();
        if (git is null)
        {
            return Refused(CommitCodes.GitUnavailable);
        }

        // The push's own scan (issue #47), the worktree's link included (review F3 of 2c): the commit runs the user's signing program and filters.
        (string? refused, _, ConfigFacts? scanned, AgentTrees? found, ProgramSetting? setting) = await ScanUserConfigurationAsync(git, place, cancellationToken, options).ConfigureAwait(false);
        if (refused is not null)
        {
            string code = refused switch
            {
                PushUnavailableCodes.TimedOut => CommitCodes.TimedOut,
                PushUnavailableCodes.ConfigurationInTree => CommitCodes.ConfigurationInTree,
                PushUnavailableCodes.ProgramInTree => CommitCodes.ProgramInTree,
                _ => CommitCodes.RepositoryUnsupported,
            };
            return Refused(code) with { Setting = setting?.Key, Cause = setting?.Cause ?? ProgramCause.InTree };
        }

        ConfigFacts config = scanned!;
        AgentTrees trees = found!;
        if (options is { RunHooks: true, WithoutChangedHooks: true })
        {
            // ADR 0075, amendment 8: only hooks that changed are left out, on the user's press; all of them, for this commit alone.
            if (await Task.Run(() => HooksRefused(config.HooksPath, place, trees, runHooks: true, options.HooksBaseline), cancellationToken).ConfigureAwait(false) is null)
            {
                return Refused(CommitCodes.HooksNotChanged);
            }

            options = options with { RunHooks = false };
        }

        if (ConfigHooksRefused(config, options.RunHooks, trees))
        {
            return Refused(CommitCodes.RepositoryUnsupported);
        }

        if (await Task.Run(() => HooksRefused(config.HooksPath, place, trees, options.RunHooks, options.HooksBaseline), cancellationToken).ConfigureAwait(false) is string hooksRefused)
        {
            return Refused(hooksRefused) with { CanLeaveHooksOut = CanLeaveOut(hooksRefused, config) };
        }

        GitRun branch = await _runner.RunAsync(git, "commit_branch", GitCommands.CurrentBranch(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string reference = branch.Text.Trim();
        if (!branch.Succeeded || !reference.StartsWith(HeadsPrefix, StringComparison.Ordinal))
        {
            return Refused(branch.TimedOut ? CommitCodes.TimedOut : CommitCodes.NotOnBranch);
        }

        string branchName = reference[HeadsPrefix.Length..];
        if (place.Branch is string expected && !string.Equals(expected, branchName, StringComparison.Ordinal))
        {
            return Refused(CommitCodes.NotOnBranch);
        }

        GitRun head = await _runner.RunAsync(git, "commit_head", GitCommands.BaseCommit(place.GitDirectory, HeadName), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        string before = head.Text.Trim();
        if (!head.Succeeded || !IsObjectId(before))
        {
            return Refused(head.TimedOut ? CommitCodes.TimedOut : CommitCodes.NoCommits);
        }

        // Review of stream A, m3: an unfinished merge is named as one, before it reads as something already staged.
        GitRun unmerged = await _runner.RunAsync(git, "commit_unmerged", GitCommands.UnmergedNames(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!unmerged.Succeeded)
        {
            return Classified(unmerged);
        }

        if (unmerged.Output.Length > 0)
        {
            return Refused(CommitCodes.Conflict);
        }

        (GitCommitRefused? stagedRefused, IReadOnlyList<string> staged) = await StagedAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (stagedRefused is not null)
        {
            return stagedRefused;
        }

        if (staged.Count > 0)
        {
            return Refused(CommitCodes.AlreadyStaged);
        }

        return await StageAndCommitAsync(git, place, trees, paths, message, branchName, before, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stages the paths, checks that only they are staged, and commits; anything refused after staging is unstaged.</summary>
    private async Task<GitCommitOutcome> StageAndCommitAsync(
        string git, CommitPlace place, AgentTrees trees, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, string branchName, string before, CommitOptions options,
        CancellationToken cancellationToken)
    {
        // Feature 0057, AC-1: a file said to go that is there after all was never shown, so nothing of it is staged.
        if (options.Deleted.Any(path => StandingAt(place.WorkTree, path) == Standing.File))
        {
            return Refused(CommitCodes.TreeChanged);
        }

        // A path no longer in the work tree is staged as a removal: `add` refuses a path that matches nothing.
        HashSet<string> gone = [.. options.Deleted.Select(KeyOf)];
        List<ReadOnlyMemory<byte>> present = [];
        List<ReadOnlyMemory<byte>> missing = [];
        foreach (ReadOnlyMemory<byte> path in paths)
        {
            (!gone.Contains(KeyOf(path)) && Exists(place.WorkTree, path) ? present : missing).Add(path);
        }

        // Staging can run hooks too (post-index-change), so it follows the user's answer as the commit does.
        GitCall user = new(UserHooks: options.RunHooks, Trees: trees);
        GitCall staging = user with { Staging = true };
        // Removals first: a file that a folder replaced must be out of the index before the folder's own files are in it.
        if (missing.Count > 0)
        {
            GitRun removed = await _runner.RunAsync(
                git, "commit_remove", GitCommands.StageRemovals(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, cancellationToken,
                staging with { Input = NulJoined(missing) }).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                return await UnstageAsync(git, place, paths, Classified(removed)).ConfigureAwait(false);
            }
        }

        if (present.Count > 0)
        {
            GitRun added = await _runner.RunAsync(
                git, "commit_add", GitCommands.StagePaths(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, cancellationToken,
                staging with { Input = NulJoined(present) }).ConfigureAwait(false);
            if (!added.Succeeded || added.ProgramLeftOut)
            {
                return await UnstageAsync(git, place, paths, Classified(added)).ConfigureAwait(false);
            }
        }

        (GitCommitRefused? stagedRefused, IReadOnlyList<string> staged) = await StagedAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (stagedRefused is not null)
        {
            return await UnstageAsync(git, place, paths, stagedRefused).ConfigureAwait(false);
        }

        if (staged.Count == 0)
        {
            return Refused(CommitCodes.NothingToCommit);
        }

        HashSet<string> listed = [.. paths.Select(path => Encoding.UTF8.GetString(path.Span))];
        if (staged.Any(name => !listed.Contains(name)))
        {
            // An untested backstop (review of stream A, m2): a literal path stages itself alone, so no test can make this happen.
            // Were a listed path a folder, what lies under it would not be the user's list.
            return await UnstageAsync(git, place, paths, Refused(CommitCodes.CommitFailed)).ConfigureAwait(false);
        }

        // Risk R-073: the folder may have changed between the caller's look and the staging; what is committed is what was looked at.
        if (options.StillTheTree is { } still && !await StillTheTreeAsync(still, git, place, paths, cancellationToken).ConfigureAwait(false))
        {
            return await UnstageAsync(git, place, paths, Refused(CommitCodes.TreeChanged)).ConfigureAwait(false);
        }

        GitRun stagedRaw = await _runner.RunAsync(git, "commit_staged_raw", GitCommands.StagedRaw(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!stagedRaw.Succeeded)
        {
            return await UnstageAsync(git, place, paths, Classified(stagedRaw)).ConfigureAwait(false);
        }

        GitRun committed = await _runner.RunAsync(
            git, "commit", GitCommands.UserCommit(place.GitDirectory, place.WorkTree, options.RunHooks), readOnly: false, [], _options.CommitTimeout, cancellationToken,
            user with { Input = Encoding.UTF8.GetBytes(message) }).ConfigureAwait(false);
        if (!committed.Succeeded)
        {
            return await UnstageAsync(git, place, paths, Classified(committed)).ConfigureAwait(false);
        }

        GitRun after = await _runner.RunAsync(git, "commit_head", GitCommands.BaseCommit(place.GitDirectory, HeadName), readOnly: true, [], _options.CommandTimeout, CancellationToken.None).ConfigureAwait(false);
        string commit = after.Text.Trim();
        if (!after.Succeeded || !IsObjectId(commit))
        {
            return Refused(CommitCodes.CommitFailed);
        }

        // A hook that staged or changed files makes a commit that is not what was staged for it: said, not hidden (R-073).
        GitRun made = await _runner.RunAsync(git, "commit_raw", GitCommands.CommitRaw(place.GitDirectory, before, commit), readOnly: true, [], _options.CommandTimeout, CancellationToken.None).ConfigureAwait(false);
        bool changed = !made.Succeeded || !made.Output.AsSpan().SequenceEqual(stagedRaw.Output);
        GitRun treeOf = await _runner.RunAsync(git, "commit_tree", GitCommands.TreeOf(place.GitDirectory, commit), readOnly: true, [], _options.CommandTimeout, CancellationToken.None).ConfigureAwait(false);
        string tree = treeOf.Text.Trim();
        return new GitCommitMade(commit, branchName) { HooksRan = options.RunHooks, ChangedByHooks = changed, Tree = treeOf.Succeeded && IsObjectId(tree) ? tree : null };
    }

    /// <summary>The caller's second look: a look that fails is a changed tree; a cancelled one unstages before it goes on.</summary>
    private async Task<bool> StillTheTreeAsync(
        Func<CancellationToken, Task<bool>> still, string git, CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, CancellationToken cancellationToken)
    {
        try
        {
            return await still(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await UnstageAsync(git, place, paths, Refused(CommitCodes.TreeChanged)).ConfigureAwait(false);
            throw;
        }
        catch (Exception failure) when (failure is GitOperationException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The index's staged names, or why they could not be read.</summary>
    private async Task<(GitCommitRefused? Refused, IReadOnlyList<string> Names)> StagedAsync(string git, CommitPlace place, CancellationToken cancellationToken)
    {
        GitRun staged = await _runner.RunAsync(git, "commit_staged", GitCommands.StagedNames(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return staged.Succeeded
            ? (null, staged.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            : (Classified(staged), []);
    }

    /// <summary>Puts the listed paths' index entries back as <c>HEAD</c> has them, then hands back <paramref name="refused"/>. The work tree is never touched.</summary>
    private async Task<GitCommitOutcome> UnstageAsync(string git, CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, GitCommitRefused refused)
    {
        // Not the caller's token: once staged, the index is put back whatever happened to the request.
        GitRun reset = await _runner.RunAsync(
            git, "commit_unstage", GitCommands.UnstagePaths(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, CancellationToken.None,
            new GitCall(Input: NulJoined(paths), Trees: AgentTrees.Of(place))).ConfigureAwait(false);
        if (!reset.Succeeded)
        {
            GitRunner.Failed(_logger, "commit_unstage", Code(reset));
        }

        return refused;
    }

    /// <summary>A failed run's fixed code and git's own reason, by what git said in the C locale.</summary>
    private static GitCommitRefused Classified(GitRun run)
    {
        if (run.TimedOut)
        {
            return Refused(CommitCodes.TimedOut);
        }

        string error = run.ErrorText;
        string code = run.ProgramLeftOut ? CommitCodes.ProgramLeftOut
            : error.Contains("index.lock", StringComparison.Ordinal) ? CommitCodes.IndexLocked
            : error.Contains("Please tell me who you are", StringComparison.Ordinal) || error.Contains("Author identity unknown", StringComparison.Ordinal)
                || error.Contains("empty ident name", StringComparison.Ordinal) || error.Contains("unable to auto-detect email address", StringComparison.Ordinal) ? CommitCodes.NoIdentity
            : error.Contains("unmerged", StringComparison.OrdinalIgnoreCase) ? CommitCodes.Conflict
            : error.Contains("failed to sign", StringComparison.Ordinal) || error.Contains("cannot run gpg", StringComparison.Ordinal) ? CommitCodes.SigningFailed
            : error.Contains("nothing to commit", StringComparison.Ordinal) || error.Contains("no changes added to commit", StringComparison.Ordinal) ? CommitCodes.NothingToCommit
            : CommitCodes.CommitFailed;
        return new GitCommitRefused(code, ReasonOf(error.Length > 0 ? error : run.Text));
    }

    /// <summary>
    /// Git's reason in one line: the first <c>fatal:</c> or <c>error:</c> line without its prefix, else the last line that says
    /// anything (a hook's own). Characters that draw as nothing or move text are dropped; at most the bound.
    /// </summary>
    internal static string? ReasonOf(string text, int most = CommitCodes.MostReasonCharacters)
    {
        string[] lines = [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
        if (lines.Length == 0)
        {
            return null;
        }

        string chosen = lines.FirstOrDefault(line => line.StartsWith("fatal: ", StringComparison.Ordinal) || line.StartsWith("error: ", StringComparison.Ordinal)) is string said
            ? said[(said.IndexOf(':', StringComparison.Ordinal) + 2)..]
            : lines[^1];
        string plain = new([.. chosen.Where(character => !char.IsControl(character) && char.GetUnicodeCategory(character) is not System.Globalization.UnicodeCategory.Format)]);
        plain = plain.Trim();
        if (plain.Length == 0)
        {
            return null;
        }

        return plain.Length <= most ? plain : plain[..(most - 1)] + "…";
    }

    private static GitCommitRefused Refused(string code) => new(code, Reason: null);

    /// <summary>Absolute folders, and a work tree that is not inside either git folder.</summary>
    private static bool IsUsable(CommitPlace place) =>
        Path.IsPathFullyQualified(place.WorkTree) && Path.IsPathFullyQualified(place.GitDirectory) && Path.IsPathFullyQualified(place.CommonDirectory)
        && (place.Branch is null || WorktreeBranches.IsValid(place.Branch));

    private static bool SamePath(string one, string other) =>
        string.Equals(Path.TrimEndingDirectorySeparator(one), Path.TrimEndingDirectorySeparator(other), StringComparison.Ordinal);

    /// <summary>The linked worktree's link as git made it (review F3 of 2c), and its git folder the one git names it by.</summary>
    private static bool LinkIntactAt(CommitPlace place)
    {
        WorktreeRecord worktree = new(string.Empty, Path.TrimEndingDirectorySeparator(place.CommonDirectory), Path.TrimEndingDirectorySeparator(place.WorkTree), string.Empty, string.Empty);
        return SamePath(AdministrativeFolder(worktree), place.GitDirectory) && LinkIntact(worktree);
    }

    /// <summary>Whether anything, a link included, is at the path in the work tree. Never follows a link.</summary>
    private static bool Exists(string workTree, ReadOnlyMemory<byte> path)
    {
        string full = Path.Combine(workTree, Encoding.UTF8.GetString(path.Span));
        return File.Exists(full) || Directory.Exists(full) || new FileInfo(full).LinkTarget is not null;
    }

    private static byte[] NulJoined(IReadOnlyList<ReadOnlyMemory<byte>> paths)
    {
        using MemoryStream joined = new();
        foreach (ReadOnlyMemory<byte> path in paths)
        {
            joined.Write(path.Span);
            joined.WriteByte(0);
        }

        return joined.ToArray();
    }

    // Counts, codes and milliseconds. Never a path, a branch, the message or git's words.
    [LoggerMessage(EventId = 6014, Level = LogLevel.Information, Message = "Git commit made: {Paths} paths listed, {ElapsedMilliseconds} ms")]
    private static partial void CommitMadeLog(ILogger logger, int paths, long elapsedMilliseconds);

    [LoggerMessage(EventId = 6015, Level = LogLevel.Warning, Message = "Git commit refused: {Code}, {ElapsedMilliseconds} ms")]
    private static partial void CommitRefusedLog(ILogger logger, string code, long elapsedMilliseconds);
}
