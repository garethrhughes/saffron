using Saffron.Contracts.Workspace;
using Saffron.Core.Commits;
using Saffron.Core.Connections;
using Saffron.Core.Definitions;
using Saffron.Core.Storage;

namespace Saffron.Core.Projects;

/// <summary>
/// What goes with a project that is removed (DQ-503; infosec's M-1 on round I). It reads Saffron's own store and the lists of what is kept, never the project's folder,
/// a value, a sign-in or the keychain. What removes it is <see cref="ProjectService.RemoveAsync"/> and <see cref="ProjectConnectionAnswers.RemoveProjectAsync"/>.
/// </summary>
internal sealed class ProjectBelongingsReader(IThreadStore store, ReviewRuleService rules, ConnectionValues values, SignIns signIns)
{
    public async Task<ProjectBelongings> ReadAsync(string projectId, CancellationToken cancellationToken)
    {
        StoredProjectCommands commands = await store.ReadProjectCommandsAsync(projectId, cancellationToken).ConfigureAwait(false);
        KeptProjectConnections connections = await store.ReadProjectConnectionsAsync(cancellationToken).ConfigureAwait(false);
        return new ProjectBelongings(
            OwnCommands: commands.Commands.Any(command => command.Source == ProjectCommandSource.User),
            ReviewRule: await rules.IsSetAsync(projectId, cancellationToken).ConfigureAwait(false),
            Accepted: commands.State.AcceptedFileSha256 is not null || commands.State.AcceptedAgentSha256 is not null || connections.Files.Any(file => file.ProjectId == projectId),
            ConnectionValues: HasConnectionValues(projectId),
            Choices: await HasChoicesAsync(projectId, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>By the connection's project alone: a file that is no longer accepted, or is gone, leaves what the user gave. One whose deletion is still owed counts: it is there.</summary>
    private bool HasConnectionValues(string projectId) =>
        values.All.Any(value => value.Connection.ProjectId == projectId)
        || signIns.All.Any(each => each.Connection.ProjectId == projectId && (each.HasEntry || each.Client is not null));

    private async Task<bool> HasChoicesAsync(string projectId, CancellationToken cancellationToken)
    {
        foreach (string prefix in ProjectService.ChoicesOfProject)
        {
            if (await store.ReadSettingAsync(prefix + projectId, cancellationToken).ConfigureAwait(false) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
