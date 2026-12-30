using CommunityToolkit.Mvvm.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.UI.Workspace;

/// <summary>The Workspace's projects, for Settings, Projects (feature 0047, round D): one list, one Open folder and one removal for both. On the UI thread.</summary>
public interface IProjectList
{
    /// <summary>The projects, in the side panel's order.</summary>
    IReadOnlyList<ProjectRow> Projects { get; }

    /// <summary>A project, or a thread of one, came, went or changed.</summary>
    event Action? ProjectsChanged;

    IAsyncRelayCommand OpenFolderCommand { get; }

    /// <summary>Asks once, naming what goes with it, then takes a project with no threads off the list, and leaves it if it is on screen. The folder isn't touched.</summary>
    Task RemoveProjectAsync(string projectId);

    /// <summary>The user chose where the project's new threads start: a new thread's form already open on it follows.</summary>
    void NewThreadsStartIn(string projectId, WorkspaceKind kind);
}
