using System.Text;
using Saffron.Core.Git;

namespace Saffron.Git;

/// <summary>
/// A file as the place's last commit holds it (feature 0026, round 3, infosec R2-1): a project command an agent runs earns a
/// thread rule only while the last commit's <c>.saffron/commands.yml</c> lists it, so a line an agent wrote and nobody committed
/// earns nothing. Contents are never logged.
/// </summary>
public sealed partial class GitTool
{
    public async Task<CommittedFile> ReadCommittedFileAsync(SnapshotPlace place, string path, int mostBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(path);
        (string? git, _) = _runtime.Current();
        if (git is null || mostBytes <= 0 || !Path.IsPathFullyQualified(place.SourceGitDirectory) || !IsTreePath(path))
        {
            return CommittedFile.NoCommit;
        }

        GitRun read = await _runner.RunAsync(
            git, "committed_file", GitCommands.CommittedFile(place.SourceGitDirectory, path), readOnly: true, [], _options.CommandTimeout, cancellationToken,
            new GitCall(MostOutputBytes: mostBytes)).ConfigureAwait(false);
        if (read.Succeeded)
        {
            return new CommittedFile(HeadRead: true, read.Output);
        }

        // Round 4: one sentence per case, so whether HEAD itself is a commit is asked, only on this path.
        GitRun head = await _runner.RunAsync(
            git, "head_commit", GitCommands.HeadCommit(place.SourceGitDirectory), readOnly: true, [], _options.CommandTimeout, cancellationToken).ConfigureAwait(false);
        return head.Succeeded ? new CommittedFile(HeadRead: true, Bytes: null) : CommittedFile.NoCommit;
    }

    private static readonly UTF8Encoding StrictText = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public async Task<CommittedPaths> ListCommittedPathsAsync(RepositoryFacts repository, int mostBytes, TimeSpan limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        (string? git, _) = _runtime.Current();
        if (git is null || mostBytes <= 0 || !Path.IsPathFullyQualified(repository.GitDirectory) || (repository.RelativeFolder.Length > 0 && !IsTreePath(repository.RelativeFolder)))
        {
            return CommittedPaths.None(CommittedPathsState.NoCommit);
        }

        GitRun listed = await _runner.RunAsync(
            git, "committed_paths", GitCommands.CommittedPaths(repository.GitDirectory, repository.RelativeFolder), readOnly: true, [], limit, cancellationToken,
            new GitCall(MostOutputBytes: mostBytes)).ConfigureAwait(false);
        if (listed.Succeeded)
        {
            return PathsOf(listed.Output);
        }

        if (listed.TimedOut || listed.OutputTooLarge)
        {
            return CommittedPaths.None(listed.OutputTooLarge ? CommittedPathsState.Cut : CommittedPathsState.Late);
        }

        GitRun head = await _runner.RunAsync(
            git, "head_commit", GitCommands.HeadCommit(repository.GitDirectory), readOnly: true, [], limit, cancellationToken).ConfigureAwait(false);
        return CommittedPaths.None(head.Succeeded || head.TimedOut ? CommittedPathsState.Failed : CommittedPathsState.NoCommit);
    }

    private static CommittedPaths PathsOf(ReadOnlySpan<byte> output)
    {
        List<string> paths = [];
        int notText = 0;
        while (output.Length > 0)
        {
            int end = output.IndexOf((byte)0);
            ReadOnlySpan<byte> name = end < 0 ? output : output[..end];
            try
            {
                paths.Add(StrictText.GetString(name));
            }
            catch (DecoderFallbackException)
            {
                notText++;
            }

            output = end < 0 ? [] : output[(end + 1)..];
        }

        return new CommittedPaths(CommittedPathsState.Listed, paths, notText);
    }

    /// <summary>A plain relative path inside the tree: no empty, '.' or '..' part, no colon start, no NUL or backslash.</summary>
    private static bool IsTreePath(string path) =>
        path.Length > 0 && !path.StartsWith(':') && !path.Contains('\0', StringComparison.Ordinal) && !path.Contains('\\', StringComparison.Ordinal)
        && path.Split('/').All(part => part.Length > 0 && part != "." && part != "..");
}
