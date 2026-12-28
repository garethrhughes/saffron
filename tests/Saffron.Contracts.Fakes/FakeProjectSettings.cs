using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Projects' commands and places in memory (feature 0047, round D).</summary>
public sealed class FakeProjectSettings : IProjectSettings
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, ProjectSettings> _projects = new(StringComparer.Ordinal);
    private readonly List<string> _calls = [];

    /// <summary>The next call is refused with this reason, once, and changes nothing.</summary>
    public string? RefuseNext { get; set; }

    /// <summary>The next call fails with this, once, and changes nothing.</summary>
    public Exception? FailNext { get; set; }

    /// <summary>What was asked, in order: the call, the project and the command's name.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    public void Put(ProjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            _projects[settings.ProjectId] = settings;
        }
    }

    public Task<ProjectSettings?> ReadAsync(string projectId, CancellationToken cancellationToken) => AnswerAsync("read", projectId, settings => settings);

    public Task<ProjectSettings?> SetCommandAsync(string projectId, string name, string line, CancellationToken cancellationToken) =>
        AnswerAsync($"set {name}", projectId, settings => With(settings, name, new ProjectCommandRow(name, line.Trim(), ProjectCommandOrigin.User, IsAccepted: true)));

    public Task<ProjectSettings?> ClearCommandAsync(string projectId, string name, CancellationToken cancellationToken) =>
        AnswerAsync($"clear {name}", projectId, settings => With(settings, name, row: null));

    public Task<ProjectSettings?> DetectAgainAsync(string projectId, CancellationToken cancellationToken) => AnswerAsync("detect", projectId, settings => settings);

    public Task<ProjectSettings?> WithdrawAcceptanceAsync(string projectId, CancellationToken cancellationToken) => AnswerAsync("withdraw", projectId, settings => settings with
    {
        HasAcceptance = false,
        Commands = [.. settings.Commands.Select(row => row.Origin is ProjectCommandOrigin.Repository or ProjectCommandOrigin.Agent ? row with { IsAccepted = false } : row)],
    });

    public Task<ProjectSettings?> SetNewThreadsInAsync(string projectId, WorkspaceKind kind, CancellationToken cancellationToken) =>
        AnswerAsync($"place {kind}", projectId, settings => settings with { NewThreadsIn = kind });

    private static ProjectSettings With(ProjectSettings settings, string name, ProjectCommandRow? row)
    {
        List<ProjectCommandRow> rows = [.. settings.Commands.Where(command => command.Name != name)];
        if (row is not null)
        {
            rows.Add(row);
        }

        return settings with { Commands = rows };
    }

    private Task<ProjectSettings?> AnswerAsync(string call, string projectId, Func<ProjectSettings, ProjectSettings> change)
    {
        lock (_gate)
        {
            _calls.Add($"{call} {projectId}");
            if (FailNext is { } failure)
            {
                FailNext = null;
                return Task.FromException<ProjectSettings?>(failure);
            }

            ProjectSettings settings = _projects.GetValueOrDefault(projectId) ?? new ProjectSettings(projectId, [], WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: false);
            if (RefuseNext is string refused)
            {
                RefuseNext = null;
                return Task.FromResult<ProjectSettings?>(settings with { Problem = refused });
            }

            return Task.FromResult<ProjectSettings?>(_projects[projectId] = change(settings));
        }
    }
}
