using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Infosec review of slice 3e, M-1 (a): a project's <c>.saffron/</c> is inside a My-checkout thread's working folder,
/// which its commands can write. Saffron writes a project's agent or skill only while no command runs in that folder, so
/// no command can swap a folder for a link between Saffron's check and its write.
/// </summary>
public sealed class DefinitionSaveLeaseTests : IAsyncDisposable
{
    private const string SkillText = "---\nname: caveman\ndescription: Talk less.\n---\n\nFew words.\n";
    private const string AgentText = "---\nname: developer\ndescription: Builds it.\n---\n\nBuild it.\n";

    private static readonly TimeSpan Held = TimeSpan.FromMilliseconds(400);

    private readonly EngineFixture _fixture = new();
    private readonly string _project;
    private readonly string _started;
    private readonly string _stop;

    public DefinitionSaveLeaseTests()
    {
        _fixture.HomeDirectory = Path.Combine(_fixture.Root, "home");
        Directory.CreateDirectory(_fixture.HomeDirectory);
        _project = Path.Combine(_fixture.Root, "projects", "plain");
        Write("skills/caveman/SKILL.md", SkillText);
        Write("skills/caveman/SOURCE.md", "Where it came from.\n");
        Write("agents/developer.md", AgentText);
        _started = Path.Combine(_fixture.Root, "command-started");
        _stop = Path.Combine(_fixture.Root, "command-stop");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadService Threads => _fixture.Engine.Threads;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private void Write(string relative, string text)
    {
        string file = Path.Combine(_project, AppIdentity.ProjectFolderName, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    [Fact]
    public async Task A_project_skills_file_is_saved_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);
        DefinitionDocument document = (await Threads.ReadSkillFileAsync(place, skill, "SOURCE.md", Token))!;

        Task<DefinitionSaveResult> save = Threads.SaveSkillFileAsync(place, skill, "SOURCE.md", "Changed.\n", document.Version, Token);

        (await WaitsForTheCommandAsync(save, command)).ShouldBeOfType<DefinitionSaved>();
    }

    [Fact]
    public async Task A_project_agent_is_saved_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef agent = new(DefinitionKind.Agent, "developer", AgentOrigin.Project);
        DefinitionDocument document = (await Threads.ReadDefinitionAsync(place, agent, Token))!;

        Task<DefinitionSaveResult> save = Threads.SaveDefinitionAsync(place, agent, AgentText + "\nMore.\n", document.Version, Token);

        (await WaitsForTheCommandAsync(save, command)).ShouldBeOfType<DefinitionSaved>();
    }

    /// <summary>Infosec 3e step 2, M-2: a project's skill is read for Export only while no command runs in the project, as Duplicate reads it.</summary>
    [Fact]
    public async Task A_project_skill_is_exported_only_after_the_command_running_in_the_project_ends()
    {
        (ProjectSource place, Task command) = await RunCommandInProjectAsync();
        DefinitionRef skill = new(DefinitionKind.Skill, "caveman", AgentOrigin.Project);
        string file = Path.Combine(_fixture.HomeDirectory, "caveman.zip");

        Task<SkillExportResult> export = Threads.ExportSkillAsync(place, skill, file, Token);

        await Task.Delay(Held, Token);
        bool waited = !export.IsCompleted;
        await File.WriteAllTextAsync(_stop, string.Empty, Token);
        await command.WaitAsync(Token);
        (await export.WaitAsync(Token)).Exported.ShouldBeTrue();
        waited.ShouldBeTrue();
    }

    /// <summary>The save is still waiting while the command runs, and finishes once it ends.</summary>
    private async Task<DefinitionSaveResult> WaitsForTheCommandAsync(Task<DefinitionSaveResult> save, Task command)
    {
        await Task.Delay(Held, Token);
        bool waited = !save.IsCompleted;
        await File.WriteAllTextAsync(_stop, string.Empty, Token);
        await command.WaitAsync(Token);
        DefinitionSaveResult result = await save.WaitAsync(Token);
        waited.ShouldBeTrue();
        return result;
    }

    /// <summary>A My-checkout thread in the project runs a command that keeps going until the test says stop.</summary>
    private async Task<(ProjectSource Place, Task Command)> RunCommandInProjectAsync()
    {
        await _fixture.StartAsync();
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(_project, Token)).ProjectId;
        PermissionRequest request = FakeAsk.Command("c1", $"touch '{_started}'; while [ ! -e '{_stop}' ]; do sleep 0.05; done").Request;
        TaskCompletionSource<CommandReply> reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTurn turn = new FakeTurn().Session()
            .Emit(new ToolCallStarted(request.CallId, request.Tool, request.Effect, request.Target, request.InputJson, request.Verdict));
        turn.Host(async (host, cancellationToken) => reply.TrySetResult(await host.RunCommandAsync(request, timeout: null, cancellationToken)));
        turn.Emit(new MessageStarted()).Emit(new MessageCompleted("Done.")).Emit(new TurnCompleted());
        _fixture.Provider.Enqueue(turn);

        StartThreadResult started = await Threads.StartAsync(new ProjectSource(projectId), "Run it", new Placement(WorkspaceKind.Checkout, null), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Approval is not null);
        (await Threads.AnswerAsync(thread, view.Approval!.RequestSeq, ApprovalAnswer.AllowOnce, note: null, Token)).ShouldBe(AnswerResult.Accepted);
        while (!File.Exists(_started))
        {
            await Task.Delay(20, Token);
        }

        async Task EndAsync()
        {
            await reply.Task;
            await view.WaitForStateAsync(ThreadState.Done);
            await view.DisposeAsync();
        }

        return (new ProjectSource(projectId), EndAsync());
    }
}
