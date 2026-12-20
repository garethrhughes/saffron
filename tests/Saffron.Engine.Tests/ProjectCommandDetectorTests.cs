using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Projects;
using Saffron.Core.Workflows;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0034, AC-1 and AC-3, end to end through Saffron's own detector: a project folder with real marker files gets its
/// detected commands when it is added, and a workflow's starting check runs the detected <c>check</c>. Against a real SQLite
/// file, real files read through the stand-in file identities, the fake provider and the stand-in sandbox.
/// </summary>
public sealed class ProjectCommandDetectorTests : IAsyncDisposable
{
    private const string GoCheck = "go build ./... && go vet ./... && go test ./...";

    private readonly EngineFixture _fixture = new() { RealCommandDetector = true };
    private readonly TaskCompletionSource _detected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ProjectCommandDetectorTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        _fixture.Signals.CommandsDetected = () => _detected.TrySetResult();
        Project = Path.Combine(_fixture.Root, "projects", "gopher");
        Directory.CreateDirectory(Project);
        File.WriteAllText(Path.Combine(Project, "go.mod"), "module example.com/gopher\n\ngo 1.22\n");
        string home = Path.Combine(_fixture.HomeDirectory, AppIdentity.GlobalFolderName);
        WorkflowFiles.Agent(home, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(home, "workflows", "flow.yml"), """
            name: Checked
            steps:
              - agent: developer
              - id: tests
                run: project.commands.check
            """);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project { get; }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_go_project_gets_its_detected_commands_when_it_is_added()
    {
        await _fixture.StartAsync();

        string projectId = await AddProjectAsync();
        StoredProjectCommands stored = await _fixture.Store.ReadProjectCommandsAsync(projectId, Token);

        stored.Commands.Select(command => (command.Name, command.Line, command.Source)).ShouldBe(
            [("build", "go build ./...", ProjectCommandSource.Detected), ("lint", "go vet ./...", ProjectCommandSource.Detected),
             ("test", "go test ./...", ProjectCommandSource.Detected), ("check", GoCheck, ProjectCommandSource.Detected)]);
        stored.State.Fingerprint.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_workflows_starting_check_runs_the_detected_check()
    {
        await _fixture.StartAsync();
        string projectId = await AddProjectAsync();

        StartThreadResult result = await _fixture.Engine.Threads.StartAsync(
            new ProjectSource(projectId), "Make the tests pass", new Placement(WorkspaceKind.Checkout, null), "workflow:flow", Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitWhileAtWorkAsync(seen => seen.Approval is not null);

        view.Approval!.Input.ShouldBe(GoCheck);
        _fixture.Column("SELECT json_extract(payload_json, '$.step') FROM event WHERE kind = 'step_started' ORDER BY seq").ShouldBe([StartingCheck.StepId]);
    }

    private async Task<string> AddProjectAsync()
    {
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await _detected.Task.WaitAsync(Token);
        return projectId;
    }
}
