using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Settings, Projects and Settings, Sandbox (feature 0047, round D), with the frames' own projects, commands, registries and folders.</summary>
public static partial class Fixtures
{
    /// <summary>The project the Projects fixture opens.</summary>
    public const string OpenedProject = ProjectSaffron;

    /// <summary>The dialog that removes a project, with all it can have to name (feature 0047, round I).</summary>
    public const string ProjectRemoving = "project-removing";

    /// <summary>The project it asks about: it has no threads.</summary>
    public const string RemovedProject = "old-site";

    private static FakeWorld WithProjectToRemove(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Projects);
        world.Workspace.Publish(new WorkspaceReset(world.Workspace.Snapshot with { Projects = [new ProjectRow(RemovedProject, RemovedProject, [], DisplayPath: "~/code/old-site", CanRemove: true)] }));
        world.Workspace.BelongingsFail = true;
        return world;
    }

    private static FakeWorld WithProjectCommands(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Projects);
        ThreadRow thread = new(EmbeddingThread, "Compare embedding models", ThreadState.Done, ThreadStateReason.None);
        world.Workspace.Publish(new WorkspaceReset(world.Workspace.Snapshot with
        {
            Projects =
            [
                new ProjectRow("old-site", "old-site", [thread], ProjectAvailability.Missing, "~/code/old-site"),
                new ProjectRow(ProjectSaffron, ProjectSaffron, [thread, thread with { Id = OutlineThread }, thread with { Id = MainThread }], DisplayPath: "~/Documents/saffron"),
                new ProjectRow("squirrel-notes", "squirrel-notes", [thread], DisplayPath: "~/Documents/squirrel-notes"),
            ],
        }));
        world.ProjectSettings.Put(new ProjectSettings(
            ProjectSaffron,
            [
                new ProjectCommandRow("build", "dotnet build Saffron.slnx", ProjectCommandOrigin.User, IsAccepted: true),
                new ProjectCommandRow("test", "dotnet test --solution Saffron.slnx", ProjectCommandOrigin.Repository, IsAccepted: true),
                new ProjectCommandRow(
                    "check", "dotnet build Saffron.slnx && dotnet format --verify-no-changes && dotnet test --solution Saffron.slnx", ProjectCommandOrigin.Detected, IsAccepted: true),
            ],
            WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: true));
        world.ReviewRules.Set(ProjectSaffron, [new ReviewRequirement("reviewer", "verdict == \"pass\""), new ReviewRequirement("infosec", "verdict == \"pass\"")]);
        return world;
    }

    /// <summary>The same page with a project of three folders (feature 0051, AC-31), one left out, one whose name is long and holds a character that can't be seen.</summary>
    private static FakeWorld WithProjectParts(TimeProvider? time)
    {
        FakeWorld world = WithProjectCommands(time);
        static ProjectCommandRow Row(string folder, string name, string line, ProjectCommandOrigin origin = ProjectCommandOrigin.Detected) => new(name, line, origin, IsAccepted: true) { Folder = folder };
        const string Long = "services/a-folder-whose-name-is-long\u202E";
        world.ProjectSettings.Put(new ProjectSettings(
            ProjectSaffron,
            [
                Row("", "test", "dotnet test --solution Saffron.slnx"), Row("", "check", "dotnet test --solution Saffron.slnx", ProjectCommandOrigin.User),
                Row("web", "test", "npm test", ProjectCommandOrigin.User), Row("web", "check", "npm run lint && npm test"), Row(Long, "check", "go vet ./... && go test ./..."),
            ],
            WorkspaceKind.Worktree, FileProblem: null, HasAcceptance: true)
        {
            Parts = [new("", "", ".NET", IsLeftOut: false), new("web", "web/", "Node", IsLeftOut: false), new(Long, "services/a-folder-whose-name-is-long\\u{202E}/", "Go, Make", IsLeftOut: true)],
            Notes = ProjectPartsNotes.None with { Skipped = 2, NotKnown = [new NotKnownCovered(["packages/api/"], 0, "")] },
        });
        return world;
    }

    private static FakeWorld WithSandboxLists(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Sandbox);
        world.Registries.Set("registry.npmjs.org", "api.nuget.org", "pypi.org", "*.pythonhosted.org", "proxy.golang.org");
        world.Toolchains.Set(new("/home/user/.dotnet", "~/.dotnet", null), new("/home/user/.nvm", "~/.nvm", null));
        return world;
    }
}
