using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;
using Saffron.Core.Git;
using Saffron.Core.Hosting;
using Saffron.Core.Projects;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>The user's answer about a project's connections file, and its end: that they stop using it, or remove the project (feature 0040, stream C).</summary>
internal sealed class ProjectConnectionAnswers(
    ConnectionChanges changes, ProjectConnections projectFiles, ProjectService projects, IGitTool git, IConnectionServers servers, ConnectionValues values, SignIns signIns, SeenConnectionTools tools,
    ConnectionClearing clearing, EngineLifecycle lifecycle) : IProjectConnections
{
    public Task<ConnectionChange> AcceptAsync(string projectId, string digest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(digest);
        return changes.MakeAsync("accept file", async () =>
        {
            ProjectFileRead file = await projectFiles.ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false);
            if (file.Status is ProjectFileStatus.None or ProjectFileStatus.HasProblem)
            {
                return file.Status == ProjectFileStatus.None ? new ConnectionChange(ConnectionChangeOutcome.Gone) : ConnectionChanges.HasProblem(file);
            }

            if (!string.Equals(file.Digest, digest, StringComparison.Ordinal))
            {
                return ConnectionChanges.FileIsAnother();
            }

            if (file.Status == ProjectFileStatus.Accepted)
            {
                return ConnectionChange.Done;
            }

            if (ConnectionQuestions.IsTooLong(file))
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The file has more than can be read before an answer, so it can't be accepted.");
            }

            (string Id, string RunsAs)[] standing = [.. file.Proposed.Connections.Select(connection => (connection.Id, connection.RunsAsDigest()))];
            ConnectionRef[] others = projectFiles.AcceptedOf(projectId) is AcceptedConnectionsFile before
                ? [.. (projectFiles.Parse(before)?.Connections ?? []).Where(was => !standing.Contains((was.Id, was.RunsAsDigest()))).Select(was => new ConnectionRef(projectId, was.Id))]
                : [];
            await AnswerAsync(projectId, standing, [projectFiles.Accepting(projectId, file, standing), .. others.Select(another => new ForgetConnectionAllowances(another))], cancellationToken).ConfigureAwait(false);

            await clearing.EndSignInAsync(others.Contains).ConfigureAwait(false);
            SecretStoreProblem left = await signIns.AcceptedAsync(projectId, file.Proposed.Connections).ConfigureAwait(false);

            // The store has let go of them already; this takes them from the threads that are open, which say so.
            return others.Length == 0 || await clearing.ForgetToolsAsync(others.Contains).ConfigureAwait(false)
                ? left == SecretStoreProblem.None ? ConnectionChange.Done : ConnectionSignInService.NotDeleted(left)
                : ConnectionChanges.NotSaved();
        }, cancellationToken);
    }

    /// <summary>The acceptance first: with it gone nothing starts a server again.</summary>
    public Task<ConnectionChange> StopUsingAsync(string projectId, bool deleteValues, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        return changes.MakeAsync("stop using file", async () =>
        {
            if (projectFiles.AcceptedOf(projectId) is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            await AnswerAsync(projectId, [], [new ForgetProjectConnections(projectId)], cancellationToken).ConfigureAwait(false);
            await EndServersOfAsync(projectId).ConfigureAwait(false);
            return await clearing.ClearAsync(each => each.ProjectId == projectId, deleteValues).ConfigureAwait(false);
        }, cancellationToken);
    }

    public async Task<LastCommitAnswer> LastCommitAsync(string projectId, string digest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(digest);
        lifecycle.EnsureReady();
        return new LastCommitAnswer(digest, await CommittedAsync(projectId, digest, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Nothing the file says is given to git.</summary>
    private async Task<CommittedContent> CommittedAsync(string projectId, string digest, CancellationToken cancellationToken)
    {
        ProjectFileRead file = await projectFiles.ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false);
        if (digest.Length == 0 || !string.Equals(file.Digest, digest, StringComparison.Ordinal) || projects.Find(projectId) is not ProjectRecord project)
        {
            return CommittedContent.Unknown;
        }

        if (await git.ProbeAsync(project.Path, cancellationToken).ConfigureAwait(false) is not Repository { Facts: RepositoryFacts facts })
        {
            return CommittedContent.Unknown;
        }

        // Only what says where the last commit is: nothing is recorded.
        SnapshotPlace place = new(string.Empty, string.Empty, string.Empty, facts.TopLevel, facts.GitDirectory, facts.CommonDirectory, facts.RelativeFolder);
        string path = (place.Scope.Length == 0 ? string.Empty : place.Scope + "/") + AppIdentity.ProjectFolderName + "/" + ConnectionsFile.FileName;
        CommittedFile committed = await git.ReadCommittedFileAsync(place, path, ConnectionsFile.MaxBytes, cancellationToken).ConfigureAwait(false);
        return !committed.HeadRead ? CommittedContent.Unknown
            : committed.Bytes is byte[] bytes && bytes.AsSpan().SequenceEqual(file.Content.Span) ? CommittedContent.Same
            : CommittedContent.Different;
    }

    /// <summary>One write, with what is known of the tools of each connection that doesn't stand.</summary>
    private Task AnswerAsync(string projectId, IReadOnlyCollection<(string Id, string RunsAs)> standing, IReadOnlyList<WriteOp> answer, CancellationToken cancellationToken) =>
        tools.AnsweredAsync(projectId, standing, forgotten => projectFiles.WriteAsync([.. answer, .. forgotten]), cancellationToken);

    /// <summary>Ends each server of the project's, whatever runs in it. None starts meanwhile: nothing of the file counts any more.</summary>
    private async Task EndServersOfAsync(string projectId)
    {
        await clearing.EndSignInAsync(each => each.ProjectId == projectId).ConfigureAwait(false);
        foreach (ConnectionRef connection in servers.Statuses.Select(status => status.Definition.Ref).Where(connection => connection.ProjectId == projectId).ToList())
        {
            await servers.EndAsync(connection, forget: true, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Removes the project with <paramref name="remove"/> and all that is kept of its connections (AC-23): from the first moment nothing of its file
    /// counts, then its servers end, then the database's part goes with the project itself, in one write, and last the values. When the project isn't
    /// removed after all, its file counts as before.
    /// </summary>
    /// <param name="remove">Deletes the project; the rows of its connections go in the same write (<see cref="DeleteProject"/>).</param>
    public Task<RemoveProjectResult> RemoveProjectAsync(string projectId, Func<Task<RemoveProjectResult>> remove, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(remove);
        return changes.AloneAsync(
            async () =>
            {
                RemoveProjectResult? result = null;
                projectFiles.Close(projectId);
                try
                {
                    await EndServersOfAsync(projectId).ConfigureAwait(false);
                    result = await remove().ConfigureAwait(false);
                    return result == RemoveProjectResult.Removed ? await ClearAsync(projectId).ConfigureAwait(false) : result.Value;
                }
                finally
                {
                    if (result != RemoveProjectResult.Removed)
                    {
                        projectFiles.Open(projectId);
                    }
                }
            },
            cancellationToken);
    }

    private async Task<RemoveProjectResult> ClearAsync(string projectId)
    {
        SecretStoreProblem kept;
        try
        {
            await projectFiles.WriteAsync(() => Task.CompletedTask).ConfigureAwait(false);
            await clearing.ForgetToolsAsync(each => each.ProjectId == projectId).ConfigureAwait(false);
            SecretStoreProblem access = await clearing.ForgetSignInsAsync(each => each.ProjectId == projectId).ConfigureAwait(false);
            kept = await clearing.DeleteValuesAsync(each => each.ProjectId == projectId).ConfigureAwait(false);
            kept = access == SecretStoreProblem.None ? kept : access;
        }
        catch (Exception refused) when (ConnectionChanges.IsNotSaved(refused))
        {
            kept = values.All.Any(value => value.Connection.ProjectId == projectId) || signIns.All.Any(each => each.HasEntry && each.Connection.ProjectId == projectId) ? SecretStoreProblem.Failed : SecretStoreProblem.None;
        }

        return kept == SecretStoreProblem.None ? RemoveProjectResult.Removed : RemoveProjectResult.RemovedValuesLeft;
    }
}
