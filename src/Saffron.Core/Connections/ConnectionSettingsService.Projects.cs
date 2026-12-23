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
/// What the user sets for a connection where their own file can't say it (feature 0040, stream C): it is Saffron's to keep. Every change of a
/// project's goes by the content that is accepted and is what the file holds as it is made.
/// </summary>
internal sealed partial class ConnectionSettingsService
{
    private const string NotAnswered = "This file waits for your answer. Nothing in it is used until you accept it.";

    // --- a change of one of its connections

    /// <returns>The connection as the user accepted it (<see cref="ProjectFileRead.Usable"/> has none otherwise), while that is what the file holds; or why there is none to change.</returns>
    private async Task<(ConnectionDefinition? Now, ConnectionChange Refused)> FindOfProjectAsync(string? version, string projectId, ConnectionRef connection, CancellationToken cancellationToken)
    {
        ProjectFileRead file = await projectFiles.ReadFileAsync(projectId, cancellationToken).ConfigureAwait(false);
        ConnectionChange refused = file.Status == ProjectFileStatus.HasProblem ? ConnectionChanges.HasProblem(file)
            : file.Status != ProjectFileStatus.None && version is not null && !string.Equals(version, file.Digest, StringComparison.Ordinal) ? ConnectionChanges.FileIsAnother()
            : file.Status == ProjectFileStatus.Waiting ? new ConnectionChange(ConnectionChangeOutcome.NotAccepted, NotAnswered)
            : new ConnectionChange(ConnectionChangeOutcome.Gone);
        return (refused.Outcome == ConnectionChangeOutcome.Gone ? file.Usable.Find(connection) : null, refused);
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
            await projectFiles.WriteAsync(new SetConnectionAgent(new KeptConnectionAgent(now.Ref, now.RunsAsDigest(), agent), given)).ConfigureAwait(false);
        }

        return ConnectionChange.Done;
    }

    private static ConnectionChange OnlyTheFile() => new(ConnectionChangeOutcome.NotAccepted, "This is the project's file to say. Saffron doesn't change it.");
}
