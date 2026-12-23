using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Workspace;
using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Projects;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>
/// The page's side of a project's connections file (feature 0040, stream C): the question, the user's answer, and what they set for its connections,
/// which is Saffron's to keep. Every change of one goes by the content that is accepted and is what the file holds as it is made.
/// </summary>
internal sealed partial class ConnectionSettingsService
{
    private const string NotAnswered = "This file waits for your answer. Nothing in it is used until you accept it.";

    public Task<ConnectionChange> AcceptAsync(string projectId, string digest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        ArgumentNullException.ThrowIfNull(digest);
        return ChangeAsync("accept file", async () =>
        {
            ProjectFileRead file = await projectFiles.ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false);
            if (file.Status is ProjectFileStatus.None or ProjectFileStatus.HasProblem)
            {
                return file.Status == ProjectFileStatus.None ? new ConnectionChange(ConnectionChangeOutcome.Gone) : HasProblem(file);
            }

            if (!string.Equals(file.Digest, digest, StringComparison.Ordinal))
            {
                return FileIsAnother();
            }

            if (file.Status == ProjectFileStatus.Accepted)
            {
                return ConnectionChange.Done;
            }

            if (ConnectionQuestions.Of(file, before: null, wasAccepted: false, ConnectionsRead.Nothing, [], _ => null, CommittedContent.Unknown).IsTooLong)
            {
                return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "The file has more than can be read before an answer, so it can't be accepted.");
            }

            (string Id, string RunsAs)[] standing = [.. file.Proposed.Connections.Select(connection => (connection.Id, connection.RunsAsDigest()))];
            ConnectionRef[] others = projectFiles.AcceptedOf(projectId) is AcceptedConnectionsFile before
                ? [.. (projectFiles.Parse(before)?.Connections ?? []).Where(was => !standing.Contains((was.Id, was.RunsAsDigest()))).Select(was => new ConnectionRef(projectId, was.Id))]
                : [];
            await AnswerAsync(projectId, standing, [projectFiles.Accepting(projectId, file, standing), .. others.Select(another => new ForgetConnectionAllowances(another))], cancellationToken).ConfigureAwait(false);

            // The store has let go of them already; this takes them from the threads that are open, which say so.
            return others.Length == 0 || await forget(others.Contains, CancellationToken.None).ConfigureAwait(false) ? ConnectionChange.Done : NotSaved();
        }, cancellationToken);
    }

    /// <summary>The acceptance first: with it gone nothing starts a server again.</summary>
    public Task<ConnectionChange> StopUsingAsync(string projectId, bool deleteValues, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectId);
        return ChangeAsync("stop using file", async () =>
        {
            if (projectFiles.AcceptedOf(projectId) is null)
            {
                return new ConnectionChange(ConnectionChangeOutcome.Gone);
            }

            await AnswerAsync(projectId, [], [new ForgetProjectConnections(projectId)], cancellationToken).ConfigureAwait(false);
            await EndServersOfAsync(projectId).ConfigureAwait(false);
            SecretStoreProblem kept = deleteValues ? await DeleteValuesAsync(each => each.ProjectId == projectId).ConfigureAwait(false) : SecretStoreProblem.None;
            bool forgotten = await forget(each => each.ProjectId == projectId, CancellationToken.None).ConfigureAwait(false);
            return kept != SecretStoreProblem.None ? NotDeleted(kept)
                : forgotten ? ConnectionChange.Done : NotSaved();
        }, cancellationToken);
    }

    /// <summary>One write, with what is known of the tools of each connection that doesn't stand.</summary>
    private Task AnswerAsync(string projectId, IReadOnlyCollection<(string Id, string RunsAs)> standing, IReadOnlyList<WriteOp> answer, CancellationToken cancellationToken) =>
        tools.AnsweredAsync(projectId, standing, forgotten => projectFiles.WriteAsync([.. answer, .. forgotten]), cancellationToken);

    /// <summary>Ends each server of the project's, whatever runs in it. None starts meanwhile: nothing of the file counts any more.</summary>
    private async Task EndServersOfAsync(string projectId)
    {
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
    public async Task<RemoveProjectResult> RemoveProjectAsync(string projectId, Func<Task<RemoveProjectResult>> remove, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(remove);
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        RemoveProjectResult? result = null;
        projectFiles.Close(projectId);
        try
        {
            await EndServersOfAsync(projectId).ConfigureAwait(false);
            result = await remove().ConfigureAwait(false);
            if (result != RemoveProjectResult.Removed)
            {
                return result.Value;
            }

            SecretStoreProblem kept;
            try
            {
                await projectFiles.WriteAsync(() => Task.CompletedTask).ConfigureAwait(false);
                await forget(each => each.ProjectId == projectId, CancellationToken.None).ConfigureAwait(false);
                kept = await DeleteValuesAsync(each => each.ProjectId == projectId).ConfigureAwait(false);
            }
            catch (Exception refused) when (IsNotSaved(refused))
            {
                kept = values.All.Any(value => value.Connection.ProjectId == projectId) ? SecretStoreProblem.Failed : SecretStoreProblem.None;
            }

            return kept == SecretStoreProblem.None ? RemoveProjectResult.Removed : RemoveProjectResult.RemovedValuesLeft;
        }
        finally
        {
            if (result != RemoveProjectResult.Removed)
            {
                projectFiles.Open(projectId);
            }

            _presence = new ConcurrentPresence();
            _one.Release();
            Pulsed?.Invoke();
        }
    }

    // --- the state

    /// <summary>The projects whose file is worth a watch: one is there, or was accepted. Each watch is one of the few a user has.</summary>
    private IEnumerable<string> ProjectsWithFiles() => projects.All().Select(project => project.Id).Where(id => projectFiles.AcceptedOf(id) is not null || Directory.Exists(projectFiles.FolderOf(id)));

    /// <summary>Null for a project with no file and nothing accepted.</summary>
    private async Task<ConnectionGroup?> GroupAsync(ProjectRecord project, ConnectionsRead users, Looked looked, CancellationToken cancellationToken)
    {
        ProjectFileRead file = await projectFiles.ReadFileAsync(project.Id, cancellationToken).ConfigureAwait(false);
        AcceptedConnectionsFile? accepted = projectFiles.AcceptedOf(project.Id);
        if (file.Status == ProjectFileStatus.None && accepted is null)
        {
            return null;
        }

        string path = Path.Combine(project.Path, AppIdentity.ProjectFolderName, ConnectionsFile.FileName);
        return new ConnectionGroup(
            project.Id, Drawn(projects.DisplayPath(path)), path, file.Digest, await RowsAsync(file.Usable.Connections, looked, cancellationToken).ConfigureAwait(false), Shown(file.Proposed.Problems))
        {
            ProjectName = Drawn(project.Name),
            File = new ProjectConnectionsFile(file.Status switch
            {
                ProjectFileStatus.Accepted => ProjectFileState.Accepted,
                ProjectFileStatus.Waiting => ProjectFileState.Waiting,
                ProjectFileStatus.HasProblem => ProjectFileState.HasProblem,
                _ => ProjectFileState.Gone,
            })
            {
                HasAcceptance = accepted is not null,
                Question = file.Status != ProjectFileStatus.Waiting ? null
                    : ConnectionQuestions.Of(
                        file, accepted is null ? null : projectFiles.Parse(accepted), accepted is not null, users, values.All, servers.WhereIs, await LastCommitAsync(project, file, cancellationToken).ConfigureAwait(false)),
            },
        };
    }

    /// <summary>Whether the last commit has the very content the question is about. Nothing the file says is given to git.</summary>
    private async Task<CommittedContent> LastCommitAsync(ProjectRecord project, ProjectFileRead file, CancellationToken cancellationToken)
    {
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

    private bool IsInAccepted(string projectId, KeptConnectionValue value) =>
        projects.Find(projectId) is not null && projectFiles.AcceptedOf(projectId) is AcceptedConnectionsFile accepted
        && projectFiles.Parse(accepted)?.Connections.FirstOrDefault(connection => connection.Id == value.Connection.Id)?.EnvironmentNames.Contains(value.Name, StringComparer.Ordinal) == true;

    // --- a change of one of its connections

    /// <returns>The connection as the user accepted it, while that is what the file holds; or why there is none to change.</returns>
    private async Task<(ConnectionDefinition? Now, ConnectionChange Refused)> FindOfProjectAsync(string? version, string projectId, ConnectionRef connection, CancellationToken cancellationToken)
    {
        ProjectFileRead file = await projectFiles.ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false);
        ConnectionChange refused = file.Status == ProjectFileStatus.HasProblem ? HasProblem(file)
            : file.Status != ProjectFileStatus.None && version is not null && !string.Equals(version, file.Digest, StringComparison.Ordinal) ? FileIsAnother()
            : file.Status == ProjectFileStatus.Waiting ? new ConnectionChange(ConnectionChangeOutcome.NotAccepted, NotAnswered)
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
        return (file.Status == ProjectFileStatus.Accepted && refused.Outcome == ConnectionChangeOutcome.Gone ? file.Usable.Find(connection) : null, refused);
    }

    /// <summary>Has the connection be <paramref name="meant"/>: in the user's file, or for a project's in Saffron's store, which can hold its tools and folders.</summary>
    private async Task<ConnectionChange> PutAsync(string version, ConnectionDefinition now, ConnectionDefinition meant, CancellationToken cancellationToken)
    {
        if (now.Ref.IsUsers)
        {
            return await WriteAsync(version, now.Id, meant, cancellationToken).ConfigureAwait(false);
        }

        string runsAs = now.RunsAsDigest();
        WriteOp[] ops =
        [
            .. meant.Tools.Where(tool => now.SwitchOf(tool.Key) != tool.Value).Select(tool => new SetConnectionSwitch(new KeptConnectionSwitch(new ConnectionToolKey(now.Ref, tool.Key), runsAs, tool.Value))),
            .. meant.ProjectFolders.Except(now.ProjectFolders, StringComparer.Ordinal).Select(folder => new SetConnectionFolder(new KeptConnectionFolder(now.Ref, runsAs, folder), Allowed: true)),
            .. now.ProjectFolders.Except(meant.ProjectFolders, StringComparer.Ordinal).Select(folder => new SetConnectionFolder(new KeptConnectionFolder(now.Ref, runsAs, folder), Allowed: false)),
        ];
        if (ops.Length > 0)
        {
            await projectFiles.WriteAsync(ops).ConfigureAwait(false);
        }

        return ConnectionChange.Done;
    }

    /// <summary>Gives a connection to an agent, or takes it away, where the user's own file can't say it (AC-25).</summary>
    private async Task<ConnectionChange> KeepAgentAsync(ConnectionDefinition now, ConnectionAgent agent, bool given)
    {
        // A project's connection is offered in its own threads only, where another project's agent never is.
        bool canHave = agent.Root is null || (FrontMatter.NamePattern().IsMatch(agent.Name ?? string.Empty)
            && (agent.ProjectId is not string project || (projects.Find(project) is not null && (now.Ref.IsUsers || now.ProjectId == project))));
        if (given && !canHave)
        {
            return new ConnectionChange(ConnectionChangeOutcome.NotAccepted, "This agent can't have the connection.");
        }

        if (given != now.IsGivenTo(agent))
        {
            await projectFiles.WriteAsync(new SetConnectionAgent(new KeptConnectionAgent(now.Ref, now.Ref.IsUsers ? string.Empty : now.RunsAsDigest(), agent), given)).ConfigureAwait(false);
        }

        return ConnectionChange.Done;
    }

    private static ConnectionChange OnlyTheFile() => new(ConnectionChangeOutcome.NotAccepted, "This is the project's file to say. Saffron doesn't change it.");

    private static ConnectionChange FileIsAnother() => new(ConnectionChangeOutcome.FileChanged, "The connections file has changed. Look at it again.");

    private static ConnectionChange HasProblem(ProjectFileRead file) => new(ConnectionChangeOutcome.FileHasProblem, file.Proposed.Problems[0].Reason) { Line = file.Proposed.Problems[0].Line };
}
