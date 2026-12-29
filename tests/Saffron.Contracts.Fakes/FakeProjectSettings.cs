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

    /// <summary>Every call that starts with this fails.</summary>
    public string? FailsCall { get; set; }

    /// <summary>Holds the next call before it changes anything, once.</summary>
    public TaskCompletionSource? HoldNext { get; set; }

    /// <summary>Completed when a held call was made.</summary>
    public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completed when a call to detect again was made, held or not.</summary>
    public TaskCompletionSource DetectArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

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

    public Task<ProjectSettings?> SetCommandAsync(string projectId, string folder, string name, string line, CancellationToken cancellationToken) =>
        AnswerAsync($"set {In(folder)}{name}", projectId, settings => With(settings, folder, name, new ProjectCommandRow(name, line.Trim(), ProjectCommandOrigin.User, IsAccepted: true) { Folder = folder }));

    public Task<ProjectSettings?> ClearCommandAsync(string projectId, string folder, string name, CancellationToken cancellationToken) =>
        AnswerAsync($"clear {In(folder)}{name}", projectId, settings => With(settings, folder, name, row: null));

    public Task<ProjectSettings?> SetPartLeftOutAsync(string projectId, string folder, bool leftOut, CancellationToken cancellationToken) =>
        AnswerAsync($"{(leftOut ? "leave out" : "take")} '{folder}'", projectId, settings => settings with { Parts = [.. settings.Parts.Select(part => part.Folder == folder ? part with { IsLeftOut = leftOut } : part)] });

    private static string In(string folder) => folder.Length == 0 ? string.Empty : folder + "/";

    public Task<ProjectSettings?> DetectAgainAsync(string projectId, CancellationToken cancellationToken) => AnswerAsync("detect", projectId, settings => settings);

    public Task<ProjectSettings?> WithdrawAcceptanceAsync(string projectId, CancellationToken cancellationToken) => AnswerAsync("withdraw", projectId, settings => settings with
    {
        HasAcceptance = false,
        Commands = [.. settings.Commands.Select(row => row.Origin is ProjectCommandOrigin.Repository or ProjectCommandOrigin.Agent ? row with { IsAccepted = false } : row)],
    });

    public Task<ProjectSettings?> SetNewThreadsInAsync(string projectId, WorkspaceKind kind, CancellationToken cancellationToken) =>
        AnswerAsync($"place {kind}", projectId, settings => settings with { NewThreadsIn = kind });

    private static ProjectSettings With(ProjectSettings settings, string folder, string name, ProjectCommandRow? row)
    {
        List<ProjectCommandRow> rows = [.. settings.Commands.Where(command => command.Name != name || command.Folder != folder)];
        if (row is not null)
        {
            rows.Add(row);
        }

        return settings with { Commands = rows };
    }

    private async Task<ProjectSettings?> AnswerAsync(string call, string projectId, Func<ProjectSettings, ProjectSettings> change)
    {
        if (call == "detect")
        {
            DetectArrived.TrySetResult();
        }

        if (HoldNext is { } hold)
        {
            HoldNext = null;
            Held.TrySetResult();
            await hold.Task.ConfigureAwait(false);
        }

        lock (_gate)
        {
            _calls.Add($"{call} {projectId}");
            if (FailsCall is string fails && call.StartsWith(fails, StringComparison.Ordinal))
            {
                throw new IOException("disk");
            }

            if (FailNext is { } failure)
            {
                FailNext = null;
                throw failure;
            }

            ProjectSettings settings = _projects.GetValueOrDefault(projectId) ?? new ProjectSettings(projectId, [], WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: false);
            if (RefuseNext is string refused)
            {
                RefuseNext = null;
                return settings with { Problem = refused };
            }

            return _projects[projectId] = change(settings);
        }
    }
}
