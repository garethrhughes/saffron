using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// The user's commit (feature 0020, section 3; ADR 0063, point 2): Saffron's git stages exactly the listed paths and commits
/// them with the message on standard input, in the thread's work tree and on its branch. Unlike every other command here the
/// user's own configuration decides: their identity, their hooks, their signing and their filters, with no override and no
/// <c>--no-verify</c>. What stays from Saffron's runner: the pin, the environment built from nothing, the configuration scan
/// (an include or <c>core.worktree</c> refuses), the worktree's link checked, and no network or credential helper. A hooks
/// folder inside the work tree, which an agent can write, runs only while it is as the branch has it.
/// <para>
/// Git's reason for a refusal is handed back, one line, for the panel to show (AC-6). It is never logged: it can name paths,
/// and a hook can print anything.
/// </para>
/// </summary>
public sealed partial class GitTool
{
    private const string HeadsPrefix = "refs/heads/";

    public async Task<GitCommitOutcome> CommitAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(message);
        Stopwatch watch = Stopwatch.StartNew();
        GitCommitOutcome outcome = await CommitCoreAsync(place, paths, message, cancellationToken).ConfigureAwait(false);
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

    private async Task<GitCommitOutcome> CommitCoreAsync(CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, CancellationToken cancellationToken)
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

        bool linked = !SamePath(place.GitDirectory, place.CommonDirectory);
        if (linked && !LinkIntactAt(place))
        {
            // Review F3 of 2c: no git through a worktree link an agent could have rewritten.
            return Refused(CommitCodes.RepositoryUnsupported);
        }

        GitRun scanned = await _runner.RunAsync(git, "config_scan", GitCommands.ConfigScanAt(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!scanned.Succeeded)
        {
            return Refused(scanned.TimedOut ? CommitCodes.TimedOut : CommitCodes.RepositoryUnsupported);
        }

        ConfigFacts config = GitConfigScan.Parse(scanned.Output);
        if (config.HasIncludes || config.CoreWorktreeSet || config.LocalFilterDrivers.Count > GitConfigScan.MostFilterDrivers)
        {
            return Refused(CommitCodes.RepositoryUnsupported);
        }

        if (GitConfigScan.HooksInsideTree(config.HooksPath, place.WorkTree) is string hooks
            && await HooksDifferAsync(git, place, hooks, config.LocalFilterDrivers, cancellationToken).ConfigureAwait(false) is GitCommitRefused hooksRefused)
        {
            return hooksRefused;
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

        (GitCommitRefused? stagedRefused, IReadOnlyList<string> staged) = await StagedAsync(git, place, cancellationToken).ConfigureAwait(false);
        if (stagedRefused is not null)
        {
            return stagedRefused;
        }

        if (staged.Count > 0)
        {
            return Refused(CommitCodes.AlreadyStaged);
        }

        return await StageAndCommitAsync(git, place, paths, message, branchName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stages the paths, checks that only they are staged, and commits; anything refused after staging is unstaged.</summary>
    private async Task<GitCommitOutcome> StageAndCommitAsync(
        string git, CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, string message, string branchName, CancellationToken cancellationToken)
    {
        // A path no longer in the work tree is staged as a removal: `add` refuses a path that matches nothing.
        List<ReadOnlyMemory<byte>> present = [];
        List<ReadOnlyMemory<byte>> missing = [];
        foreach (ReadOnlyMemory<byte> path in paths)
        {
            (Exists(place.WorkTree, path) ? present : missing).Add(path);
        }

        GitCall user = new(UserHooks: true);
        if (present.Count > 0)
        {
            GitRun added = await _runner.RunAsync(
                git, "commit_add", GitCommands.StagePaths(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, cancellationToken,
                user with { Input = NulJoined(present) }).ConfigureAwait(false);
            if (!added.Succeeded)
            {
                return await UnstageAsync(git, place, paths, Classified(added)).ConfigureAwait(false);
            }
        }

        if (missing.Count > 0)
        {
            GitRun removed = await _runner.RunAsync(
                git, "commit_remove", GitCommands.StageRemovals(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, cancellationToken,
                user with { Input = NulJoined(missing) }).ConfigureAwait(false);
            if (!removed.Succeeded)
            {
                return await UnstageAsync(git, place, paths, Classified(removed)).ConfigureAwait(false);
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
            // Never seen: a literal path stages itself alone. Were a listed path a folder, what lies under it is not the user's list.
            return await UnstageAsync(git, place, paths, Refused(CommitCodes.CommitFailed)).ConfigureAwait(false);
        }

        GitRun committed = await _runner.RunAsync(
            git, "commit", GitCommands.UserCommit(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.CommitTimeout, cancellationToken,
            user with { Input = Encoding.UTF8.GetBytes(message) }).ConfigureAwait(false);
        if (!committed.Succeeded)
        {
            return await UnstageAsync(git, place, paths, Classified(committed)).ConfigureAwait(false);
        }

        GitRun after = await _runner.RunAsync(git, "commit_head", GitCommands.BaseCommit(place.GitDirectory, HeadName), readOnly: true, [], _options.CommandTimeout, CancellationToken.None).ConfigureAwait(false);
        string commit = after.Text.Trim();
        return after.Succeeded && IsObjectId(commit) ? new GitCommitMade(commit, branchName) : Refused(CommitCodes.CommitFailed);
    }

    /// <summary>The index's staged names, or why they could not be read.</summary>
    private async Task<(GitCommitRefused? Refused, IReadOnlyList<string> Names)> StagedAsync(string git, CommitPlace place, CancellationToken cancellationToken)
    {
        GitRun staged = await _runner.RunAsync(git, "commit_staged", GitCommands.StagedNames(place.GitDirectory, place.WorkTree), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return staged.Succeeded
            ? (null, staged.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            : (Classified(staged), []);
    }

    /// <summary>
    /// A hooks folder inside the work tree runs only as the branch has it: anything changed, new or ignored there could be an
    /// agent's, and a hook runs outside every sandbox.
    /// </summary>
    private async Task<GitCommitRefused?> HooksDifferAsync(string git, CommitPlace place, string hooks, IReadOnlyList<string> drivers, CancellationToken cancellationToken)
    {
        GitRun status = await _runner.RunAsync(
            git, "commit_hooks", GitCommands.HooksStatus(place.GitDirectory, place.WorkTree, hooks), readOnly: true, drivers, _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        if (!status.Succeeded)
        {
            return Refused(status.TimedOut ? CommitCodes.TimedOut : CommitCodes.HooksChanged);
        }

        return status.Output.Length > 0 ? Refused(CommitCodes.HooksChanged) : null;
    }

    /// <summary>Puts the listed paths' index entries back as <c>HEAD</c> has them, then hands back <paramref name="refused"/>. The work tree is never touched.</summary>
    private async Task<GitCommitOutcome> UnstageAsync(string git, CommitPlace place, IReadOnlyList<ReadOnlyMemory<byte>> paths, GitCommitRefused refused)
    {
        // Not the caller's token: once staged, the index is put back whatever happened to the request.
        GitRun reset = await _runner.RunAsync(
            git, "commit_unstage", GitCommands.UnstagePaths(place.GitDirectory, place.WorkTree), readOnly: false, [], _options.SnapshotUpdateTimeout, CancellationToken.None,
            new GitCall(Input: NulJoined(paths))).ConfigureAwait(false);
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
        string code = error.Contains("index.lock", StringComparison.Ordinal) ? CommitCodes.IndexLocked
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
    internal static string? ReasonOf(string text)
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

        return plain.Length <= CommitCodes.MostReasonCharacters ? plain : plain[..(CommitCodes.MostReasonCharacters - 1)] + "…";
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
